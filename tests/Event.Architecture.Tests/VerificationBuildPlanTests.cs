using Explore.AssuranceAudit.Verification;
using System.Text.Json;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationBuildPlanTests
{
    [Test]
    [Arguments("Always", true)]
    [Arguments("PreserveNewest", true)]
    [Arguments("IfDifferent", true)]
    [Arguments("Never", false)]
    public async Task RuntimeFixtureCopyMetadataDeterminesMembership(string policy, bool expected)
    {
        var fixture = JsonSerializer.SerializeToElement(new { CopyToOutputDirectory = policy, FullPath = "fixture.json" });
        await Assert.That(VerificationBuildPlan.IsCopied(fixture)).IsEqualTo(expected);
    }

    [Test]
    public async Task ReplacedCacheCannotSettleAnOlderProjectReceipt()
    {
        using var project = new ProjectFixture();
        var receipt = project.Receipt("constrained");
        string original = project.Evaluation();
        await Assert.That(receipt.TryRemember(original, original)).IsTrue();
        await Assert.That(receipt.Confirms("compiled:" + original, original)).IsTrue();
        await File.WriteAllTextAsync(project.Import, "changed");
        string changed = project.Evaluation();
        await Assert.That(receipt.TryRemember(original, changed)).IsFalse();
        await Assert.That(receipt.CanReuse(changed)).IsFalse();
        await Assert.That(receipt.CanReuse(original)).IsTrue();
        await Assert.That(receipt.TryRemember(changed, changed)).IsTrue();
        await Assert.That(receipt.Confirms("reused:" + original, changed)).IsFalse();
        await Assert.That(receipt.Confirms("compiled:" + original, null)).IsFalse();
        await Assert.That(receipt.Confirms("reused:" + changed, changed)).IsTrue();
    }

    [Test]
    public async Task ReplacingALinkedInputUnderTheSameRevisionInvalidatesTheBuild()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string linked = Path.Combine(directory, "shared.cs");
            string untracked = Path.Combine(directory, "new.cs");
            await File.WriteAllTextAsync(linked, "before");
            string baseline = VerificationInputs.HashFiles([linked]);
            await File.WriteAllTextAsync(linked, "after!");
            File.SetLastWriteTimeUtc(linked, DateTime.UnixEpoch);
            await Assert.That(VerificationInputs.HashFiles([linked])).IsNotEqualTo(baseline);
            await File.WriteAllTextAsync(linked, "before");
            await File.WriteAllTextAsync(untracked, "");
            await Assert.That(VerificationInputs.HashFiles([linked, untracked])).IsNotEqualTo(baseline);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [Arguments("same", true)]
    [Arguments("older-content", false)]
    [Arguments("removed", false)]
    [Arguments("missing-output", false)]
    [Arguments("wrong-profile", false)]
    [Arguments("changed-import", false)]
    [Arguments("changed-output", false)]
    [Arguments("added", false)]
    [Arguments("missing-stamp", false)]
    [Arguments("changed-linked", false)]
    public async Task ReuseRequiresCurrentMembershipContentsProfileAndOutputs(string change, bool reusable)
    {
        using var project = new ProjectFixture();
        string before = project.Evaluation();
        await Assert.That(project.Receipt("constrained").TryRemember(before, before)).IsTrue();
        switch (change)
        {
            case "older-content":
                await File.WriteAllTextAsync(project.Source, "new");
                File.SetLastWriteTimeUtc(project.Source, DateTime.UnixEpoch);
                break;
            case "added": await File.WriteAllTextAsync(project.Source + ".cs", "added"); break;
            case "removed": File.Delete(project.Source); break;
            case "missing-output": File.Delete(project.Binary); break;
            case "missing-stamp": File.Delete(project.Cache); break;
            case "changed-output": await File.WriteAllTextAsync(project.Binary, "other"); break;
            case "changed-import": await File.WriteAllTextAsync(project.Import, "b"); break;
            case "changed-linked": await File.WriteAllTextAsync(project.Linked, "other"); break;
        }
        var current = project.Receipt(change == "wrong-profile" ? "balanced" : "constrained");
        string evaluation = project.Evaluation();
        await Assert.That(current.CanReuse(evaluation)).IsEqualTo(reusable);
        await Assert.That(current.Confirms("compiled:" + before, evaluation)).IsEqualTo(reusable);
    }

    private sealed class ProjectFixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory().FullName;
        public string Source => Path.Combine(_root, "src", "test.cs");
        public string Linked => Path.Combine(_root, "shared.cs");
        public string Import => Path.Combine(_root, "build.props");
        public string Binary => Path.Combine(_root, "bin", "test.dll");
        public string Cache => Path.Combine(_root, "receipt");
        private string Assets => Path.Combine(_root, "project.assets.json");

        public ProjectFixture()
        {
            Directory.CreateDirectory(Path.Combine(_root, "src"));
            Directory.CreateDirectory(Path.Combine(_root, "bin"));
            foreach (string path in new[] { Source, Linked, Import, Binary, Assets,
                Path.ChangeExtension(Binary, ".deps.json"), Path.ChangeExtension(Binary, ".runtimeconfig.json") })
                File.WriteAllText(path, "initial");
        }

        public BuildReceipt Receipt(string profile) => new(Binary, Assets, Cache, profile);
        public string Evaluation() => VerificationInputs.HashFiles(
            [.. Directory.GetFiles(Path.Combine(_root, "src")), Linked, Import, Assets]);
        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
