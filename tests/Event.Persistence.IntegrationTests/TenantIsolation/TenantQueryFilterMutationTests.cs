using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Domain;
using Explore.Persistence.QueryFilters;
using Microsoft.EntityFrameworkCore;

namespace Event.Persistence.IntegrationTests.TenantIsolation;

[NotInParallel("PersistenceSqlite")]
public sealed class TenantQueryFilterMutationTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task RemovingNamedFilterOrExactPredicateExposesCrossTenantRow()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        var tenantA = await new TenantBuilder().WithSlug("tenant-filter-a").SaveAsync(database);
        var tenantB = await new TenantBuilder().WithSlug("tenant-filter-b").SaveAsync(database);
        Guid tenantAId = tenantA.Id;
        Guid tenantBId = tenantB.Id;
        const string firstKey = "tenant.mutation.a";
        const string secondKey = "tenant.mutation.b";
        await SeedSettingAsync(tenantAId, firstKey);
        await SeedSettingAsync(tenantBId, secondKey);

        await using var tenantAContext = await database.CreateTenantContextAsync(tenantAId);
        var witnessRows = tenantAContext.TenantSettingOverrides
            .Where(setting => setting.SettingKey == firstKey || setting.SettingKey == secondKey);
        List<Guid> namedFilterResult = await witnessRows
            .Select(setting => setting.TenantId)
            .ToListAsync();
        List<Guid> exactPredicateResult = await witnessRows
            .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
            .Where(setting => setting.TenantId == tenantAId)
            .Select(setting => setting.TenantId)
            .ToListAsync();
        List<Guid> predicateRemovedMutant = await witnessRows
            .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
            .Select(setting => setting.TenantId)
            .ToListAsync();

        await Assert.That(namedFilterResult).IsEquivalentTo([tenantAId]);
        await Assert.That(exactPredicateResult).IsEquivalentTo([tenantAId]);
        await Assert.That(predicateRemovedMutant).Contains(tenantBId);
        await Assert.That(predicateRemovedMutant.All(id => id == tenantAId)).IsFalse();

        async Task SeedSettingAsync(Guid tenantId, string key)
        {
            await using var context = await database.CreateTenantContextAsync(tenantId);
            context.TenantSettingOverrides.Add(new TenantSetting
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                Tenant = null!,
                SettingKey = key,
                Value = "{}",
                CreatedAt = database.Time.GetUtcNow().UtcDateTime,
            });
            await context.SaveChangesAsync();
        }
    }
}
