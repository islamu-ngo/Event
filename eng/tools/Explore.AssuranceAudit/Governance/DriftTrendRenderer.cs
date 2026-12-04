using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Explore.AssuranceAudit.Governance;

/// <summary>Renders <c>docs/internal/DRIFT_TREND.md</c> from the dated census history snapshots.</summary>
public static class DriftTrendRenderer
{
    public const string OutputPath = "docs/internal/DRIFT_TREND.md";

    public static IReadOnlyList<CensusSnapshot> ReadHistory(GovernanceRepository repository) =>
        repository.Files(CensusWorkflow.HistoryDirectory, "*.json")
            .Select(path => JsonSerializer.Deserialize<CensusSnapshot>(repository.ReadText(path), Allowlist.JsonOptions)!)
            .OrderBy(snapshot => snapshot.Date, StringComparer.Ordinal)
            .ToArray();

    public static string Render(IReadOnlyList<CensusSnapshot> snapshots)
    {
        var builder = new StringBuilder();
        builder.Append(GeneratedArtifact.MarkdownHeader("debt", "maintainers", CensusWorkflow.HistoryDirectory, "Drift Trend"));
        builder.Append("""

            How ratcheted debt moves over time. Each row comes from a dated snapshot that the census update records
            whenever an allowlist shrinks; the delta compares with the previous snapshot of the same invariant.

            | Date | Invariant | Files | Occurrences | Delta |
            |---|---|---|---|---|

            """);

        var previous = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (CensusSnapshot snapshot in snapshots)
        {
            foreach (CensusTotal total in snapshot.Families.OrderBy(total => total.Invariant, StringComparer.Ordinal))
            {
                string delta = previous.TryGetValue(total.Invariant, out int before)
                    ? (total.Occurrences - before).ToString("+0;-0;0", CultureInfo.InvariantCulture)
                    : "baseline";
                previous[total.Invariant] = total.Occurrences;
                builder.Append(CultureInfo.InvariantCulture,
                    $"| {snapshot.Date} | `{total.Invariant}` | {total.Files} | {total.Occurrences} | {delta} |\n");
            }
        }

        return builder.ToString();
    }
}
