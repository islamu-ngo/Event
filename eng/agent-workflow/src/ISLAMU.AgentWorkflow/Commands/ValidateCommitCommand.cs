namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>
/// Guards an intended <c>git commit</c> invocation: only distinct, literal, repository-relative file paths after a
/// single <c>--</c> separator are accepted, so a commit can never sweep in unrelated or untracked work.
/// </summary>
public sealed class ValidateCommitCommand : IGovernanceCommand
{
    public string Name => "validate-commit";

    public string Usage => "validate-commit -- git commit <options> -- <literal-file>...";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0 || arguments[0] != "--")
        {
            return context.UsageError(Usage);
        }

        string[] command = arguments.Skip(1).ToArray();
        int separator = Array.LastIndexOf(command, "--");
        if (command is not ["git", "commit", ..] || separator < 2 || separator == command.Length - 1 ||
            Array.IndexOf(command, "--") != separator ||
            command[2..separator].Any(option => option is "-a" or "--all" or "--pathspec-from-file" or "--pathspec-file-nul" ||
                option.StartsWith("--pathspec-from-file=", StringComparison.Ordinal)))
        {
            return Fail(context);
        }

        string[] paths = command[(separator + 1)..];
        return paths.All(path => IsLiteralFilePath(context, path)) && paths.Distinct(StringComparer.Ordinal).Count() == paths.Length
            ? context.Report([], "commit_paths_literal")
            : Fail(context);
    }

    private static int Fail(CommandContext context) =>
        context.Report([new Finding("unsafe_commit_paths", "git commit", "only distinct literal file paths after a single -- separator are allowed")], "commit_paths_literal");

    private static bool IsLiteralFilePath(CommandContext context, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path is "." or ".." || path[0] == ':' ||
            Path.IsPathRooted(path) || path.Contains('\\', StringComparison.Ordinal) || path.EndsWith('/') ||
            path.IndexOfAny(['*', '?', '[', ']', '\0']) >= 0 || path.Any(char.IsControl) || Directory.Exists(context.Resolve(path)))
        {
            return false;
        }

        return path.Split('/', StringSplitOptions.None)
            .All(segment => segment.Length > 0 && segment is not "." and not "..");
    }
}
