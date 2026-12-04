using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ISLAMU.AgentWorkflow.Commands;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace ISLAMU.AgentWorkflow;

/// <summary>
/// Validates the governed agent-context surface declared in <c>eng/enforcement/context-surface.json</c>: typed
/// frontmatter with an owner, line budgets, banned debt phrasing in rule documents, normative list items without an
/// invariant id, unknown invariant ids, stale pointers to retired authorities, and freshness of generated views.
/// </summary>
public static partial class ContextValidator
{
    public const string ManifestPath = "eng/enforcement/context-surface.json";

    /// <param name="runGenerator">Runs <c>&lt;generator&gt; --check</c> and returns its exit code.</param>
    public static IReadOnlyList<Finding> Validate(CommandContext context, Func<string, int> runGenerator)
    {
        var findings = new List<Finding>();
        if (!context.Exists(ManifestPath))
        {
            return [new Finding("missing_manifest", ManifestPath, "the governed context surface is not declared")];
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
                findings.Add(new Finding("missing_document", document.Path, "declared in the context surface but absent"));
                continue;
            }

            if (!docTypes.Contains(document.DocType))
            {
                findings.Add(new Finding("invalid_doc_type", document.Path, $"'{document.DocType}' is not one of {string.Join(", ", docTypes.Order(StringComparer.Ordinal))}"));
            }

            string text = context.ReadText(document.Path);
            string[] lines = text.Split('\n');
            if (text.EndsWith('\n'))
            {
                lines = lines[..^1];
            }

            ValidateFrontmatter(document, text, findings);
            if (document.Generator is not null)
            {
                if (runGenerator(document.Generator) != ExitCodes.Success)
                {
                    findings.Add(new Finding("generated_stale", document.Path, $"edit the source and run: dotnet run --project eng/agent-workflow/src/ISLAMU.AgentWorkflow -- {document.Generator}"));
                }
            }
            else if (document.MaxLines is int maxLines && lines.Length > maxLines)
            {
                findings.Add(new Finding("over_budget", document.Path, $"{lines.Length} lines exceed the budget of {maxLines}; delete or demote content to a skill or reference"));
            }

            if (document.Generator is null && Strings(banned.GetProperty("applies_to")).Contains(document.DocType, StringComparer.Ordinal))
            {
                foreach ((string line, int number) in lines.Select((line, index) => (line, index + 1)))
                {
                    foreach (string phrase in Strings(banned.GetProperty("phrases")).Where(phrase => line.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
                    {
                        findings.Add(new Finding("banned_phrase", $"{document.Path}:{number}",
                            $"'{phrase}' describes current behaviour inside a rule document; record the deviation in {banned.GetProperty("home").GetString()} and state the required behaviour instead"));
                    }
                }
            }

            if (document.Generator is null && Strings(normative.GetProperty("applies_to")).Contains(document.DocType, StringComparer.Ordinal))
            {
                string[] markers = Strings(normative.GetProperty("markers")).ToArray();
                foreach ((string line, int number) in lines.Select((line, index) => (line, index + 1)))
                {
                    if (ListItemPattern().IsMatch(line)
                        && markers.Any(marker => Regex.IsMatch(line, $@"\b{Regex.Escape(marker)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        && !InvariantIdPattern().IsMatch(line))
                    {
                        findings.Add(new Finding("prose_only_rule", $"{document.Path}:{number}",
                            "a normative list item cites no INV id; register the invariant with a gate or move the text to a procedure"));
                    }
                }
            }

            foreach (string id in InvariantIdPattern().Matches(text).Select(match => match.Value).Distinct(StringComparer.Ordinal).Where(id => knownIds.Count > 0 && !knownIds.Contains(id)))
            {
                findings.Add(new Finding("unknown_invariant", document.Path, $"{id} is not in {InvariantRegistry.DefaultPath}"));
            }

            foreach (JsonElement retired in manifest.GetProperty("retired_authorities").EnumerateArray())
            {
                string retiredPath = retired.GetProperty("path").GetString()!;
                foreach ((string line, int number) in lines.Select((line, index) => (line, index + 1)))
                {
                    if (line.Contains(retiredPath, StringComparison.Ordinal)
                        && Strings(retired.GetProperty("markers")).Any(marker => line.Contains(marker, StringComparison.OrdinalIgnoreCase)))
                    {
                        findings.Add(new Finding("stale_authority_pointer", $"{document.Path}:{number}",
                            $"{retiredPath} is an index, not an authority; point at {retired.GetProperty("replacement").GetString()}"));
                    }
                }
            }
        }

        return findings;
    }

    private static void ValidateFrontmatter(GovernedDocument document, string text, List<Finding> findings)
    {
        int end = text.StartsWith("---\n", StringComparison.Ordinal) ? text.IndexOf("\n---\n", 3, StringComparison.Ordinal) : -1;
        if (end < 0)
        {
            findings.Add(new Finding("missing_frontmatter", document.Path, "governed documents start with YAML frontmatter declaring doc_type and owner"));
            return;
        }

        YamlMappingNode? frontmatter = null;
        try
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(text[4..end]));
            frontmatter = yaml.Documents.SingleOrDefault()?.RootNode as YamlMappingNode;
        }
        catch (YamlException)
        {
        }

        if (frontmatter is null)
        {
            findings.Add(new Finding("missing_frontmatter", document.Path, "frontmatter is not a YAML mapping"));
            return;
        }

        string? Field(string name) =>
            frontmatter.Children.TryGetValue(new YamlScalarNode(name), out YamlNode? value) && value is YamlScalarNode scalar ? scalar.Value : null;

        if (Field("doc_type") != document.DocType)
        {
            findings.Add(new Finding("doc_type_mismatch", document.Path, $"frontmatter doc_type '{Field("doc_type")}' differs from the declared '{document.DocType}'"));
        }

        if (string.IsNullOrWhiteSpace(Field("owner")))
        {
            findings.Add(new Finding("missing_owner", document.Path, "frontmatter names no owner"));
        }

        if (document.Generator is not null)
        {
            if (Field("generated") != "true" || string.IsNullOrWhiteSpace(Field("source_of_truth")))
            {
                findings.Add(new Finding("missing_frontmatter", document.Path, "generated documents declare generated: true and source_of_truth"));
            }
        }
        else if (!DateOnly.TryParseExact(Field("last_verified"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            findings.Add(new Finding("missing_frontmatter", document.Path, "hand-authored documents declare last_verified: yyyy-MM-dd"));
        }
    }

    private static IEnumerable<GovernedDocument> ExpandDocuments(CommandContext context, JsonElement manifest)
    {
        foreach (JsonElement entry in manifest.GetProperty("documents").EnumerateArray())
        {
            yield return new GovernedDocument(
                entry.GetProperty("path").GetString()!,
                entry.GetProperty("doc_type").GetString()!,
                entry.TryGetProperty("max_lines", out JsonElement max) ? max.GetInt32() : null,
                entry.TryGetProperty("generator", out JsonElement generator) ? generator.GetString() : null);
        }

        if (manifest.TryGetProperty("document_sets", out JsonElement sets))
        {
            foreach (JsonElement set in sets.EnumerateArray())
            {
                string directory = set.GetProperty("directory").GetString()!;
                string fullDirectory = context.Resolve(directory);
                if (!Directory.Exists(fullDirectory))
                {
                    continue;
                }

                foreach (string file in Directory.EnumerateFiles(fullDirectory, set.GetProperty("pattern").GetString()!).Order(StringComparer.Ordinal))
                {
                    yield return new GovernedDocument(
                        $"{directory}/{Path.GetFileName(file)}",
                        set.GetProperty("doc_type").GetString()!,
                        set.TryGetProperty("max_lines", out JsonElement max) ? max.GetInt32() : null,
                        null);
                }
            }
        }
    }

    private static IReadOnlySet<string> KnownInvariantIds(CommandContext context, List<Finding> findings)
    {
        if (!context.Exists(InvariantRegistry.DefaultPath))
        {
            findings.Add(new Finding("missing_registry", InvariantRegistry.DefaultPath, "unknown-id checks need the registry"));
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

    private sealed record GovernedDocument(string Path, string DocType, int? MaxLines, string? Generator);
}
