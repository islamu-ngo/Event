using System.Data.Common;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Repositories;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Event.Persistence.IntegrationTests.TenantIsolation;

[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
[NotInParallel("PersistenceDb")]
public sealed class ActorOwnershipReaderTests(PostgreSqlContainerFixture fixture)
{
    [Test]
    public async Task PublishingLookupReadsOwnershipAndSuspensionWithoutProfileAccess()
    {
        var rows = await SeedAsync(async (context, tenant) =>
            (Tenant: tenant, Person: await AddPersonAsync(context, tenant, suspendedActor: true)));
        await using var context = await fixture.TenantFactory.CreateDbContextAsync(rows.Tenant);
        var actors = new ActorRepository(context);

        var actor = await actors.GetActorByUserId(rows.Person.User);
        await Assert.That(actor).IsNotNull();
        await Assert.That(actor!.Id).IsEqualTo(rows.Person.Actor);
        await Assert.That(actor.UserId).IsEqualTo(rows.Person.User);
        await Assert.That(actor.ActorTypeId).IsEqualTo((int)ActorTypeEnum.User);
        await Assert.That(actor.IsSuspended).IsTrue();
        await Assert.That(actor.Description).IsNull();
        await Assert.That(context.ChangeTracker.Entries().Any()).IsFalse();
        await Assert.That(await actors.GetActorByOrganizationId(rows.Person.User)).IsNull();
        await Assert.That(await actors.GetActorByGroupId(rows.Person.User)).IsNull();
        var denied = await Assert.ThrowsAsync<PostgresException>(() => actors.GetActorWithDetails(rows.Person.Actor));
        await Assert.That(denied?.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Test]
    public async Task ProjectedRuntimeReadPreservesUserMembershipAndSoftDeletionBoundaries()
    {
        var rows = await SeedAsync(async (context, tenant) =>
        {
            var active = await AddPersonAsync(context, tenant);
            var suspended = await AddPersonAsync(context, tenant, TenantUserStatusEnum.Suspended);
            var deletedMember = await AddPersonAsync(context, tenant, deletedMember: true);
            var deletedActor = await AddPersonAsync(context, tenant, deletedActor: true);
            var foreignTenant = Guid.CreateVersion7();
            context.Tenants.Add(Tenant(foreignTenant));
            var foreign = await AddPersonAsync(context, foreignTenant);
            return new Rows(tenant, active, suspended, deletedMember, deletedActor, foreign);
        });
        await using var context = await fixture.TenantFactory.CreateDbContextAsync(rows.Tenant);
        var reader = new ActorOwnershipReader(context, fixture.NativeQueueEnrollment);

        var active = await reader.ReadForUserAsync(rows.Active.User, rows.Tenant);
        await Assert.That(active).IsEqualTo(new ActorOwnershipFacts(rows.Active.Actor, rows.Active.User, null, null));
        var suspended = await reader.ReadForUserAsync(rows.Suspended.User, rows.Tenant);
        await Assert.That(suspended).IsEqualTo(new ActorOwnershipFacts(rows.Suspended.Actor, rows.Suspended.User, null, null));
        await Assert.That(await reader.ReadForUserAsync(rows.DeletedMember.User, rows.Tenant)).IsNull();
        await Assert.That(await reader.ReadForUserAsync(rows.DeletedActor.User, rows.Tenant)).IsNull();
        await Assert.That(await reader.ReadForUserAsync(rows.Foreign.User, rows.Tenant)).IsNull();
        await Assert.That(await reader.ReadForUserAsync(Guid.CreateVersion7(), rows.Tenant)).IsNull();
        await Assert.That(context.ChangeTracker.Entries().Any()).IsFalse();
        await Assert.That(context.TenantFilterTenantId).IsEqualTo(rows.Tenant);
        await Assert.That(context.CurrentUserService).IsNull();
    }

    [Test]
    public async Task FailedInitialReadinessReleasesOwnedConnectionAndRetainsRecoveryOnOriginalContext()
    {
        var rows = await SeedAsync();
        await using var context = await fixture.TenantFactory.CreateDbContextAsync(rows.Tenant);
        var reader = new ActorOwnershipReader(context, fixture.NativeQueueEnrollment);
        var connection = context.Database.GetDbConnection();
        var contextId = context.ContextId;
        var expected = new ActorOwnershipFacts(rows.Active.Actor, rows.Active.User, null, null);
        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Closed);
        await Assert.That(await reader.ReadForUserAsync(rows.Active.User, rows.Tenant)).IsEqualTo(expected);
        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Closed);

        await using var migration = fixture.CreateMigratorContext();
        await migration.Database.OpenConnectionAsync();
        string table = new HumanPrincipalSourceSql(migration).Table(typeof(TenantUser));
        try
        {
            await using (var change = new NpgsqlCommand($"ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY",
                (NpgsqlConnection)migration.Database.GetDbConnection()))
                await change.ExecuteNonQueryAsync();
            var denied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                reader.ReadForUserAsync(rows.Active.User, rows.Tenant));
            await Assert.That(denied?.Message).IsEqualTo("postgres_tenant_runtime_authority_not_ready");
            await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Closed);
            await Assert.That(context.Database.CurrentTransaction).IsNull();
            await Assert.That(context.ContextId).IsEqualTo(contextId);
            await Assert.That(context.Database.GetDbConnection()).IsSameReferenceAs(connection);
            await Assert.That(await migration.Database.SqlQuery<bool>($"""
                SELECT relforcerowsecurity AS "Value" FROM pg_catalog.pg_class WHERE oid=pg_catalog.to_regclass({table})
                """).SingleAsync()).IsFalse();
        }
        finally
        {
            await using var restore = new NpgsqlCommand($"ALTER TABLE {table} FORCE ROW LEVEL SECURITY",
                (NpgsqlConnection)migration.Database.GetDbConnection());
            await restore.ExecuteNonQueryAsync(CancellationToken.None);
        }
        await Assert.That(await reader.ReadForUserAsync(rows.Active.User, rows.Tenant)).IsEqualTo(expected);
        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Closed);
    }

    [Test]
    public async Task FailedOriginalQueryBalancesOpeningBeforeTheSameContextRecovers()
    {
        var rows = await SeedAsync();
        var interruption = new TerminateOriginalQueryBackend(fixture.ConnectionString);
        var interrupted = new TenantExploreDbContextFactory(
            fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime), poolSize: 1, interruption);
        await using var context = await interrupted.CreateDbContextAsync(rows.Tenant);
        var reader = new ActorOwnershipReader(context, fixture.NativeQueueEnrollment);
        var connection = context.Database.GetDbConnection();
        var contextId = context.ContextId;
        var denied = await Assert.ThrowsAsync<Exception>(() => reader.ReadForUserAsync(rows.Active.User, rows.Tenant));
        await Assert.That(interruption.Terminated).IsTrue();
        await Assert.That(denied).IsNotNull();
        IEnumerable<Exception> causes = denied is AggregateException aggregate ? aggregate.Flatten().InnerExceptions : [denied!];
        await Assert.That(causes.Any(error => error is NpgsqlException
            || error is UnauthorizedAccessException { Message: "actor_ownership_original_connection_changed" })).IsTrue();
        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Closed);
        await Assert.That(context.Database.CurrentTransaction).IsNull();

        await Assert.That(await reader.ReadForUserAsync(rows.Active.User, rows.Tenant))
            .IsEqualTo(new ActorOwnershipFacts(rows.Active.Actor, rows.Active.User, null, null));
        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Closed);
        await Assert.That(context.ContextId).IsEqualTo(contextId);
        await Assert.That(context.Database.GetDbConnection()).IsSameReferenceAs(connection);
        await Assert.That(interruption.LatestBackend).IsNotEqualTo(interruption.TerminatedBackend);
    }

    [Test]
    public async Task HealthyNonemptyReaderRejectsEnabledActorRlsWithoutHidingTheActorOrRepairingPolicy()
    {
        var rows = await SeedAsync();
        await using var context = await fixture.TenantFactory.CreateDbContextAsync(rows.Tenant);
        await context.Database.OpenConnectionAsync();
        try
        {
            var connection = context.Database.GetDbConnection();
            int backend = ((NpgsqlConnection)connection).ProcessID;
            var contextId = context.ContextId;
            var reader = new ActorOwnershipReader(context, fixture.NativeQueueEnrollment);
            var expected = new ActorOwnershipFacts(rows.Active.Actor, rows.Active.User, null, null);
            await Assert.That(await reader.ReadForUserAsync(rows.Active.User, rows.Tenant)).IsEqualTo(expected);

            await using var migration = fixture.CreateMigratorContext();
            await migration.Database.OpenConnectionAsync();
            string table = new HumanPrincipalSourceSql(migration).Table(typeof(Actor));
            async Task<bool> RlsEnabledAsync() => await migration.Database.SqlQuery<bool>(
                $"SELECT relrowsecurity AS \"Value\" FROM pg_catalog.pg_class WHERE oid=pg_catalog.to_regclass({table})").SingleAsync();
            await Assert.That(await RlsEnabledAsync()).IsFalse();
            try
            {
                await using (var change = new NpgsqlCommand($"ALTER TABLE {table} ENABLE ROW LEVEL SECURITY",
                    (NpgsqlConnection)migration.Database.GetDbConnection()))
                    await change.ExecuteNonQueryAsync();
                await Assert.That(await RlsEnabledAsync()).IsTrue();
                var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    reader.ReadForUserAsync(rows.Active.User, rows.Tenant));
                await Assert.That(denied?.Message).IsEqualTo("actor_ownership_read_permissions_drift");
                await Assert.That(await RlsEnabledAsync()).IsTrue();
                await Assert.That(context.ContextId).IsEqualTo(contextId);
                await Assert.That(ReferenceEquals(context.Database.GetDbConnection(), connection)).IsTrue();
                await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Open);
                await Assert.That(((NpgsqlConnection)connection).ProcessID).IsEqualTo(backend);
            }
            finally
            {
                await using var restore = new NpgsqlCommand($"ALTER TABLE {table} DISABLE ROW LEVEL SECURITY",
                    (NpgsqlConnection)migration.Database.GetDbConnection());
                await restore.ExecuteNonQueryAsync(CancellationToken.None);
            }

            await Assert.That(await reader.ReadForUserAsync(rows.Active.User, rows.Tenant)).IsEqualTo(expected);
            await Assert.That(await RlsEnabledAsync()).IsFalse();
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    [Test]
    [Arguments("foreign")]
    [Arguments("tenantless")]
    [Arguments("bypass")]
    public async Task ReaderCannotSubstituteTheOriginalTenant(string attack)
    {
        Guid selected = Guid.CreateVersion7(), requested = Guid.CreateVersion7();
        await using var context = attack == "tenantless"
            ? fixture.CreateEnrolledTenantlessDbContext()
            : fixture.CreateEnrolledTenantDbContext(new SelectedTenant(selected));
        context.BindTenantLease();
        if (attack == "bypass") context.EnableTenantFilterBypass("Actor ownership rejection invariant.");
        var reader = new ActorOwnershipReader(context, fixture.NativeQueueEnrollment);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            reader.ReadForUserAsync(Guid.CreateVersion7(), attack == "foreign" ? requested : selected));
    }

    [Test]
    [Arguments("description")]
    [Arguments("moderation")]
    [Arguments("profile")]
    public async Task RuntimeOwnershipReadDoesNotExposePrivateActorData(string field)
    {
        await using var context = await fixture.TenantFactory.CreateDbContextAsync(Guid.CreateVersion7());
        var actors = context.Actors.IgnoreAutoIncludes().AsNoTracking().Where(actor => actor.Id == Guid.Empty);
        var denied = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            _ = field switch
            {
                "description" => await actors.Select(actor => actor.Description).ToListAsync(),
                "moderation" => await actors.Select(actor => actor.ModerationReasonCode).ToListAsync(),
                "profile" => await actors.Select(actor => (string?)actor.Pii.DisplayName).ToListAsync(),
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
        });
        await Assert.That(denied?.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Test]
    public async Task MissingEnrollmentCannotLookLikeAnAbsentActor()
    {
        Guid tenant = Guid.CreateVersion7();
        await using var context = await fixture.TenantFactory.CreateDbContextAsync(tenant);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            new ActorOwnershipReader(context, null).ReadForUserAsync(Guid.CreateVersion7(), tenant));
        await Assert.That(denied?.Message).IsEqualTo("actor_ownership_enrollment_required");
    }

    [Test]
    public async Task MigratorCannotReplaceTheConfiguredRuntimeReader()
    {
        Guid tenant = Guid.CreateVersion7();
        await using var context = fixture.CreateMigratorContext(new SelectedTenant(tenant));
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            new ActorOwnershipReader(context, fixture.NativeQueueEnrollment).ReadForUserAsync(Guid.CreateVersion7(), tenant));
        await Assert.That(denied?.Message).IsEqualTo("actor_ownership_read_wrong_identity");
    }

    [Test]
    public async Task ReadPreservesCallerTransactionAndOpenConnection()
    {
        var rows = await SeedAsync();
        await using var context = await fixture.TenantFactory.CreateDbContextAsync(rows.Tenant);
        await context.Database.OpenConnectionAsync();
        try
        {
            var connection = context.Database.GetDbConnection();
            int backend = ((NpgsqlConnection)connection).ProcessID;
            await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await context.Database.BeginTransactionAsync();
                var facts = await new ActorOwnershipReader(context, fixture.NativeQueueEnrollment)
                    .ReadForUserAsync(rows.Active.User, rows.Tenant);
                await Assert.That(facts).IsEqualTo(new ActorOwnershipFacts(rows.Active.Actor, rows.Active.User, null, null));
                await Assert.That(ReferenceEquals(context.Database.CurrentTransaction, transaction)).IsTrue();
                await Assert.That(ReferenceEquals(context.Database.GetDbConnection(), connection)).IsTrue();
                await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Open);
                await Assert.That(((NpgsqlConnection)connection).ProcessID).IsEqualTo(backend);
                await transaction.RollbackAsync();
            });
            await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Open);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private Task<(Guid Tenant, Person Active)> SeedAsync() =>
        SeedAsync(async (context, tenant) => (tenant, await AddPersonAsync(context, tenant)));

    private async Task<T> SeedAsync<T>(Func<ExploreDbContext, Guid, Task<T>> arrange)
    {
        await using var context = fixture.CreateMigratorContext();
        await using var humanGate = new HumanSecuritySourceGate(context);
        await using var human = await humanGate.AcquireAsync();
        await using var discoveryGate = new EventDiscoveryEnrollmentGate(context);
        await using var discovery = await discoveryGate.AcquireAsync();
        return await new EfCoreUnitOfWork(context).ExecuteSerializableAsync(async _ =>
        {
            var tenant = Guid.CreateVersion7();
            context.Tenants.Add(Tenant(tenant));
            return await arrange(context, tenant);
        });
    }

    private static Tenant Tenant(Guid id) => new()
    {
        Id = id,
        FullName = "Actor ownership fixture",
        Slug = $"actor-owner-{id:N}",
        TenantStatusId = (int)TenantStatusEnum.Active,
        TenantStatus = null!
    };

    private static async Task<Person> AddPersonAsync(ExploreDbContext context, Guid tenant,
        TenantUserStatusEnum status = TenantUserStatusEnum.Active, bool deletedMember = false, bool deletedActor = false,
        bool suspendedActor = false)
    {
        Guid user = Guid.CreateVersion7(), actor = Guid.CreateVersion7();
        context.Users.Add(new User { Id = user, Pii = null!, ConcurrencyStamp = Guid.CreateVersion7() });
        context.Actors.Add(new Actor
        {
            Id = actor,
            UserId = user,
            ActorTypeId = (int)ActorTypeEnum.User,
            ActorType = null!,
            Pii = null!,
            IsDeleted = deletedActor,
            IsSuspended = suspendedActor,
            Description = "Private profile not needed for ownership",
            ConcurrencyStamp = Guid.CreateVersion7()
        });
        context.TenantUsers.Add(new TenantUser
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            Tenant = null!,
            UserId = user,
            User = null!,
            ActorId = actor,
            StatusId = (int)status,
            IsDeleted = deletedMember,
            JoinedAt = new DateTime(2028, 4, 5, 12, 0, 0, DateTimeKind.Utc)
        });
        // Bound each provider batch to one ownership graph while the outer transaction holds both gates.
        await context.SaveChangesAsync();
        return new Person(user, actor);
    }

    private sealed record Person(Guid User, Guid Actor);
    private sealed record Rows(Guid Tenant, Person Active, Person Suspended, Person DeletedMember, Person DeletedActor, Person Foreign);
    private sealed record SelectedTenant(Guid TenantId) : ITenantContext;

    private sealed class TerminateOriginalQueryBackend(string connectionString) : DbCommandInterceptor
    {
        internal bool Terminated { get; private set; }
        internal int TerminatedBackend { get; private set; }
        internal int LatestBackend { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            LatestBackend = ((NpgsqlConnection)command.Connection!).ProcessID;
            if (!Terminated)
            {
                TerminatedBackend = LatestBackend;
                await using var administrator = new NpgsqlConnection(connectionString);
                await administrator.OpenAsync(cancellationToken);
                await using var terminate = new NpgsqlCommand("SELECT pg_catalog.pg_terminate_backend(@backend)", administrator);
                terminate.Parameters.AddWithValue("backend", TerminatedBackend);
                Terminated = (bool)(await terminate.ExecuteScalarAsync(cancellationToken))!;
            }
            return result;
        }
    }
}
