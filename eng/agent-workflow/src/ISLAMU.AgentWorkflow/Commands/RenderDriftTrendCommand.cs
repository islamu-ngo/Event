using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Renders docs/internal/DRIFT_TREND.md from the dated census history snapshots.</summary>
public sealed class RenderDriftTrendCommand : IGovernanceCommand
{
    public const string OutputPath = "docs/internal/DRIFT_TREND.md";
    private const string RegenerateCommand = "dotnet run --project eng/agent-workflow/src/ISLAMU.AgentWorkflow -- render-drift-trend";

    public string Name => "render-drift-trend";

    public string Usage => "render-drift-trend [--check]";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments)
    {
        if (arguments is not ([] or [GeneratedArtifact.CheckFlag]))
        {
            return context.UsageError(Usage);
        }

        string directory = context.Resolve(CensusCommand.HistoryDirectory);
        CensusSnapshot[] snapshots = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.json")
                .Order(StringComparer.Ordinal)
                .Select(path => JsonSerializer.Deserialize<CensusSnapshot>(File.ReadAllText(path, CommandContext.Utf8NoBom), Allowlist.JsonOptions)!)
                .OrderBy(snapshot => snapshot.Date, StringComparer.Ordinal)
                .ToArray()
            : [];

        return GeneratedArtifact.WriteOrCheck(context, OutputPath, Render(snapshots), check: arguments.Count == 1, RegenerateCommand);
    }

    public static string Render(IReadOnlyList<CensusSnapshot> snapshots)
    {
        var builder = new StringBuilder();
        builder.Append(GeneratedArtifact.MarkdownHeader("debt", "maintainers", CensusCommand.HistoryDirectory, RegenerateCommand, "Drift Trend"));
        builder.Append("""

            How ratcheted debt moves over time. Each row comes from a dated snapshot that `census --update` records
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
