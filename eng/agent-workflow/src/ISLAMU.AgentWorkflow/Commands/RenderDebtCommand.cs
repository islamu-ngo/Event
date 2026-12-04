namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Renders docs/internal/DEBT_REGISTER.md from the allowlists and the temporaries ledger.</summary>
public sealed class RenderDebtCommand : IGovernanceCommand
{
    public string Name => "render-debt";

    public string Usage => "render-debt [--check]";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments)
    {
        if (arguments is not ([] or [GeneratedArtifact.CheckFlag]))
        {
            return context.UsageError(Usage);
        }

        var findings = new List<Finding>();
        var allowlists = new List<Allowlist>();
        foreach (string invariant in Census.Invariants)
        {
            string path = Allowlist.PathFor(invariant);
            if (!context.Exists(path))
            {
                findings.Add(new Finding("missing_allowlist", path, "run census --update to bootstrap it"));
                continue;
            }

            var (allowlist, parseFindings) = Allowlist.Parse(context.ReadText(path), path, invariant);
            findings.AddRange(parseFindings);
            if (allowlist is not null)
            {
                allowlists.Add(allowlist);
            }
        }

        if (findings.Count > 0)
        {
            return context.Report(findings, string.Empty);
        }

        IReadOnlyList<Tombstone> tombstones = context.Exists(DebtRenderer.RetiredRuleMapPath)
            ? DebtRenderer.ReadTombstones(context.ReadText(DebtRenderer.RetiredRuleMapPath))
            : [];
        string content = DebtRenderer.Render(allowlists, DebtRenderer.ReadTemporaries(context.ReadText(DebtRenderer.TemporariesPath)), tombstones);
        return GeneratedArtifact.WriteOrCheck(context, DebtRenderer.OutputPath, content, check: arguments.Count == 1, DebtRenderer.RegenerateCommand);
    }
}
