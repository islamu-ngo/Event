using Explore.AssuranceAudit.Verification;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationSelectionTests
{
    [Test]
    [Arguments("event-creation", "EventLifecycleTests", 3, "EventLifecycleReadinessEvaluatorTests", 14)]
    [Arguments("api-key-issuance", "ExternalApiKeyIssuanceReceiptTests", 42, "ExternalApiKeyIssuanceAuthorityTests", 10)]
    public async Task PreviewSelectsOnlyTheTwoOwningProjects(string scope, string domain, int first, string application, int second)
    {
        var plan = CapabilitySelection.Parse(["scope", scope, "--plan"]) ?? throw new InvalidOperationException();
        await Assert.That(plan.Preview).IsTrue();
        await Assert.That(plan.Projects.Select(x => (x.Assembly, x.Class, x.Minimum))
            .SequenceEqual([("Event.Domain.UnitTests", domain, first), ("Event.Application.UnitTests", application, second)]))
            .IsTrue();
    }

    [Test]
    [Arguments("20261217-4236b768-de38-4d6b-83eb-0aa84a9b7856", true)]
    [Arguments("20261217-------------------------------------", false)]
    [Arguments("20261217-4236B768-de38-4d6b-83eb-0aa84a9b7856", false)]
    [Arguments("20261217-4236b768-de38-4d6b-83eb-0aa84a9b7856/..", false)]
    public async Task RecoveryAcceptsOnlyLauncherShapedRunIds(string id, bool valid)
    {
        await Assert.That(VerificationCommand.ValidId(id)).IsEqualTo(valid);
    }

    /// <summary>EVENT-6909: a malformed verification request must not run a file audit instead.</summary>
    [Test]
    [Arguments("")]
    [Arguments("unknown")]
    [Arguments("event-creation;echo")]
    [Arguments("event-creation --lane postgres")]
    [Arguments("api-key-issuance api-key-issuance")]
    [Arguments("event-creation --lane sqlite --lane http")]
    [Arguments("api-key-issuance --treenode-filter /*/*/None/*")]
    public async Task InvalidSelectionNeverFallsThroughToFileAnalysis(string request)
    {
        int exit = Explore.AssuranceAudit.Program.Main(
            [AppContext.BaseDirectory, "--verify", "scope", .. request.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);

        await Assert.That(exit).IsEqualTo(2);
    }

    [Test]
    public async Task ExistingExplicitFileAuditStillAcceptsAnEmptyFileSet()
    {
        await Assert.That(Explore.AssuranceAudit.Program.Main([AppContext.BaseDirectory, "absent.cs"])).IsEqualTo(0);
    }
}
