namespace Event.Architecture.Tests;

using System.Text;
using Explore.AssuranceAudit.Governance;

/// <summary>
/// A throwaway repository on disk for governance tests. Tests write real files and run the governance code
/// against it; <see cref="MergeBaseFiles"/> stands in for git when the census reads allowlists at the merge base.
/// </summary>
internal sealed class GovernanceTestRepository : IDisposable
{
    public GovernanceTestRepository()
    {
        Root = Path.Combine(Path.GetTempPath(), $"governance-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
        Repository = new GovernanceRepository(Root);
    }

    public string Root { get; }

    public GovernanceRepository Repository { get; }

    /// <summary>Files as they were at the merge base; null makes merge-base resolution fail like a shallow clone.</summary>
    public Dictionary<string, string>? MergeBaseFiles { get; set; } = [];

    public string LastOut { get; private set; } = string.Empty;

    public string LastError { get; private set; } = string.Empty;

    public GovernanceTestRepository Write(string repositoryPath, string content)
    {
        string fullPath = Path.Combine(Root, repositoryPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content.ReplaceLineEndings("\n"), new UTF8Encoding(false));
        return this;
    }

    public string Read(string repositoryPath) => Repository.ReadText(repositoryPath);

    public bool Exists(string repositoryPath) => Repository.Exists(repositoryPath);

    /// <summary>Runs the census CLI (<c>Explore.AssuranceAudit &lt;root&gt; --census ...</c>) against this repository.</summary>
    public int Census(DateOnly today, params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = CensusCli.Run(Root, arguments, output, error, today, new FixtureRevisions(MergeBaseFiles));
        LastOut = output.ToString();
        LastError = error.ToString();
        return exitCode;
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    private sealed class FixtureRevisions(Dictionary<string, string>? files) : IRevisionReader
    {
        public string MergeBase(string baseRevision) =>
            files is null ? throw new InvalidOperationException($"cannot resolve the merge base of '{baseRevision}' and HEAD") : "fixture-base";

        public string? ReadAt(string revision, string repositoryPath) => files?.GetValueOrDefault(repositoryPath);
    }
}
