using System.Text;

namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Process exit codes shared by every governance command (contract recorded in eng/enforcement/policy.json).</summary>
public static class ExitCodes
{
    public const int Success = 0;
    public const int ValidationFailure = 2;
    public const int Usage = 64;
}

/// <summary>One governance finding, written to stderr as <c>code: subject: message</c>.</summary>
public sealed record Finding(string Code, string Subject, string Message)
{
    public override string ToString() => $"{Code}: {Subject}: {Message}";
}

/// <summary>
/// Everything a command may touch: the repository root it resolves relative paths against, the two output
/// streams and the evaluation date (injected so expiry rules are testable).
/// </summary>
public sealed record CommandContext(string RepositoryRoot, TextWriter Out, TextWriter Error, DateOnly Today)
{
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Read-only access to other revisions; replaced by a fixture in tests.</summary>
    public IRevisionReader Revisions { get; init; } = new GitRevisionReader(RepositoryRoot);

    public string Resolve(string repositoryPath) =>
        Path.GetFullPath(Path.Combine(RepositoryRoot, repositoryPath.Replace('/', Path.DirectorySeparatorChar)));

    public bool Exists(string repositoryPath)
    {
        string fullPath = Resolve(repositoryPath);
        return File.Exists(fullPath) || Directory.Exists(fullPath);
    }

    public string ReadText(string repositoryPath) =>
        File.ReadAllText(Resolve(repositoryPath), Utf8NoBom).ReplaceLineEndings("\n");

    /// <summary>Writes findings in ordinal order and returns the matching exit code.</summary>
    public int Report(IReadOnlyCollection<Finding> findings, string successCode)
    {
        if (findings.Count == 0)
        {
            Out.WriteLine(successCode);
            return ExitCodes.Success;
        }

        foreach (string line in findings.Select(finding => finding.ToString()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            Error.WriteLine(line);
        }

        return ExitCodes.ValidationFailure;
    }

    public int UsageError(string usage)
    {
        Error.WriteLine($"usage_error: {usage}");
        return ExitCodes.Usage;
    }
}

/// <summary>A governance command: deterministic, non-interactive, exit-code driven.</summary>
public interface IGovernanceCommand
{
    string Name { get; }

    string Usage { get; }

    int Execute(CommandContext context, IReadOnlyList<string> arguments);
}
