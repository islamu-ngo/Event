namespace Explore.AssuranceAudit.Governance;

/// <summary>
/// Every generated governance artifact, rendered in memory from its machine source. The generator script writes
/// these; <c>Event.Architecture.Tests</c> compares them with the committed files, so one rendering path serves both.
/// </summary>
public static class GovernanceViews
{
    public static IReadOnlyList<(string Path, string Content)> RenderAll(GovernanceRepository repository)
    {
        var (invariants, registryFindings) = InvariantRegistry.Parse(repository.ReadText(InvariantRegistry.DefaultPath));
        if (registryFindings.Count > 0)
        {
            throw new InvalidOperationException("The invariant registry is invalid: " + string.Join("; ", registryFindings));
        }

        var allowlists = new List<Allowlist>();
        foreach (string invariant in Census.Invariants)
        {
            string path = Allowlist.PathFor(invariant);
            var (allowlist, findings) = Allowlist.Parse(repository.ReadText(path), path, invariant);
            if (allowlist is null || findings.Count > 0)
            {
                throw new InvalidOperationException($"The allowlist {path} is invalid: " + string.Join("; ", findings));
            }

            allowlists.Add(allowlist);
        }

        IReadOnlyList<Tombstone> tombstones = repository.Exists(DebtRenderer.RetiredRuleMapPath)
            ? DebtRenderer.ReadTombstones(repository.ReadText(DebtRenderer.RetiredRuleMapPath))
            : [];

        return
        [
            (InvariantRenderer.OutputPath, InvariantRenderer.Render(invariants)),
            (DebtRenderer.OutputPath, DebtRenderer.Render(allowlists, DebtRenderer.ReadTemporaries(repository.ReadText(DebtRenderer.TemporariesPath)), tombstones)),
            (DriftTrendRenderer.OutputPath, DriftTrendRenderer.Render(DriftTrendRenderer.ReadHistory(repository))),
        ];
    }

    /// <summary>Paths whose committed bytes differ from their rendering (missing files count as stale).</summary>
    public static IReadOnlyList<GovernanceFinding> FindStale(GovernanceRepository repository) =>
        RenderAll(repository)
            .Where(view => !repository.Exists(view.Path) || repository.ReadText(view.Path) != view.Content)
            .Select(view => new GovernanceFinding("generated_stale", view.Path,
                $"generated file is missing or was edited by hand; edit its source and run: {GeneratedArtifact.RegenerateCommand}"))
            .ToArray();
}
