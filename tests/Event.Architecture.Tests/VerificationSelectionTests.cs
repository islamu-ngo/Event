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
        var plan = CapabilitySelection.Parse(["scope", scope, "--plan"])!;
        await Assert.That(plan.Preview).IsTrue();
        await Assert.That(plan.Projects.Select(x => (x.Assembly, x.Class, x.Minimum))
            .SequenceEqual([("Event.Domain.UnitTests", domain, first), ("Event.Application.UnitTests", application, second)]))
            .IsTrue();
    }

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
