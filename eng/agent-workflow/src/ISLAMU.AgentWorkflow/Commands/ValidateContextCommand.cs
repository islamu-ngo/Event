namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Validates the governed agent-context surface (types, owners, budgets, truthfulness, generated freshness).</summary>
public sealed class ValidateContextCommand : IGovernanceCommand
{
    public string Name => "validate-context";

    public string Usage => "validate-context";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments)
    {
        if (arguments.Count != 0)
        {
            return context.UsageError(Usage);
        }

        CommandContext quiet = context with { Out = TextWriter.Null, Error = TextWriter.Null };
        IReadOnlyList<Finding> findings = ContextValidator.Validate(
            context, generator => Program.Run([generator, GeneratedArtifact.CheckFlag], quiet));
        return context.Report(findings, "context_valid");
    }
}
