using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Event.Persistence.IntegrationTests.Repositories;

[NotInParallel("ExternalApiKeyQuotaSqlite")]
public sealed class ExternalApiKeyQuotaRepositorySqliteTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task ConcurrentProvisionAndCreditConsumption_CreateOneQuotaAndRespectCreditLimit()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Tenant tenant = await new TenantBuilder().WithFullName("SQLite quota tenant").SaveAsync(database);
        var periodStart = new DateOnly(2026, 8, 1);
        Guid externalApiKeyId = await SeedTenantKeyAsync(database, tenant.Id);
        ExternalApiKeyQuota[] provisioned = await ProvisionConcurrentlyAsync(
            database, externalApiKeyId, tenant.Id, periodStart);
        bool[] consumption = await ConsumeConcurrentlyAsync(database, tenant.Id, provisioned[0].Id);

        await Assert.That(provisioned.Select(quota => quota.Id).Distinct()).HasSingleItem();
        await Assert.That(consumption.Count(consumed => consumed)).IsEqualTo(3);

        await using ExploreDbContext assertContext = await database.CreateTenantContextAsync(tenant.Id);
        ExternalApiKeyQuota[] quotas = await assertContext.ExternalApiKeyQuotas
            .AsNoTracking()
            .Where(quota => quota.ExternalApiKeyId == externalApiKeyId && quota.PeriodStart == periodStart)
            .ToArrayAsync();

        await Assert.That(quotas).HasSingleItem();
        await Assert.That(quotas[0].CreditsUsed).IsEqualTo(3);
        await Assert.That(quotas[0].RequestCount).IsEqualTo(3);
    }

    private static async Task<Guid> SeedTenantKeyAsync(TestDatabase database, Guid tenantId)
    {
        await using ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
        var apiKey = new ExternalApiKey
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Tenant = null!,
            Name = "SQLite quota key",
            KeyId = $"sqlite-quota-{Guid.CreateVersion7():N}",
            SecretHash = "sqlite-quota-hash",
            Scopes = "events:read",
            OwnerType = ExternalApiKeyOwnerType.Tenant,
            OwnerId = tenantId,
            ExternalApiKeyStatusId = (int)ExternalApiKeyStatusEnum.Active,
            ExternalApiKeyStatus = null!,
            ExternalApiKeyCreditPeriodId = (int)ExternalApiKeyCreditPeriodEnum.Monthly,
            ExternalApiKeyCreditPeriod = null!,
            CreditLimit = 3,
            CreatedAt = database.Time.GetUtcNow().UtcDateTime,
        };
        context.ExternalApiKeys.Add(apiKey);
        await context.SaveChangesAsync();
        return apiKey.Id;
    }

    private static async Task<ExternalApiKeyQuota[]> ProvisionConcurrentlyAsync(
        TestDatabase database,
        Guid externalApiKeyId,
        Guid tenantId,
        DateOnly periodStart)
    {
        var contexts = new List<ExploreDbContext>(4);
        try
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
                contexts.Add(context);
                await context.Database.OpenConnectionAsync();
                await Assert.That(await context.ExternalApiKeys.AnyAsync(key => key.Id == externalApiKeyId)).IsTrue();
            }

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<ExternalApiKeyQuota>[] attempts = contexts.Select(async context =>
            {
                await start.Task;
                return await new ExternalApiKeyQuotaRepository(context).LazyProvisionPeriod(
                    externalApiKeyId,
                    periodStart,
                    periodStart.AddMonths(1).AddDays(-1),
                    creditLimit: 3,
                    rolloverCredits: 0,
                    deadline.Token);
            }).ToArray();

            start.SetResult();
            return await Task.WhenAll(attempts);
        }
        finally
        {
            foreach (ExploreDbContext context in contexts)
            {
                await context.DisposeAsync();
            }
        }
    }

    private static async Task<bool[]> ConsumeConcurrentlyAsync(TestDatabase database, Guid tenantId, Guid quotaId)
    {
        var contexts = new List<ExploreDbContext>(8);
        try
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
                contexts.Add(context);
                await context.Database.OpenConnectionAsync();
                await Assert.That(await context.Set<ExternalApiKeyQuota>().AnyAsync(quota => quota.Id == quotaId)).IsTrue();
            }

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<bool>[] attempts = contexts.Select(async context =>
            {
                await start.Task;
                return await new ExternalApiKeyQuotaRepository(context).TryConsumeCredits(quotaId, 1, deadline.Token);
            }).ToArray();

            start.SetResult();
            return await Task.WhenAll(attempts);
        }
        finally
        {
            foreach (ExploreDbContext context in contexts)
            {
                await context.DisposeAsync();
            }
        }
    }
}
