namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Validates the invariant registry's structure and every cross-file gate, allowlist and exemplar reference.</summary>
public sealed class ValidateInvariantsCommand : IGovernanceCommand
{
    public string Name => "validate-invariants";

    public string Usage => $"validate-invariants [{InvariantRegistry.DefaultPath}]";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments)
    {
        if (arguments.Count > 1)
        {
            return context.UsageError(Usage);
        }

        string path = arguments.Count == 1 ? arguments[0] : InvariantRegistry.DefaultPath;
        if (!context.Exists(path))
        {
            return context.Report([new Finding("missing_registry", path, "registry file does not exist")], string.Empty);
        }

        var (invariants, findings) = InvariantRegistry.Parse(context.ReadText(path), path);
        List<Finding> all = [.. findings];
        if (findings.Count == 0)
        {
            all.AddRange(InvariantRegistry.ValidateReferences(invariants, context));
        }

        return context.Report(all, $"invariants_valid: {invariants.Count}");
    }
}
