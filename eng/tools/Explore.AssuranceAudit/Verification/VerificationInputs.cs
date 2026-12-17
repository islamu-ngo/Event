using System.Security.Cryptography;
using System.Text;

namespace Explore.AssuranceAudit.Verification;

internal sealed record VerificationInputs(string Head, string Index, string Sources, string Tool)
{
    public string Profile { get; } = "Release/net10.0/constrained/pure/v1";

    internal static VerificationInputs Capture()
    {
        string head = VerificationCommand.Git("rev-parse", "--verify", "HEAD").Trim();
        string index = Digest(VerificationCommand.Git("ls-files", "--stage", "-z"));
        string tool = HashFiles([typeof(VerificationCommand).Assembly.Location,
            Environment.ProcessPath ?? throw new InvalidDataException()]);
        return new(head, index, HashFiles(Inputs()), tool);
    }

    // Include linked, untracked and ignored compilation inputs, not just changed tracked paths.
    private static IEnumerable<string> Inputs()
    {
        yield return "global.json";
        yield return "NuGet.Config";
        yield return ".editorconfig";
        yield return "eng/verify";
        yield return "schemas/moderation-capabilities.json";
        foreach (var dir in new[] { ".", "src", "tests", "eng", "eng/tools" })
            foreach (var file in Directory.EnumerateFiles(dir).Where(IsBuildInput))
                yield return file;
        foreach (string project in new[]
        {
            "eng/tools/Explore.AssuranceAudit", "tests/Shared", "tests/Event.Domain.UnitTests",
            "tests/Event.Application.UnitTests", "src/Event.Wire.Contracts", "src/Explore.Application",
            "src/Explore.Domain", "src/Explore.ServiceDefaults", "src/ISLAMU.Moderation.Domain",
            "src/ISLAMU.Moderation.Application"
        })
            foreach (var file in Tree(project, buildInputs: true))
                yield return file;
    }

    private static bool IsBuildInput(string path) =>
        Path.GetExtension(path) is ".cs" or ".csproj" or ".props" or ".targets" or ".resx" or ".globalconfig" or ".rsp"
        || Path.GetFileName(path) is "packages.lock.json" or ".editorconfig" or "testconfig.json";

    internal static IEnumerable<string> Tree(string directory, bool buildInputs)
    {
        CheckedAttributes(directory);
        foreach (string path in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = CheckedAttributes(path);
            if (!attributes.HasFlag(FileAttributes.Directory))
            {
                if (!buildInputs || IsBuildInput(path)) yield return path;
                continue;
            }
            if (buildInputs && IsGeneratedDirectory(path)) continue;
            foreach (var file in Tree(path, buildInputs)) yield return file;
        }
    }

    private static bool IsGeneratedDirectory(string path) => Path.GetFileName(path) is "bin" or "obj" or "TestResults";

    private static FileAttributes CheckedAttributes(string path)
    {
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException();
        return attributes;
    }

    internal static string HashFiles(IEnumerable<string> paths)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path + "\0"));
            hash.AppendData(Convert.FromHexString(HashFile(path)));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    internal static string HashFile(string path)
    {
        CheckedAttributes(path);
        using var input = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }

    internal static string Digest(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
