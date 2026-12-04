using System.Globalization;
using System.Text;

namespace ISLAMU.AgentWorkflow;

/// <summary>Renders the invariant registry to <c>docs/internal/INVARIANTS.md</c> deterministically.</summary>
public static class InvariantRenderer
{
    public const string OutputPath = "docs/internal/INVARIANTS.md";
    public const string RegenerateCommand = "dotnet run --project eng/agent-workflow/src/ISLAMU.AgentWorkflow -- render-invariants";

    public static string Render(IReadOnlyList<Invariant> invariants)
    {
        var builder = new StringBuilder();
        builder.Append(GeneratedArtifact.MarkdownHeader("invariant", "maintainers", InvariantRegistry.DefaultPath, RegenerateCommand, "Invariants"));
        builder.Append(CultureInfo.InvariantCulture, $"""

            What must never happen in this repository. Each invariant has a stable id that documents, rules, skills,
            plans and commit trailers cite. Status `enforced` means the named gate fails when the invariant is broken;
            `ratcheted` means existing debt is frozen in a shrink-only allowlist; `planned` names who delivers the gate.
            Known deviations live in [DEBT_REGISTER.md](DEBT_REGISTER.md), not here.

            | Status | Count |
            |---|---|

            """);

        foreach (var group in invariants.GroupBy(invariant => invariant.Status).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            builder.Append(CultureInfo.InvariantCulture, $"| `{group.Key}` | {group.Count()} |\n");
        }

        builder.Append(CultureInfo.InvariantCulture, $"| **total** | {invariants.Count} |\n\n");
        builder.Append("| ID | Invariant | Surface | Owner | Status | Gate or target |\n");
        builder.Append("|---|---|---|---|---|---|\n");
        foreach (Invariant invariant in invariants.OrderBy(invariant => invariant.Id, StringComparer.Ordinal))
        {
            string polarity = invariant.Polarity == "must_not" ? "**Must not.** " : "**Must.** ";
            string enforcement = invariant.Gate is not null
                ? invariant.Gate.Describe() + (invariant.Allowlist is null ? string.Empty : $"; allowlist `{invariant.Allowlist}`")
                : invariant.Target is not null ? $"{invariant.Target.By}: {invariant.Target.Description}" : string.Empty;
            builder.Append(CultureInfo.InvariantCulture,
                $"| `{invariant.Id}` | {polarity}{GeneratedArtifact.Cell(invariant.Statement)} | {invariant.SurfaceClass} / {invariant.Area} | {invariant.Owner} | `{invariant.Status}` | {GeneratedArtifact.Cell(enforcement)} |\n");
        }

        return builder.ToString();
    }
}
