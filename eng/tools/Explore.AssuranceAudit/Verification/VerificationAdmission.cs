using System.Globalization;

namespace Explore.AssuranceAudit.Verification;

internal static class VerificationAdmission
{
    // Both pure assemblies stay on the constrained profile. A future VM budget
    // is separate, never inferred from host availability or a daemon default.
    internal static string Check(long memory, long disk, long required, long engine) =>
        (memory, disk, required, engine) switch
        {
            ( < 0, _, _, _) => "unknown-host",
            (_, < 0, _, _) => "unknown-disk",
            ( < 4096, _, _, _) => "insufficient-host",
            (_, < 2048, _, _) => "insufficient-disk",
            (_, _, 0, _) => "admitted",
            (_, _, < 0, _) or (_, _, _, < 0) => "unknown-engine",
            _ when engine < required => "insufficient-engine",
            _ => "admitted"
        };

    internal static bool SameEngine(string admitted, string observed) =>
        !string.IsNullOrWhiteSpace(admitted) && admitted == observed;

    internal static string Verify(string id, CapabilitySelection plan)
    {
        string scratch = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "agent-tmp");
        if (!PrivateScratch(scratch, Path.GetTempPath()) ||
            Environment.GetEnvironmentVariable("ISLAMU_EXECUTION_PROFILE") != "constrained")
            return "blocked-profile";
        string slot = Path.Combine(scratch, "event-restoration-verification.lock");
        string[] owner = File.ReadAllText(slot + ".owner").TrimEnd().Split(' ');
        if (owner is not ["1", var boot, var session, var start, var run, var nonce] || run != id ||
            nonce != Environment.GetEnvironmentVariable("EVENT_VERIFY_NONCE") ||
            boot != File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim() ||
            !int.TryParse(session, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || pid <= 1 ||
            Fields("/proc/self/stat")[3] != session || Fields($"/proc/{pid}/stat")[19] != start ||
            new FileInfo($"/proc/{pid}/fd/9").LinkTarget != slot ||
            !File.ReadLines($"/proc/{pid}/fdinfo/9").Any(line => line.StartsWith("lock:", StringComparison.Ordinal)
                && line.Contains("FLOCK", StringComparison.Ordinal) && line.Contains("WRITE", StringComparison.Ordinal)))
            return "blocked-owner";

        if (plan.Projects.Any(selection => !File.Exists(selection.Project) ||
            !File.Exists($"tests/{selection.Assembly}/packages.lock.json"))) return "blocked-prerequisites";

        return Check(Budget("EVENT_VERIFY_MEMORY"), Budget("EVENT_VERIFY_DISK"), required: 0, engine: -1);
    }

    internal static bool PrivateScratch(string scratch, string effectivePath) =>
        OperatingSystem.IsLinux() && Path.TrimEndingDirectorySeparator(effectivePath) == scratch &&
        new DirectoryInfo(scratch) is { Exists: true, LinkTarget: null } &&
        File.GetUnixFileMode(scratch) == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    private static long Budget(string key) =>
        long.TryParse(Environment.GetEnvironmentVariable(key), NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            ? value : -1;

    private static string[] Fields(string path)
    {
        string line = File.ReadAllText(path);
        return line[(line.LastIndexOf(')') + 2)..].Split(' ');
    }
}
