using Explore.Application.Configuration;

namespace Event.Application.UnitTests.Configuration;

public sealed class FeatureFlagPilotManifestTests
{
    private const string TenantA = "11111111-1111-1111-1111-111111111111";
    private const string TenantB = "22222222-2222-2222-2222-222222222222";

    [Test]
    public async Task DiscoveryOffersOnlyTheOrganizerOnboardingCapability()
    {
        await Assert.That(string.Join(",", FeatureFlagCatalog.PublicKeys))
            .IsEqualTo("payments-organizer-connections");
    }

    [Test]
    [Arguments(TenantA, 7341)]
    [Arguments(TenantB, 4585)]
    public async Task CanonicalBucketsDoNotDependOnRevision(string tenant, int expected)
    {
        Guid id = Guid.Parse(tenant);
        await Assert.That(FeatureFlagPilotManifest.Bucket(id)).IsEqualTo(expected);
        foreach (var revision in new[] { "one", "two" })
        {
            var manifest = Policy(revision, expected);
            await Assert.That(manifest.Includes(id)).IsFalse();
            await Assert.That(Policy(revision, expected + 1).Includes(id)).IsTrue();
        }
    }

    [Test]
    public async Task DefaultOffAndMissingIdentityCannotBecomeAnOptIn()
    {
        await Assert.That(FeatureFlagPilotManifest.Parse(null).Includes(Guid.Parse(TenantA))).IsFalse();
        await Assert.That(Policy("all", 10000).Includes(Guid.Empty)).IsFalse();
        await Assert.That(Policy("all", 10000).Includes(null)).IsFalse();
        await Assert.That(Policy("all", 10000).Includes(Guid.Parse(TenantA))).IsTrue();
        await Assert.That(Policy("none", 0).Includes(Guid.Parse(TenantB))).IsFalse();
    }

    [Test]
    public async Task DenyAndInstanceDisableWinOverExplicitAllow()
    {
        var image = FeatureFlagPilotManifest.Parse($$"""{"key":"payments-organizer-connections","revision":"one","enabled":true,"allow":["{{TenantA}}","{{TenantB}}"],"deny":["{{TenantA}}"]}""");
        await Assert.That(image.Includes(Guid.Parse(TenantA))).IsFalse();
        await Assert.That(image.Includes(Guid.Parse(TenantB))).IsTrue();
        var off = FeatureFlagPilotManifest.Parse($$"""{"key":"payments-organizer-connections","revision":"two","allow":["{{TenantB}}"],"basisPoints":10000}""");
        await Assert.That(off.Includes(Guid.Parse(TenantB))).IsFalse();
        await Assert.That(image.Includes(Guid.Parse(TenantB))).IsTrue();
    }

    [Test]
    [Arguments("""{"revision":"one"}""")]
    [Arguments("""{"key":"other","revision":"one"}""")]
    [Arguments("""{"key":"payments-organizer-connections","revision":"one","enabled":false,"enabled":true}""")]
    [Arguments("""{"key":"payments-organizer-connections","revision":"one","failureFallback":true}""")]
    [Arguments("""{"key":"payments-organizer-connections","revision":"one","basisPoints":10001}""")]
    public async Task InvalidPolicyCannotProduceAnEnabledImage(string json)
    {
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => Task.FromResult(FeatureFlagPilotManifest.Parse(json)));
    }

    private static FeatureFlagPilotManifest Policy(string revision, int basisPoints) =>
        FeatureFlagPilotManifest.Parse($$"""{"key":"payments-organizer-connections","revision":"{{revision}}","enabled":true,"basisPoints":{{basisPoints}}}""");
}
