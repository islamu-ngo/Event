using System.Diagnostics;

namespace Explore.AssuranceAudit.Governance;

/// <summary>Reads repository files as they were at another revision.</summary>
public interface IRevisionReader
{
    /// <summary>Resolves the merge base of <paramref name="baseRevision"/> and HEAD.</summary>
    string MergeBase(string baseRevision);

    /// <summary>Returns the file content at <paramref name="revision"/>, or null when the path did not exist there.</summary>
    string? ReadAt(string revision, string repositoryPath);
}

/// <summary>
/// Read-only git access through the git CLI. Failures to resolve a revision throw, so a missing base (for example a
/// shallow CI checkout) fails closed instead of silently comparing against the working tree.
/// </summary>
public sealed class GitRevisionReader(string repositoryRoot) : IRevisionReader
{
    public string MergeBase(string baseRevision) =>
        Run(["merge-base", baseRevision, "HEAD"], out string output) == 0
            ? output.Trim()
            : throw new InvalidOperationException($"cannot resolve the merge base of '{baseRevision}' and HEAD; fetch full history (actions/checkout fetch-depth: 0) or pass --base <revision>");

    public string? ReadAt(string revision, string repositoryPath)
    {
        if (Run(["cat-file", "-e", $"{revision}:{repositoryPath}"], out _) != 0)
        {
            return null;
        }

        return Run(["show", $"{revision}:{repositoryPath}"], out string content) == 0
            ? content.ReplaceLineEndings("\n")
            : throw new InvalidOperationException($"cannot read '{repositoryPath}' at '{revision}'");
    }

    private int Run(IReadOnlyList<string> arguments, out string output)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("git could not be started");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        _ = standardError.GetAwaiter().GetResult();
        output = standardOutput.GetAwaiter().GetResult();
        return process.ExitCode;
    }
}
