using Explore.AssuranceAudit.Verification;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationBuildPlanTests
{
    [Test]
    public async Task ReplacingALinkedInputUnderTheSameRevisionInvalidatesTheBuild()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string linked = Path.Combine(directory, "shared.cs");
            string untracked = Path.Combine(directory, "new.cs");
            File.WriteAllText(linked, "before");
            string baseline = VerificationInputs.HashFiles([linked]);
            File.WriteAllText(linked, "after!");
            File.SetLastWriteTimeUtc(linked, DateTime.UnixEpoch);
            await Assert.That(VerificationInputs.HashFiles([linked])).IsNotEqualTo(baseline);
            File.WriteAllText(linked, "before");
            File.WriteAllText(untracked, "");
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
    public async Task ReuseRequiresCurrentMembershipContentsProfileAndOutputs(string change, bool reusable)
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string source = Path.Combine(directory, "linked.cs");
            string import = Path.Combine(directory, "build.props");
            string binary = Path.Combine(directory, "generated.dll");
            File.WriteAllText(source, "old");
            File.WriteAllText(import, "a");
            File.WriteAllText(binary, "image");
            var baseline = VerificationBuildPlan.Key(directory, "constrained");
            switch (change)
            {
                case "older-content":
                    File.WriteAllText(source, "new");
                    File.SetLastWriteTimeUtc(source, DateTime.UnixEpoch);
                    break;
                case "removed": File.Delete(source); break;
                case "missing-output": File.Delete(binary); break;
                case "changed-output": File.WriteAllText(binary, "other"); break;
                case "changed-import": File.WriteAllText(import, "b"); break;
            }
            string profile = change == "wrong-profile" ? "balanced" : "constrained";
            await Assert.That(VerificationBuildPlan.Key(directory, profile) == baseline).IsEqualTo(reusable);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
