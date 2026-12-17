using Explore.AssuranceAudit.Verification;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationAdmissionTests
{
    [Test]
    public async Task OnlyThePrivateEffectiveScratchDirectoryCanAdmitWork()
    {
        var scratch = Directory.CreateTempSubdirectory();
        try
        {
            string path = scratch.FullName;
            await Assert.That(VerificationAdmission.PrivateScratch(path, path + Path.DirectorySeparatorChar))
                .IsEqualTo(OperatingSystem.IsLinux());
            await Assert.That(VerificationAdmission.PrivateScratch(path, Path.GetTempPath())).IsFalse();
            if (OperatingSystem.IsLinux())
            {
                var link = Directory.CreateSymbolicLink(Path.Combine(path, "alias"), path);
                await Assert.That(VerificationAdmission.PrivateScratch(link.FullName, link.FullName)).IsFalse();
                File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.GroupRead);
                await Assert.That(VerificationAdmission.PrivateScratch(path, path)).IsFalse();
            }
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    [Test]
    [Arguments(8192, 4096, 0, -1, "admitted")]
    [Arguments(8192, 4096, 4096, 2048, "insufficient-engine")]
    [Arguments(8192, 4096, 4096, -1, "unknown-engine")]
    [Arguments(8192, 4096, 4096, 4096, "admitted")]
    [Arguments(8192, 1, 0, -1, "insufficient-disk")]
    [Arguments(-1, 4096, 0, -1, "unknown-host")]
    [Arguments(1024, 4096, 0, -1, "insufficient-host")]
    [Arguments(8192, -1, 0, -1, "unknown-disk")]
    public async Task HostCapacityCannotStandInForDiskOrEngine(int memory, int disk, int required, int engine, string expected)
    {
        await Assert.That(VerificationAdmission.Check(memory, disk, required, engine)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("engine-a", "engine-b", false)]
    [Arguments("engine-a", "", false)]
    [Arguments("", "", false)]
    [Arguments("engine-a", "engine-a", true)]
    public async Task AReplacementEngineNeedsANewAdmission(string admitted, string observed, bool expected)
    {
        await Assert.That(VerificationAdmission.SameEngine(admitted, observed)).IsEqualTo(expected);
    }
}
