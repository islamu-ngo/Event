namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Renders docs/internal/INVARIANTS.md from the registry, or with --check fails when the committed view drifted.</summary>
public sealed class RenderInvariantsCommand : IGovernanceCommand
{
    public string Name => "render-invariants";

    public string Usage => "render-invariants [--check]";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments)
    {
        if (arguments is not ([] or [GeneratedArtifact.CheckFlag]))
        {
            return context.UsageError(Usage);
        }

        var (invariants, findings) = InvariantRegistry.Parse(context.ReadText(InvariantRegistry.DefaultPath));
        if (findings.Count > 0)
        {
            return context.Report(findings, string.Empty);
        }

        return GeneratedArtifact.WriteOrCheck(
            context, InvariantRenderer.OutputPath, InvariantRenderer.Render(invariants),
            check: arguments.Count == 1, InvariantRenderer.RegenerateCommand);
    }
}
