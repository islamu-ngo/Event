using Explore.AssuranceAudit.Verification;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationDoctorTests
{
    [Test]
    [Arguments("graph", "missing", false, "native-search")]
    [Arguments("graph", "matched", true, "native-search")]
    [Arguments("graph", "missing-symbol", false, "native-search")]
    [Arguments("graph", "stale", false, "native-search")]
    [Arguments("graph", "matched", false, "available")]
    [Arguments("csharp", "internal-error", false, "targeted-compiler")]
    [Arguments("yaml", "missing", false, "owning-parser")]
    [Arguments("selector", "invalid", false, "check-filter")]
    [Arguments("graph", "private-canary", false, "native-search")]
    public async Task MissingProofNamesTheLocalFallback(string tool, string observation, bool dirty, string expected)
    {
        await Assert.That(VerificationDoctor.Route(tool, observation, dirty)).IsEqualTo(expected);
    }
}
