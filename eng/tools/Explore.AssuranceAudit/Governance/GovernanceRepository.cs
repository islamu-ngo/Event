using System.Text;

namespace Explore.AssuranceAudit.Governance;

/// <summary>One governance finding: a stable code, the file or entry it concerns, and the corrective message.</summary>
public sealed record GovernanceFinding(string Code, string Subject, string Message)
{
    public override string ToString() => $"{Code}: {Subject}: {Message}";
}

/// <summary>
/// Repository-relative file access for governance checks and generators. Text is read as strict UTF-8 with LF line
/// endings and written as UTF-8 without BOM with LF, so output is byte-identical on every platform.
/// </summary>
public sealed class GovernanceRepository(string root)
{
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public string Root { get; } = Path.GetFullPath(root);

    /// <summary>Walks up from <paramref name="start"/> to the directory that holds <c>Explore.slnx</c>.</summary>
    public static GovernanceRepository Discover(string start)
    {
        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Explore.slnx")))
            {
                return new GovernanceRepository(directory.FullName);
            }
        }

        throw new InvalidOperationException($"No Explore.slnx found above '{start}'.");
    }

    public string Resolve(string repositoryPath) =>
        Path.GetFullPath(Path.Combine(Root, repositoryPath.Replace('/', Path.DirectorySeparatorChar)));

    public bool Exists(string repositoryPath)
    {
        string fullPath = Resolve(repositoryPath);
        return File.Exists(fullPath) || Directory.Exists(fullPath);
    }

    public string ReadText(string repositoryPath) =>
        File.ReadAllText(Resolve(repositoryPath), Utf8NoBom).ReplaceLineEndings("\n");

    public void WriteText(string repositoryPath, string content)
    {
        string fullPath = Resolve(repositoryPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content.ReplaceLineEndings("\n"), Utf8NoBom);
    }

    /// <summary>Repository-relative paths of the files directly inside <paramref name="directory"/>, ordinally sorted.</summary>
    public IReadOnlyList<string> Files(string directory, string pattern)
    {
        string fullPath = Resolve(directory);
        return Directory.Exists(fullPath)
            ? Directory.EnumerateFiles(fullPath, pattern).Select(file => $"{directory}/{Path.GetFileName(file)}").Order(StringComparer.Ordinal).ToArray()
            : [];
    }
}
