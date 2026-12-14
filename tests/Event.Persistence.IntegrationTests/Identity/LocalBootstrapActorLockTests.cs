using System.Data;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Contracts.Identity;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Identity;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Identity;

[NotInParallel]
[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
public sealed class LocalBootstrapActorLockTests(PostgreSqlContainerFixture fixture)
{
    [Test]
    [Arguments(InstanceBootstrapMode.ConfiguredAdministrator)]
    [Arguments(InstanceBootstrapMode.Interactive)]
    public Task GlobalLocksOnlyThePendingPersonalActorUntilRollback(InstanceBootstrapMode mode) =>
        AssertLockAndRollbackAsync(fixture, mode);

    internal static async Task AssertLockAndRollbackAsync(PostgreSqlContainerFixture fixture, InstanceBootstrapMode mode)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await fixture.ResetAsync();
        var receipt = await SeedAsync(fixture, token, mode);
        var factory = new GlobalExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global));
        await using var global = await factory.CreateDbContextAsync(token);
        await using var contender = fixture.CreateMigratorContext();
        string table = new HumanPrincipalSourceSql(contender).Table(typeof(Actor));
        string probe = $"SELECT id FROM {table} WHERE id = {{0}} FOR UPDATE NOWAIT";

        await global.ExecuteWithDisclosureGatesAsync(async cancellationToken =>
        {
            await global.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await global.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var member = new TenantUser
                {
                    TenantId = PlatformDefaults.DefaultTenantId,
                    Tenant = null!,
                    UserId = receipt.LocalSubjectId,
                    User = null!,
                    ActorId = receipt.PersonalActorId,
                    StatusId = (int)TenantUserStatusEnum.Active,
                    JoinedAt = receipt.CreatedAt
                };
                global.TenantUsers.Add(member);
                await global.DisclosureMutations.SaveLocalBootstrapMembershipAsync(member, receipt, fixture.NativeQueueEnrollment, cancellationToken);
                var conflict = await Assert.ThrowsAsync<PostgresException>(() =>
                    contender.Database.ExecuteSqlRawAsync(probe, [receipt.PersonalActorId], cancellationToken));
                await Assert.That(conflict!.SqlState).IsEqualTo(PostgresErrorCodes.LockNotAvailable);
                await transaction.RollbackAsync(cancellationToken);
            });
            return true;
        }, token);
        await contender.Database.ExecuteSqlRawAsync(probe, [receipt.PersonalActorId], token);
        await using var tenant = await fixture.TenantFactory.CreateDbContextAsync(PlatformDefaults.DefaultTenantId, token);
        await Assert.That(await tenant.TenantUsers.AnyAsync(row => row.UserId == receipt.LocalSubjectId, token)).IsFalse();
        var denied = await Assert.ThrowsAsync<PostgresException>(() => global.Actors
            .Where(actor => actor.Id == receipt.PersonalActorId)
            .ExecuteUpdateAsync(update => update.SetProperty(actor => actor.Id, actor => actor.Id), token));
        await Assert.That(denied!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Test]
    public Task ForgedReceiptFieldsRuntimeAndCompletedOperationsCannotAcquireTheLock() =>
        AssertDenialsAsync(fixture);

    internal static async Task AssertDenialsAsync(PostgreSqlContainerFixture fixture)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await fixture.ResetAsync();
        var receipt = await SeedAsync(fixture, token);
        var factory = new GlobalExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global));
        await using var global = await factory.CreateDbContextAsync(token);
        await using var runtime = await fixture.TenantFactory.CreateDbContextAsync(Guid.CreateVersion7(), token);
        string routine = new HumanPrincipalSourceSql(global).Name("human_principal_source_lock_bootstrap_actor");
        string call = $"SELECT {routine}({{0}},{{1}},{{2}},{{3}})";
        Guid[] original = [receipt.OperationId, receipt.LocalSubjectId, receipt.PersonalActorId, receipt.ExternalLoginId];

        async Task RequireDenialAsync(ExploreDbContext context, Guid[] values)
        {
            await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
                var denied = await Assert.ThrowsAsync<PostgresException>(() =>
                    context.Database.ExecuteSqlRawAsync(call, values.Cast<object>(), token));
                await Assert.That(denied!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
                await transaction.RollbackAsync(token);
            });
        }

        await RequireDenialAsync(runtime, original);
        for (int index = 0; index < original.Length; index++)
        {
            var forged = original.ToArray();
            forged[index] = Guid.CreateVersion7();
            await RequireDenialAsync(global, forged);
        }
        await using var migration = fixture.CreateMigratorContext();
        if (fixture.NativeQueueEnrollment.IdentityTopology == IdentityDatabaseTopology.External)
        {
            await Assert.That(await migration.Set<LocalIdentityCredentialOperation>().AnyAsync(token)).IsFalse();
            var setup = await migration.InstanceBootstrapStates.SingleAsync(row => row.Id == receipt.OperationId, token);
            setup.CompleteConfiguredAdministrator(AuthenticationProviderKind.Local, setup.Generation, setup.SelectorFingerprint!,
                receipt.LocalSubjectId, receipt.CreatedAt.AddSeconds(1));
            await migration.SaveChangesAsync(token);
        }
        else
            await migration.Set<LocalIdentityCredentialOperation>().Where(row => row.Id == receipt.OperationId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.Stage, LocalCredentialOperationStage.Replaced), token);
        await RequireDenialAsync(global, original);
    }

    [Test]
    [Arguments(AuthenticationProviderKind.Atproto)]
    [Arguments(AuthenticationProviderKind.Keycloak)]
    public async Task ConfiguredExternalProviderCannotAuthorizeALocalLock(AuthenticationProviderKind provider)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await fixture.ResetAsync();
        var receipt = await SeedAsync(fixture, token, provider: provider);
        await AssertLockDeniedAsync(fixture, receipt, token);
    }

    internal static async Task AssertLockDeniedAsync(PostgreSqlContainerFixture fixture,
        LocalCredentialOperationReceipt receipt, CancellationToken token)
    {
        var factory = new GlobalExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global));
        await using var global = await factory.CreateDbContextAsync(token);
        await global.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await global.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var rejected = await Assert.ThrowsAsync<PostgresException>(() =>
                PostgresHumanPrincipalSourceContract.LockBootstrapActorAsync(global, fixture.NativeQueueEnrollment, receipt, token));
            await Assert.That(rejected!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
            await transaction.RollbackAsync(token);
        });
    }

    [Test]
    public async Task AReplacedCredentialCannotBeLockedThroughAnOlderSerializableSnapshot()
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await fixture.ResetAsync();
        var receipt = await SeedAsync(fixture, token);
        var factory = new GlobalExploreDbContextFactory(fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global));
        await using var global = await factory.CreateDbContextAsync(token);
        await using var migration = fixture.CreateMigratorContext();
        await global.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await global.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            await Assert.That(await global.InstanceBootstrapStates.AnyAsync(row => row.Id == receipt.OperationId, token)).IsTrue();
            await migration.Set<LocalIdentityCredentialOperation>().Where(row => row.Id == receipt.OperationId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.Stage, LocalCredentialOperationStage.Replaced), token);
            var rejected = await Assert.ThrowsAsync<PostgresException>(() =>
                PostgresHumanPrincipalSourceContract.LockBootstrapActorAsync(global, fixture.NativeQueueEnrollment, receipt, token));
            await Assert.That(rejected!.SqlState).IsEqualTo(PostgresErrorCodes.SerializationFailure);
            await transaction.RollbackAsync(token);
        });
    }

    internal static async Task<LocalCredentialOperationReceipt> SeedAsync(PostgreSqlContainerFixture fixture, CancellationToken token,
        InstanceBootstrapMode mode = InstanceBootstrapMode.ConfiguredAdministrator,
        AuthenticationProviderKind provider = AuthenticationProviderKind.Local, Guid? externalLoginId = null)
    {
        await using var context = fixture.CreateMigratorContext();
        var subject = Guid.CreateVersion7();
        var now = new DateTime(2028, 4, 5, 12, 0, 0, DateTimeKind.Utc);
        var operation = Guid.CreateVersion7();
        bool external = fixture.NativeQueueEnrollment.IdentityTopology == IdentityDatabaseTopology.External;
        var receipt = new LocalCredentialOperationReceipt(operation, LocalCredentialOperationKind.Create,
            LocalCredentialOperationStage.ProvisioningPending, mode == InstanceBootstrapMode.Interactive ? operation : subject,
            subject, Guid.CreateVersion7(), externalLoginId ?? (external ? operation : Guid.CreateVersion7()), now, null);
        await context.ExecuteWithDisclosureGatesAsync(async cancellationToken =>
        {
            context.AddRange(
                new Tenant
                {
                    Id = PlatformDefaults.DefaultTenantId,
                    TenantStatusId = (int)TenantStatusEnum.Provisioning,
                    TenantStatus = null!,
                    FullName = "Local bootstrap",
                    Slug = "local-bootstrap"
                },
                mode == InstanceBootstrapMode.Interactive
                    ? InstanceBootstrapState.CreateInteractivePending(operation, DeploymentMode.SingleTenant, now)
                    : InstanceBootstrapState.CreateConfiguredAdministratorPending(operation,
                        provider, DeploymentMode.SingleTenant, 1, new string('a', 64), new string('b', 64), now),
                new User { Id = subject, Pii = null!, ConcurrencyStamp = Guid.CreateVersion7() },
                new Actor
                {
                    Id = receipt.PersonalActorId,
                    UserId = subject,
                    ActorTypeId = (int)ActorTypeEnum.User,
                    ActorType = null!,
                    Pii = null!,
                    ConcurrencyStamp = Guid.CreateVersion7()
                },
                new UserExternalLogin
                {
                    Id = receipt.ExternalLoginId,
                    UserId = subject,
                    User = null!,
                    AuthenticationProvider = null!,
                    AuthenticationProviderId = (int)AuthenticationProviderKind.Local,
                    ProviderKey = subject.ToString("D"),
                    CreatedAt = now
                });
            if (!external)
                context.AddRange(
                    new LocalIdentityUser { Id = subject, FirstName = "Local", LastName = "Administrator", EmailConfirmed = true },
                    new LocalIdentityCredentialOperation(receipt, Guid.CreateVersion7()));
            return await context.SaveChangesAsync(cancellationToken);
        }, token);
        return receipt;
    }
}

[NotInParallel]
[ClassDataSource<ExternalBootstrapActorLockTests.ExternalFixture>(Shared = SharedType.PerClass)]
public sealed class ExternalBootstrapActorLockTests(ExternalBootstrapActorLockTests.ExternalFixture fixture)
{
    public sealed class ExternalFixture() : PostgreSqlContainerFixture(IdentityDatabaseTopology.External);

    [Test]
    [Arguments(InstanceBootstrapMode.ConfiguredAdministrator)]
    [Arguments(InstanceBootstrapMode.Interactive)]
    public Task PrimaryLoginBindsTheExactExternalSetupThroughRollback(InstanceBootstrapMode mode) =>
        LocalBootstrapActorLockTests.AssertLockAndRollbackAsync(fixture, mode);

    [Test]
    public Task ForgedLoginAndCompletedExternalSetupAreDenied() =>
        LocalBootstrapActorLockTests.AssertDenialsAsync(fixture);

    [Test]
    [Arguments(InstanceBootstrapMode.ConfiguredAdministrator)]
    [Arguments(InstanceBootstrapMode.Interactive)]
    public async Task ExistingLoginForTheSameSubjectMustBelongToThisSetup(InstanceBootstrapMode mode)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await fixture.ResetAsync();
        var receipt = await LocalBootstrapActorLockTests.SeedAsync(fixture, token, mode, externalLoginId: Guid.CreateVersion7());
        await LocalBootstrapActorLockTests.AssertLockDeniedAsync(fixture, receipt, token);
    }
}
