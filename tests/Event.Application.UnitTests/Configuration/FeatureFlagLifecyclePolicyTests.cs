using Explore.Application.Configuration;

namespace Event.Application.UnitTests.Configuration;

public sealed class FeatureFlagLifecyclePolicyTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);
    private static readonly FeatureFlagDefinition Pilot = FeatureFlagCatalog.All.Single();

    [Test]
    public async Task CompiledCatalogRejectsInvalidIntroductionAndKeyIdentity()
    {
        await Assert.That(FeatureFlagCatalog.Inspect(FeatureFlagCatalog.All, DateOnly.FromDateTime(DateTime.UtcNow)).ToArray()).IsEmpty();
        foreach (var invalid in new[] { Pilot with { Introduced = default }, Pilot with { Key = "  " + Pilot.Key } })
            await Assert.That(FeatureFlagCatalog.Inspect([invalid], Today).Any()).IsTrue();
    }

    [Test]
    public async Task ExpiryIsAnInventoryDefectNotARuntimeDecision()
    {
        await Assert.That(FeatureFlagCatalog.Inspect([Pilot], Today).Any()).IsFalse();
        await Assert.That(FeatureFlagCatalog.Inspect([Pilot], Pilot.RemoveBy!.Value.AddDays(1)).Single())
            .Contains(Pilot.Key);
        await Assert.That(FeatureFlagCatalog.PublicKeys.Single()).IsEqualTo(Pilot.Key);
    }

    [Test]
    public async Task IndependentDefinitionsMustHaveOwnersDatesAndSafeFallbacks()
    {
        var defects = FeatureFlagCatalog.Inspect([Pilot, Pilot with { Owner = "", RemoveBy = null, FailureFallback = true }], Today);
        await Assert.That(defects.Count()).IsEqualTo(4);
    }

    [Test]
    public async Task PermanentOperationalControlsArePrivateAndRequireAnAlertAndRunbook()
    {
        var stop = Pilot with { Permanent = true, RemoveBy = null, Public = false, Runbook = "runbook", Alert = "alert" };
        await Assert.That(FeatureFlagCatalog.Inspect([stop], Today).Any()).IsFalse();
        foreach (var invalid in new[] { stop with { Public = true }, stop with { Runbook = null }, stop with { Alert = null } })
            await Assert.That(FeatureFlagCatalog.Inspect([invalid], Today).Any()).IsTrue();
    }

    [Test]
    public async Task DomainAndPortfolioBudgetsNeedSeparateTimeBoundExceptionsForTheOldestKey()
    {
        var flags = Enumerable.Range(0, 21).Select(i => Pilot with { Key = $"flag-{i:D2}", Domain = $"d{i % 4}" }).ToArray();
        FeatureFlagBudgetException domain = new("d0", "release owner", Today.AddDays(1), "flag-00", "remove at next review");
        var portfolio = domain with { Scope = "*" };
        await Assert.That(FeatureFlagCatalog.Inspect(flags, Today).Count()).IsEqualTo(2);
        await Assert.That(FeatureFlagCatalog.Inspect(flags, Today, [domain, portfolio]).Any()).IsFalse();
        foreach (var invalid in new[] { domain with { Approver = "" }, domain with { RemovalPlan = "" },
            domain with { OldestKey = "flag-04" }, domain with { Expires = Today.AddDays(-1) } })
            await Assert.That(FeatureFlagCatalog.Inspect(flags, Today, [invalid, portfolio]).Any()).IsTrue();
    }
}
