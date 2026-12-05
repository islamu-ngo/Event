using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Explore.AssuranceAudit.Governance;

/// <summary>
/// Validates the governed agent-context surface declared in <c>eng/enforcement/context-surface.json</c>: typed
/// frontmatter with an owner, line budgets, banned debt phrasing in rule documents, normative list items without an
/// invariant id, unknown invariant ids and stale pointers to retired authorities. Generated-view freshness is
/// proven separately by <see cref="GovernanceViews"/>.
/// </summary>
public static partial class ContextValidator
{
    public const string ManifestPath = "eng/enforcement/context-surface.json";

    public static IReadOnlyList<GovernanceFinding> Validate(GovernanceRepository context)
    {
        var findings = new List<GovernanceFinding>();
        if (!context.Exists(ManifestPath))
        {
            return [new GovernanceFinding("missing_manifest", ManifestPath, "the governed context surface is not declared")];
        }

        using JsonDocument manifestDocument = JsonDocument.Parse(context.ReadText(ManifestPath));
        JsonElement manifest = manifestDocument.RootElement;
        var docTypes = Strings(manifest.GetProperty("doc_types")).ToHashSet(StringComparer.Ordinal);
        JsonElement banned = manifest.GetProperty("banned_phrases");
        JsonElement normative = manifest.GetProperty("normative_markers");
        IReadOnlySet<string> knownIds = KnownInvariantIds(context, findings);

        foreach (GovernedDocument document in ExpandDocuments(context, manifest))
        {
            if (!context.Exists(document.Path))
            {
                findings.Add(new GovernanceFinding("missing_document", document.Path, "declared in the context surface but absent"));
                continue;
            }

            if (!docTypes.Contains(document.DocType))
            {
                findings.Add(new GovernanceFinding("invalid_doc_type", document.Path, $"'{document.DocType}' is not one of {string.Join(", ", docTypes.Order(StringComparer.Ordinal))}"));
            }

            string text = context.ReadText(document.Path);
            string[] lines = text.Split('\n');
            if (text.EndsWith('\n'))
            {
                lines = lines[..^1];
            }

            ValidateFrontmatter(document, text, findings);
            if (!document.Generated && document.MaxLines is int maxLines && lines.Length > maxLines)
            {
                findings.Add(new GovernanceFinding("over_budget", document.Path, $"{lines.Length} lines exceed the budget of {maxLines}; delete or demote content to a skill or reference"));
            }

            if (!document.Generated && Strings(banned.GetProperty("applies_to")).Contains(document.DocType, StringComparer.Ordinal))
            {
                foreach ((string line, int number) in lines.Select((line, index) => (line, index + 1)))
                {
                    foreach (string phrase in Strings(banned.GetProperty("phrases")).Where(phrase => line.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
                    {
                        findings.Add(new GovernanceFinding("banned_phrase", $"{document.Path}:{number}",
                            $"'{phrase}' describes current behaviour inside a rule document; record the deviation in {banned.GetProperty("home").GetString()} and state the required behaviour instead"));
                    }
                }
            }

            if (!document.Generated && Strings(normative.GetProperty("applies_to")).Contains(document.DocType, StringComparer.Ordinal))
            {
                string[] markers = Strings(normative.GetProperty("markers")).ToArray();
                bool[] guidance = GuidanceLines(lines, document.GuidanceSections);
                foreach ((string line, int number) in lines.Select((line, index) => (line, index + 1)))
                {
                    if (!guidance[number - 1]
                        && ListItemPattern().IsMatch(line)
                        && markers.Any(marker => Regex.IsMatch(line, $@"\b{Regex.Escape(marker)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        && !InvariantIdPattern().IsMatch(line))
                    {
                        findings.Add(new GovernanceFinding("prose_only_rule", $"{document.Path}:{number}",
                            "a normative list item cites no INV id; register the invariant with a gate or move the text to a procedure"));
                    }
                }
            }

            foreach (string id in InvariantIdPattern().Matches(text).Select(match => match.Value).Distinct(StringComparer.Ordinal).Where(id => knownIds.Count > 0 && !knownIds.Contains(id)))
            {
                findings.Add(new GovernanceFinding("unknown_invariant", document.Path, $"{id} is not in {InvariantRegistry.DefaultPath}"));
            }

            foreach (JsonElement retired in manifest.GetProperty("retired_authorities").EnumerateArray())
            {
                string retiredPath = retired.GetProperty("path").GetString()!;
                foreach ((string line, int number) in lines.Select((line, index) => (line, index + 1)))
                {
                    if (line.Contains(retiredPath, StringComparison.Ordinal)
                        && Strings(retired.GetProperty("markers")).Any(marker => line.Contains(marker, StringComparison.OrdinalIgnoreCase)))
                    {
                        findings.Add(new GovernanceFinding("stale_authority_pointer", $"{document.Path}:{number}",
                            $"{retiredPath} is an index, not an authority; point at {retired.GetProperty("replacement").GetString()}"));
                    }
                }
            }
        }

        return findings;
    }

    private static void ValidateFrontmatter(GovernedDocument document, string text, List<GovernanceFinding> findings)
    {
        int end = text.StartsWith("---\n", StringComparison.Ordinal) ? text.IndexOf("\n---\n", 3, StringComparison.Ordinal) : -1;
        if (end < 0)
        {
            findings.Add(new GovernanceFinding("missing_frontmatter", document.Path, "governed documents start with YAML frontmatter declaring doc_type and owner"));
            return;
        }

        Dictionary<string, string>? frontmatter = ParseFlatFrontmatter(text[4..end]);
        if (frontmatter is null)
        {
            findings.Add(new GovernanceFinding("missing_frontmatter", document.Path, "frontmatter is not a flat list of unique 'key: value' lines"));
            return;
        }

        string? Field(string name) => frontmatter.GetValueOrDefault(name);

        if (Field("doc_type") != document.DocType)
        {
            findings.Add(new GovernanceFinding("doc_type_mismatch", document.Path, $"frontmatter doc_type '{Field("doc_type")}' differs from the declared '{document.DocType}'"));
        }

        if (string.IsNullOrWhiteSpace(Field("owner")))
        {
            findings.Add(new GovernanceFinding("missing_owner", document.Path, "frontmatter names no owner"));
        }

        if (document.Generated)
        {
            if (Field("generated") != "true" || string.IsNullOrWhiteSpace(Field("source_of_truth")))
            {
                findings.Add(new GovernanceFinding("missing_frontmatter", document.Path, "generated documents declare generated: true and source_of_truth"));
            }
        }
        else if (!DateOnly.TryParseExact(Field("last_verified"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            findings.Add(new GovernanceFinding("missing_frontmatter", document.Path, "hand-authored documents declare last_verified: yyyy-MM-dd"));
        }
    }

    /// <summary>
    /// Parses governance frontmatter, which is deliberately flat <c>key: value</c> scalars (list-valued keys such as a
    /// rule's <c>paths</c> are skipped as continuation lines). Returns null for malformed or duplicate keys.
    /// </summary>
    internal static Dictionary<string, string>? ParseFlatFrontmatter(string block)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in block.Split('\n'))
        {
            if (line.Length == 0 || line[0] is ' ' or '-' or '#')
            {
                continue;
            }

            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || !fields.TryAdd(line[..colon].Trim(), line[(colon + 1)..].Trim().Trim('"', '\'')))
            {
                return null;
            }
        }

        return fields;
    }

    /// <summary>
    /// Marks the lines that sit inside a declared guidance section: the heading whose text matches a declared title,
    /// and everything below it until the next heading of the same or a higher level. Guidance sections hold
    /// communication or tooling procedure inside an invariant document, so their list items are not prose-only rules.
    /// </summary>
    private static bool[] GuidanceLines(string[] lines, IReadOnlySet<string> sections)
    {
        var guidance = new bool[lines.Length];
        int? openLevel = null;
        for (int index = 0; index < lines.Length; index++)
        {
            Match heading = HeadingPattern().Match(lines[index]);
            if (heading.Success)
            {
                int level = heading.Groups["hashes"].Value.Length;
                if (openLevel is int open && level <= open)
                {
                    openLevel = null;
                }

                if (openLevel is null && sections.Contains(heading.Groups["title"].Value.Trim()))
                {
                    openLevel = level;
                }
            }

            guidance[index] = openLevel is not null;
        }

        return guidance;
    }

    private static IEnumerable<GovernedDocument> ExpandDocuments(GovernanceRepository context, JsonElement manifest)
    {
        foreach (JsonElement entry in manifest.GetProperty("documents").EnumerateArray())
        {
            yield return new GovernedDocument(
                entry.GetProperty("path").GetString()!,
                entry.GetProperty("doc_type").GetString()!,
                entry.TryGetProperty("max_lines", out JsonElement max) ? max.GetInt32() : null,
                entry.TryGetProperty("generated", out JsonElement generated) && generated.GetBoolean(),
                entry.TryGetProperty("guidance_sections", out JsonElement sections)
                    ? Strings(sections).ToHashSet(StringComparer.Ordinal)
                    : new HashSet<string>(StringComparer.Ordinal));
        }

        if (manifest.TryGetProperty("document_sets", out JsonElement sets))
        {
            foreach (JsonElement set in sets.EnumerateArray())
            {
                string directory = set.GetProperty("directory").GetString()!;
                var excluded = set.TryGetProperty("exclude", out JsonElement exclude)
                    ? Strings(exclude).ToHashSet(StringComparer.Ordinal)
                    : [];
                foreach (string path in context.Files(directory, set.GetProperty("pattern").GetString()!).Where(path => !excluded.Contains(Path.GetFileName(path))))
                {
                    yield return new GovernedDocument(
                        path,
                        set.GetProperty("doc_type").GetString()!,
                        set.TryGetProperty("max_lines", out JsonElement max) ? max.GetInt32() : null,
                        false,
                        new HashSet<string>(StringComparer.Ordinal));
                }
            }
        }
    }

    private static IReadOnlySet<string> KnownInvariantIds(GovernanceRepository context, List<GovernanceFinding> findings)
    {
        if (!context.Exists(InvariantRegistry.DefaultPath))
        {
            findings.Add(new GovernanceFinding("missing_registry", InvariantRegistry.DefaultPath, "unknown-id checks need the registry"));
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var (invariants, registryFindings) = InvariantRegistry.Parse(context.ReadText(InvariantRegistry.DefaultPath));
        findings.AddRange(registryFindings);
        return invariants.Select(invariant => invariant.Id).ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<string> Strings(JsonElement array) => array.EnumerateArray().Select(value => value.GetString()!);

    [GeneratedRegex(@"INV-[A-Z]+-[0-9]{3}")]
    private static partial Regex InvariantIdPattern();

    [GeneratedRegex(@"^\s*(?:[-*+]|[0-9]+\.)\s")]
    private static partial Regex ListItemPattern();

    [GeneratedRegex(@"^(?<hashes>#{1,6})\s+(?<title>.+)$")]
    private static partial Regex HeadingPattern();

    private sealed record GovernedDocument(string Path, string DocType, int? MaxLines, bool Generated, IReadOnlySet<string> GuidanceSections);
}
