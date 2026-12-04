using ISLAMU.AgentWorkflow.Commands;

namespace ISLAMU.AgentWorkflow;

/// <summary>
/// Composition root for the repository governance tool: parses the command name, dispatches to one handler and
/// maps the outcome to the shared exit-code contract (0 success, 2 validation failure, 64 usage error).
/// </summary>
public static class Program
{
    private static readonly IGovernanceCommand[] Commands =
    [
        new ValidateCommitCommand(),
        new ValidateIntentsCommand(),
        new ValidateInvariantsCommand(),
        new RenderInvariantsCommand(),
        new CensusCommand(),
        new RenderDebtCommand(),
        new RenderDriftTrendCommand(),
        new ValidateContextCommand(),
    ];

    public static int Main(string[] args) =>
        Run(args, new CommandContext(
            Directory.GetCurrentDirectory(), Console.Out, Console.Error, DateOnly.FromDateTime(DateTime.UtcNow)));

    public static int Run(IReadOnlyList<string> args, CommandContext context)
    {
        if (args.Count == 0 || args[0] is "--help" or "-h")
        {
            WriteHelp(context.Out);
            return ExitCodes.Success;
        }

        IGovernanceCommand? command = Commands.SingleOrDefault(candidate => string.Equals(candidate.Name, args[0], StringComparison.Ordinal));
        if (command is null)
        {
            context.Error.WriteLine($"usage_error: unknown command '{args[0]}'");
            return ExitCodes.Usage;
        }

        try
        {
            return command.Execute(context, args.Skip(1).ToArray());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            context.Error.WriteLine($"io_error: {command.Name}: {exception.GetType().Name}: {exception.Message}");
            return ExitCodes.ValidationFailure;
        }
    }

    private static void WriteHelp(TextWriter output)
    {
        output.WriteLine("usage: islamu-agent-workflow <command> [arguments]");
        foreach (IGovernanceCommand command in Commands.OrderBy(command => command.Name, StringComparer.Ordinal))
        {
            output.WriteLine($"  {command.Usage}");
        }

        output.WriteLine("exit codes: 0 success, 2 validation failure, 64 usage error");
    }
}
