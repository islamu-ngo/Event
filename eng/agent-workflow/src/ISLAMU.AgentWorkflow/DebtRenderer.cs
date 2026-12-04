using System.Globalization;
using System.Text;
using System.Text.Json;
using ISLAMU.AgentWorkflow.Commands;

namespace ISLAMU.AgentWorkflow;

/// <summary>An architectural temporary from <c>eng/enforcement/temporaries.json</c>.</summary>
public sealed record Temporary(string Id, string Kind, string Path, string Owner, string RemovalCondition, string ExpiresOn);

/// <summary>A retired rule that described a defect, with the invariant that replaces it.</summary>
public sealed record Tombstone(string Source, int Number, string Title, string Replacement, string Message);

/// <summary>Renders <c>docs/internal/DEBT_REGISTER.md</c>: the only home for known deviations.</summary>
public static class DebtRenderer
{
    public const string OutputPath = "docs/internal/DEBT_REGISTER.md";
    public const string TemporariesPath = "eng/enforcement/temporaries.json";
    public const string RetiredRuleMapPath = "eng/enforcement/retired-rule-map.json";

    public static IReadOnlyList<Tombstone> ReadTombstones(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return new[] { ("agents_critical_rules", "AGENTS.md"), ("quick_reference_rules", "QUICK_REFERENCE.md") }
            .SelectMany(section => document.RootElement.GetProperty(section.Item1).EnumerateArray()
                .Where(rule => rule.TryGetProperty("tombstone", out _))
                .Select(rule => new Tombstone(
                    section.Item2,
                    rule.GetProperty("number").GetInt32(),
                    rule.GetProperty("title").GetString()!,
                    string.Join(", ", rule.GetProperty("invariants").EnumerateArray().Select(id => id.GetString())),
                    rule.GetProperty("tombstone").GetString()!)))
            .OrderBy(tombstone => tombstone.Source, StringComparer.Ordinal)
            .ThenBy(tombstone => tombstone.Number)
            .ToArray();
    }
    public const string RegenerateCommand = "dotnet run --project eng/agent-workflow/src/ISLAMU.AgentWorkflow -- render-debt";

    public static IReadOnlyList<Temporary> ReadTemporaries(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("temporaries").EnumerateArray()
            .Select(entry => new Temporary(
                entry.GetProperty("id").GetString()!,
                entry.GetProperty("kind").GetString()!,
                entry.GetProperty("path").GetString()!,
                entry.GetProperty("owner").GetString()!,
                entry.GetProperty("removal_condition").GetString()!,
                entry.GetProperty("expires_on").GetString()!))
            .OrderBy(temporary => temporary.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public static string Render(IReadOnlyList<Allowlist> allowlists, IReadOnlyList<Temporary> temporaries, IReadOnlyList<Tombstone> tombstones)
    {
        var builder = new StringBuilder();
        builder.Append(GeneratedArtifact.MarkdownHeader("debt", "maintainers", "eng/enforcement/allowlists/*.json, eng/enforcement/temporaries.json", RegenerateCommand, "Debt Register"));
        builder.Append("""

            What is still wrong, and who removes it. Nothing here is guidance: every row is a known deviation from an
            invariant in [INVARIANTS.md](INVARIANTS.md). Ratcheted debt may only shrink (`census --check` compares against
            the allowlists at the merge base); temporaries fail CI once they expire.

            ## Ratcheted debt

            | Invariant | Owner | Files | Occurrences | Kinds | Earliest expiry |
            |---|---|---|---|---|---|

            """);

        foreach (Allowlist allowlist in allowlists.OrderBy(allowlist => allowlist.Invariant, StringComparer.Ordinal))
        {
            string owners = string.Join(", ", allowlist.Entries.Select(entry => entry.Owner).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
            string kinds = string.Join(", ", allowlist.Entries.GroupBy(entry => entry.Kind).OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => $"{group.Key} ×{group.Count()}"));
            string expiry = allowlist.Entries.Select(entry => entry.ExpiresOn).Order(StringComparer.Ordinal).FirstOrDefault() ?? "—";
            builder.Append(CultureInfo.InvariantCulture,
                $"| `{allowlist.Invariant}` | {Fallback(owners)} | {allowlist.Entries.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).Count()} | {allowlist.Total} | {Fallback(kinds)} | {expiry} |\n");
        }

        builder.Append("""

            ## Architectural temporaries

            | Id | Kind | Path | Owner | Removal condition | Expires |
            |---|---|---|---|---|---|

            """);
        foreach (Temporary temporary in temporaries)
        {
            builder.Append(CultureInfo.InvariantCulture,
                $"| `{temporary.Id}` | {temporary.Kind} | `{temporary.Path}` | {temporary.Owner} | {GeneratedArtifact.Cell(temporary.RemovalCondition)} | {temporary.ExpiresOn} |\n");
        }

        builder.Append("""

            ## Retired defect-rules (tombstones)

            These former rules documented a defect as if it were intended. They are not guidance.

            | Former rule | Title | Replaced by | Status |
            |---|---|---|---|

            """);
        foreach (Tombstone tombstone in tombstones)
        {
            builder.Append(CultureInfo.InvariantCulture,
                $"| {tombstone.Source} #{tombstone.Number} | {GeneratedArtifact.Cell(tombstone.Title)} | `{tombstone.Replacement}` | {GeneratedArtifact.Cell(tombstone.Message)} |\n");
        }

        builder.Append("\n## Per-file ledger\n");
        foreach (Allowlist allowlist in allowlists.OrderBy(allowlist => allowlist.Invariant, StringComparer.Ordinal))
        {
            builder.Append(CultureInfo.InvariantCulture, $"\n### `{allowlist.Invariant}` ({allowlist.Total})\n\n");
            if (allowlist.Entries.Count == 0)
            {
                builder.Append("No remaining occurrences; the ratchet holds this invariant at zero.\n");
                continue;
            }

            foreach (AllowlistEntry entry in allowlist.Entries.OrderBy(entry => entry.Path, StringComparer.Ordinal).ThenBy(entry => entry.Fingerprint, StringComparer.Ordinal))
            {
                builder.Append(CultureInfo.InvariantCulture, $"- `{entry.Path}` — {entry.Fingerprint} ×{entry.Count}\n");
            }
        }

        return builder.ToString();
    }

    private static string Fallback(string value) => value.Length == 0 ? "—" : value;
}
