using System.Security.Cryptography;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Repositories;
using Explore.Application.Contracts.Persistence;
using Explore.Persistence.Database.ProviderPrimitives;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Repositories;

[NotInParallel]
[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
public sealed class OrganizerPaymentConnectionNativeAuthorityTests(PostgreSqlContainerFixture fixture)
{
    private static readonly DateTime Now = new(2026, 10, 8, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Cutoff = Now.AddMinutes(-30);

    [Test]
    public async Task NativeRuntimeReplacementPreservesOriginalBindingAndCommitsBothLineageLinks()
    {
        await fixture.ResetAsync();
        await using var seed = fixture.CreateDbContext();
        Scope scope = await SeedScopeAsync(seed);
        OrganizerPaymentProviderConnection original = Connection(scope, "replacement-platform", Now.AddDays(-1));
        seed.Add(original);
        await seed.SaveChangesAsync();

        var tenants = new TenantExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime));
        Guid replacementId = Guid.CreateVersion7();
        string replacementAccount = $"acct_{Guid.CreateVersion7():N}";
        await using (var runtime = await tenants.CreateDbContextAsync(scope.TenantId))
        {
            var repository = new OrganizerPaymentProviderConnectionRepository(runtime);
            await new EfCoreUnitOfWork(runtime).ExecuteSerializableAsync(async token =>
            {
                var current = await repository.GetByTenantAndIdForUpdateAsync(scope.TenantId, original.Id, token);
                await Assert.That(current).IsNotNull();
                await Assert.That(await repository.HasHistoricalConflictAsync(
                    original.ProviderCode, original.ConnectPlatformId, replacementAccount, null, token)).IsFalse();

                var replacement = current!.ReplaceWith(replacementId, replacementAccount, Now);
                await repository.SaveChangesAsync(token);
                await repository.CreateAsync(replacement, token);
                await repository.SaveChangesAsync(token);
                current.MarkReplacedBy(replacement.Id);
                await repository.SaveChangesAsync(token);
                return replacement.Id;
            });
        }

        await using var verify = await tenants.CreateDbContextAsync(scope.TenantId);
        var reader = new OrganizerPaymentProviderConnectionRepository(verify);
        var history = await reader.ListByTenantAndActorAsync(scope.TenantId, scope.ActorId, CancellationToken.None);
        var retired = history.Single(connection => connection.Id == original.Id);
        var active = await reader.GetActiveByScopeAsync(
            scope.TenantId, scope.ActorId, original.ProviderCode, original.ConnectPlatformId, CancellationToken.None);
        await Assert.That(retired.ExternalAccountId).IsEqualTo(original.ExternalAccountId);
        await Assert.That(retired.StatusId).IsEqualTo((int)OrganizerPaymentProviderConnectionStatusEnum.Replaced);
        await Assert.That(retired.ReplacedAt).IsEqualTo(Now);
        await Assert.That(retired.ReplacedByConnectionId).IsEqualTo(replacementId);
        await Assert.That(retired.ConcurrencyStamp).IsNotEqualTo(original.ConcurrencyStamp);
        await Assert.That(active).IsNotNull();
        await Assert.That(active!.Id).IsEqualTo(replacementId);
        await Assert.That(active.ExternalAccountId).IsEqualTo(replacementAccount);
        await Assert.That(active.ReplacesConnectionId).IsEqualTo(original.Id);
    }

    [Test]
    [Arguments(1, 1)]
    [Arguments(2, 2)]
    [Arguments(10, 3)]
    public async Task NativeReadinessDiscoveryPreservesCrossTenantPredicatesAndBoundedOrder(int limit, int expectedCount)
    {
        await fixture.ResetAsync();
        await using var seed = fixture.CreateDbContext();
        Scope first = await SeedScopeAsync(seed);
        Scope foreign = await SeedScopeAsync(seed);
        OrganizerPaymentProviderConnection oldest = Connection(foreign, "oldest", Now.AddDays(-3));
        OrganizerPaymentProviderConnection pending = Connection(first, "pending", Now.AddDays(-2));
        OrganizerPaymentProviderConnection stale = Connection(foreign, "stale", Now.AddDays(-1));
        stale.ApplyReadiness(Observation(Cutoff.AddSeconds(-1), ready: false));
        OrganizerPaymentProviderConnection boundary = Connection(first, "boundary", Now.AddDays(-1));
        boundary.ApplyReadiness(Observation(Cutoff, ready: false));
        OrganizerPaymentProviderConnection fresh = Connection(foreign, "fresh", Now.AddDays(-1));
        fresh.ApplyReadiness(Observation(Cutoff.AddSeconds(1), ready: false));
        OrganizerPaymentProviderConnection ready = Connection(first, "ready", Now.AddDays(-1));
        ready.ApplyReadiness(Observation(Cutoff.AddSeconds(-1), ready: true));
        OrganizerPaymentProviderConnection disabled = Connection(foreign, "disabled", Now.AddDays(-1));
        disabled.Disable("operator_disabled", Now);
        OrganizerPaymentProviderConnection deleted = Connection(first, "deleted", Now.AddDays(-1));
        deleted.IsDeleted = true;
        deleted.DeletedAt = Now;
        OrganizerPaymentProviderConnection replaced = Connection(foreign, "replaced", Now.AddDays(-1));
        OrganizerPaymentProviderConnection replacement = replaced.ReplaceWith(
            Guid.CreateVersion7(), $"acct_{Guid.CreateVersion7():N}", Now.AddHours(-1));
        replacement.ApplyReadiness(Observation(Now, ready: true));
        seed.AddRange(oldest, pending, stale, boundary, fresh, ready, disabled, deleted, replaced, replacement);
        await seed.SaveChangesAsync();
        replaced.MarkReplacedBy(replacement.Id);
        await seed.SaveChangesAsync();
        var tenantFactory = new TenantExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime));
        await using var runtime = await tenantFactory.CreateDbContextAsync(first.TenantId);
        await Assert.That(await runtime.OrganizerPaymentProviderConnections.AnyAsync(row => row.Id == pending.Id)).IsTrue();
        await Assert.That(await runtime.OrganizerPaymentProviderConnections.AnyAsync(row => row.Id == oldest.Id)).IsFalse();
        var queue = new OrganizerPaymentReadAuthority(new GlobalExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global)));
        var keys = await queue.ListDueAsync(Cutoff, limit, CancellationToken.None);
        var expected = new[] { new OrganizerReadinessKey(foreign.TenantId, oldest.Id), new OrganizerReadinessKey(first.TenantId, pending.Id), new OrganizerReadinessKey(foreign.TenantId, stale.Id) };
        await Assert.That(keys.Count).IsEqualTo(expectedCount);
        await Assert.That(keys.SequenceEqual(expected.Take(expectedCount))).IsTrue();
        await Assert.That(await queue.ListDueAsync(Cutoff, 101, CancellationToken.None)).IsEmpty();
    }

    [Test]
    [Arguments("active")]
    [Arguments("disabled")]
    [Arguments("replaced")]
    [Arguments("deleted")]
    public async Task NativeHistoricalOwnershipRetainsForeignTenantAndTerminalIdentity(string state)
    {
        await fixture.ResetAsync();
        await using var seed = fixture.CreateDbContext();
        Scope first = await SeedScopeAsync(seed);
        Scope foreign = await SeedScopeAsync(seed);
        OrganizerPaymentProviderConnection local = Connection(first, "local", Now.AddDays(-2));
        OrganizerPaymentProviderConnection historical = Connection(foreign, "historical", Now.AddDays(-1));
        OrganizerPaymentProviderConnection? replacement = null;
        switch (state)
        {
            case "disabled":
                historical.Disable("operator_disabled", Now);
                break;
            case "replaced":
                replacement = historical.ReplaceWith(Guid.CreateVersion7(), $"acct_{Guid.CreateVersion7():N}", Now);
                seed.Add(replacement);
                break;
            case "deleted":
                historical.IsDeleted = true;
                historical.DeletedAt = Now;
                break;
        }
        seed.AddRange(local, historical);
        await seed.SaveChangesAsync();
        if (replacement is not null)
        {
            historical.MarkReplacedBy(replacement.Id);
            await seed.SaveChangesAsync();
        }
        var tenants = new TenantExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime));
        await using var runtime = await tenants.CreateDbContextAsync(first.TenantId);
        var uncommitted = Connection(first, "inside-binding-transaction", Now);
        await runtime.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await runtime.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var repository = new OrganizerPaymentProviderConnectionRepository(runtime);
            await Assert.That(await runtime.OrganizerPaymentProviderConnections.AnyAsync(c => c.Id == historical.Id)).IsFalse();
            await Assert.That(await repository.HasHistoricalConflictAsync("stripe", historical.ConnectPlatformId, historical.ExternalAccountId, null, CancellationToken.None)).IsTrue();
            await Assert.That(await repository.HasHistoricalConflictAsync("stripe", historical.ConnectPlatformId, historical.ExternalAccountId, historical.Id, CancellationToken.None)).IsTrue();
            await Assert.That(await repository.HasHistoricalConflictAsync("stripe", "other", historical.ExternalAccountId, null, CancellationToken.None)).IsFalse();
            await Assert.That(await repository.HasHistoricalConflictAsync("stripe", local.ConnectPlatformId, local.ExternalAccountId, local.Id, CancellationToken.None)).IsFalse();
            await Assert.That(runtime.ChangeTracker.Entries()).IsEmpty();
            await repository.CreateAsync(uncommitted, CancellationToken.None);
            await repository.SaveChangesAsync(CancellationToken.None);
            await Assert.That(await repository.HasHistoricalConflictAsync("stripe", uncommitted.ConnectPlatformId, uncommitted.ExternalAccountId, null, CancellationToken.None)).IsTrue();
            await tx.RollbackAsync();
        });
        await using var verify = await tenants.CreateDbContextAsync(first.TenantId);
        await Assert.That(await verify.OrganizerPaymentProviderConnections.AnyAsync(c => c.Id == uncommitted.Id)).IsFalse();
    }

    [Test]
    public async Task NativeHistoricalWebhookOwnershipReturnsTwoMatchesInsteadOfFalseUniqueTenant()
    {
        await fixture.ResetAsync();
        await using var seed = fixture.CreateDbContext();
        Scope first = await SeedScopeAsync(seed);
        Scope foreign = await SeedScopeAsync(seed);
        string account = $"acct_{Guid.CreateVersion7():N}";
        OrganizerPaymentProviderConnection older = Connection(first, "platform-one", Now.AddDays(-2), account);
        older.Disable("operator_disabled", Now);
        OrganizerPaymentProviderConnection newer = Connection(foreign, "platform-two", Now.AddDays(-1), account);
        newer.IsDeleted = true;
        newer.DeletedAt = Now;
        seed.AddRange(older, newer);
        await seed.SaveChangesAsync();
        var router = new OrganizerPaymentReadAuthority(new GlobalExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global)));
        var result = await router.RouteAsync("stripe", account, CancellationToken.None);
        await Assert.That(result.Kind).IsEqualTo(OrganizerRouteKind.Ambiguous);
        await Assert.That(result.TenantId).IsNull();
        await Assert.That(await router.RouteAsync("other", account, CancellationToken.None)).IsEqualTo(OrganizerWebhookRoute.Absent);
    }

    [Test]
    public async Task NativeReadinessApplicationUsesExactTenantAndPreservesForeignState()
    {
        await fixture.ResetAsync();
        await using var seed = fixture.CreateDbContext();
        Scope first = await SeedScopeAsync(seed);
        Scope foreign = await SeedScopeAsync(seed);
        OrganizerPaymentProviderConnection local = Connection(first, "platform-one", Now.AddDays(-1));
        OrganizerPaymentProviderConnection other = Connection(foreign, "platform-two", Now.AddDays(-1));
        seed.AddRange(local, other);
        await seed.SaveChangesAsync();
        Guid foreignStamp = other.ConcurrencyStamp;
        var tenants = new TenantExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime));
        var scopes = new OrganizerReadinessScopes(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global), tenants);
        await using (var write = await scopes.OpenAsync(first.TenantId, CancellationToken.None))
        {
            var repository = write.Connections;
            await Assert.That(await repository.GetByTenantAndIdForUpdateAsync(foreign.TenantId, other.Id, CancellationToken.None)).IsNull();
            await Assert.That(await repository.GetByTenantAndIdForUpdateAsync(first.TenantId, other.Id, CancellationToken.None)).IsNull();
            await Assert.That(await repository.GetByTenantProviderAndExternalAccountForUpdateAsync(
                foreign.TenantId, "stripe", other.ExternalAccountId, CancellationToken.None)).IsNull();
            OrganizerPaymentProviderConnection? connection =
                await repository.GetByTenantAndIdForUpdateAsync(first.TenantId, local.Id, CancellationToken.None);
            await Assert.That(connection).IsNotNull();
            connection!.ApplyReadiness(Observation(Now, ready: true));
            await repository.SaveChangesAsync(CancellationToken.None);
        }
        await using (var runtime = await tenants.CreateDbContextAsync(first.TenantId))
        {
            var repository = new OrganizerPaymentProviderConnectionRepository(runtime);
            OrganizerPaymentProviderConnection? ready = await repository.GetActiveByScopeAsync(
                first.TenantId, first.ActorId, "stripe", "platform-one", CancellationToken.None);
            await Assert.That(ready!.Id).IsEqualTo(local.Id);
            await Assert.That(ready.StatusId).IsEqualTo((int)OrganizerPaymentProviderConnectionStatusEnum.Ready);
            await Assert.That(ready.LastReadinessObservedAt).IsEqualTo(Now);
            await Assert.That(ready.LastReadinessEvidenceRevision).IsEqualTo("native-readiness");
            await Assert.That(ready.MerchantCountryCode).IsEqualTo("BE");
            await Assert.That(ready.SupportedCurrencyCodes.SequenceEqual(["EUR", "USD"])).IsTrue();
            var recipient = ready.CreateRecipientSnapshot("EUR", Guid.CreateVersion7(), null, Now);
            await Assert.That(recipient.TenantId).IsEqualTo(first.TenantId);
            await Assert.That(recipient.OrganizerActorId).IsEqualTo(first.ActorId);
            await Assert.That(recipient.ExternalAccountId).IsEqualTo(local.ExternalAccountId);
            await Assert.That(recipient.ConnectPlatformId).IsEqualTo("platform-one");
        }
        await using (var runtime = await tenants.CreateDbContextAsync(foreign.TenantId))
        {
            OrganizerPaymentProviderConnection unchanged = await runtime.OrganizerPaymentProviderConnections.SingleAsync();
            await Assert.That(unchanged.Id).IsEqualTo(other.Id);
            await Assert.That(unchanged.StatusId).IsEqualTo((int)OrganizerPaymentProviderConnectionStatusEnum.PendingOnboarding);
            await Assert.That(unchanged.LastReadinessObservedAt).IsNull();
            await Assert.That(unchanged.ConcurrencyStamp).IsEqualTo(foreignStamp);
        }
    }

    [Test]
    public async Task NativeActiveScopeExcludesHistoricalDeletedAndForeignOwners()
    {
        await fixture.ResetAsync();
        await using var seed = fixture.CreateDbContext();
        Scope first = await SeedScopeAsync(seed);
        Scope foreign = await SeedScopeAsync(seed);
        OrganizerPaymentProviderConnection disabled = Connection(first, "disabled", Now.AddDays(-1));
        disabled.Disable("operator_disabled", Now);
        OrganizerPaymentProviderConnection deleted = Connection(first, "deleted", Now.AddDays(-1));
        deleted.IsDeleted = true;
        deleted.DeletedAt = Now;
        OrganizerPaymentProviderConnection other = Connection(foreign, "foreign", Now.AddDays(-1));
        seed.AddRange(disabled, deleted, other);
        await seed.SaveChangesAsync();
        var tenants = new TenantExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime));
        await using var runtime = await tenants.CreateDbContextAsync(first.TenantId);
        var repository = new OrganizerPaymentProviderConnectionRepository(runtime);

        await Assert.That(await repository.GetActiveByScopeAsync(
            first.TenantId, first.ActorId, "stripe", "disabled", CancellationToken.None)).IsNull();
        await Assert.That(await repository.GetActiveByScopeAsync(
            first.TenantId, first.ActorId, "stripe", "deleted", CancellationToken.None)).IsNull();
        await Assert.That(await repository.GetActiveByScopeAsync(
            foreign.TenantId, foreign.ActorId, "stripe", "foreign", CancellationToken.None)).IsNull();
        await Assert.That((await repository.ListByTenantAndActorAsync(
            foreign.TenantId, foreign.ActorId, CancellationToken.None)).Count).IsEqualTo(0);
        await Assert.That((await repository.ListByTenantAndActorAsync(
            first.TenantId, first.ActorId, CancellationToken.None)).Single().Id).IsEqualTo(disabled.Id);
    }

    private static OrganizerPaymentProviderReadinessObservation Observation(DateTime observedAt, bool ready) =>
        OrganizerPaymentProviderReadinessObservation.Create(
            "BE", ready ? ChargeCapabilityState.Active : ChargeCapabilityState.Pending,
            ready ? ProviderRequirementsState.Satisfied : ProviderRequirementsState.CurrentlyDue,
            ["EUR", "USD"], observedAt, "native-readiness");

    private static OrganizerPaymentProviderConnection Connection(
        Scope scope, string platform, DateTime createdAt, string? account = null) =>
        OrganizerPaymentProviderConnection.Create(Guid.CreateVersion7(), scope.TenantId, scope.ActorId,
            "stripe", platform, account ?? $"acct_{Guid.CreateVersion7():N}", createdAt);

    private static async Task<Scope> SeedScopeAsync(ExploreDbContext context)
    {
        context.BindTenantLease();
        var tenant = new Tenant
        {
            FullName = "Organizer payment authority",
            Slug = $"payment-{Guid.CreateVersion7():N}",
            TenantStatusId = 2,
            TenantStatus = null!
        };
        var user = new User
        {
            Pii = new UserPii
            {
                Email = $"payment-{Guid.CreateVersion7():N}@example.test",
                FirstName = "Payment",
                LastName = "Organizer"
            }
        };
        context.AddRange(tenant, user);
        await context.SaveChangesAsync();
        var actor = new Actor
        {
            Pii = new ActorPii { DisplayName = "Payment organizer" },
            ActorTypeId = (int)ActorTypeEnum.User,
            ActorType = null!,
            UserId = user.Id
        };
        context.Add(actor);
        await context.SaveChangesAsync();
        return new(tenant.Id, actor.Id);
    }

    private sealed record Scope(Guid TenantId, Guid ActorId);
}
