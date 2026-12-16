using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Persistence.QueryFilters;
using Explore.Persistence.Seed;
using Microsoft.EntityFrameworkCore;

namespace Event.Persistence.IntegrationTests.Fixtures;

[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
[NotInParallel]
public sealed class PostgreSqlSettingSeedTests(PostgreSqlContainerFixture database)
{
    [Test]
    public async Task ReconcileOnlyMissingDefaultsAndAdvanceTheirOriginalPolicyOnce()
    {
        await database.ResetAsync();
        await using var context = database.CreateMigratorContext();
        context.EnableTenantFilterBypass(TenantFilterBypassReasons.DatabaseSeeding);
        var token = TestContext.Current!.Execution.CancellationToken;
        const string edited = GovernanceSettingKeys.Modules.TechEnabled;
        string[] missing = [GovernanceSettingKeys.Deployment.Mode, GovernanceSettingKeys.Tenants.WhiteLabelingEnabled];
        int count = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => context.ExecuteWithDisclosureGatesAsync(async ct =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var original = await context.SystemSettings.Where(row => missing.Contains(row.SettingKey))
                .OrderBy(row => row.SettingKey).ToArrayAsync(ct);
            await Assert.That(original.Length).IsEqualTo(missing.Length);
            var modified = await context.SystemSettings.SingleAsync(row => row.SettingKey == edited, ct);
            modified.Value = "false";
            context.SystemSettings.RemoveRange(original);
            await context.SaveChangesAsync(ct);
            var policies = context.Set<ManagedTenantProvisioningPolicySetting>().AsNoTracking()
                .Where(row => missing.Contains(row.SettingKey)).OrderBy(row => row.SettingKey);
            var absent = await policies.ToArrayAsync(ct);
            await Assert.That(absent.Length).IsEqualTo(missing.Length);
            await Assert.That(absent.All(row => !row.IsPresent)).IsTrue();

            await LookupTableSeeder.SeedSystemSettingsAsync(context, ct);
            await LookupTableSeeder.SeedSystemSettingsAsync(context, ct);
            var restored = await context.SystemSettings.AsNoTracking().Where(row => missing.Contains(row.SettingKey))
                .OrderBy(row => row.SettingKey).ToArrayAsync(ct);
            await Assert.That(restored.Length).IsEqualTo(missing.Length);
            var current = await policies.ToArrayAsync(ct);
            await Assert.That(current.Length).IsEqualTo(missing.Length);
            for (int index = 0; index < missing.Length; index++)
            {
                var row = restored[index];
                await Assert.That(row.Id).IsEqualTo(original[index].Id);
                await Assert.That(row.Value).IsEqualTo(original[index].Value);
                await Assert.That(current[index].Id).IsEqualTo(absent[index].Id);
                await Assert.That(current[index].IsPresent).IsTrue();
                await Assert.That(current[index].Revision).IsEqualTo(absent[index].Revision + 1);
                await Assert.That(current[index].Value).IsEqualTo(row.Value);
                await Assert.That(current[index].IsLocked).IsEqualTo(row.IsLocked);
            }
            await Assert.That(await context.SystemSettings.AsNoTracking().Where(row => row.SettingKey == edited)
                .Select(row => row.Value).SingleAsync(ct)).IsEqualTo("false");
            await transaction.RollbackAsync(ct);
            return restored.Length;
        }, token));
        await Assert.That(count).IsEqualTo(missing.Length);
        await Assert.That(await context.SystemSettings.AsNoTracking().Where(row => row.SettingKey == edited)
            .Select(row => row.Value).SingleAsync(token)).IsEqualTo("true");
    }
}
