#nullable enable

using System.Security.Cryptography;
using Event.Persistence.IntegrationTests.Fixtures;
using Event.Testing.PostgreSql;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Persistence.Privacy.ErasureAuthority;
using Explore.Persistence.Repositories;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Event.Persistence.IntegrationTests.Migrations;

[Property("Category", "ExploreDatabaseMigrator")]
public sealed class PostgresMigrationAuthorityIsolationTests
{
    [Test]
    [ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
    public async Task UserPiiRevisionDefaultMatchesTheModelAfterNativeMigrations(PostgreSqlContainerFixture fixture)
    {
        string databaseName = $"revision_default_{Guid.CreateVersion7():N}";
        var administrator = new NpgsqlConnectionStringBuilder(fixture.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };
        await using var administration = new NpgsqlConnection(administrator.ConnectionString);
        await administration.OpenAsync();
        await ExecuteAsync(administration, $"CREATE DATABASE \"{databaseName}\"");
        try
        {
            await using var context = CreateContext(Options(administrator, databaseName,
                administrator.Username!, administrator.Password!, PrimaryDatabaseRole.Migrator));
            await context.Database.MigrateAsync();
            var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Explore.Domain.UserPii))
                ?? throw new InvalidOperationException("user_pii_model_missing");
            var revision = entity.FindProperty("_birthDateRevision")
                ?? throw new InvalidOperationException("user_pii_revision_model_missing");
            var literal = revision.FindAnnotation(RelationalAnnotationNames.DefaultValue);
            string? expected = literal is null ? revision.GetDefaultValueSql()
                : Convert.ToString(literal.Value, System.Globalization.CultureInfo.InvariantCulture);
            await context.Database.OpenConnectionAsync();
            await using var query = new NpgsqlCommand("""
                SELECT pg_catalog.pg_get_expr(d.adbin,d.adrelid)
                FROM pg_catalog.pg_attribute a
                JOIN pg_catalog.pg_class c ON c.oid=a.attrelid
                JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
                WHERE n.nspname=@schema AND c.relname=@table AND a.attname=@column
                    AND a.attnum>0 AND NOT a.attisdropped
                """, (NpgsqlConnection)context.Database.GetDbConnection());
            query.Parameters.AddWithValue("schema", entity.GetSchema() ?? RelationalModelNamespace.DefaultSchema);
            query.Parameters.AddWithValue("table", entity.GetTableName()!);
            query.Parameters.AddWithValue("column", revision.GetColumnName(
                StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema()))!);
            await using var reader = await query.ExecuteReaderAsync();
            await Assert.That(await reader.ReadAsync()).IsTrue();
            string? actual = reader.IsDBNull(0) ? null : reader.GetString(0);
            await Assert.That(actual).IsEqualTo(expected);
        }
        finally
        {
            await ExecuteAsync(administration, $"DROP DATABASE \"{databaseName}\" WITH (FORCE)");
        }
    }

    [Test]
    [CombinedDataSources]
    public async Task CoLocatedRecoveryUpgradePreservesExistingCounterAndNamespace(
        [Arguments(false, true)] bool customSchema,
        [ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)] PostgreSqlContainerFixture fixture)
    {
        string suffix = Guid.CreateVersion7().ToString("N");
        string databaseName = $"authority_upgrade_{suffix}";
        string schema = customSchema ? $"authority_{suffix}" : RelationalModelNamespace.DefaultSchema;
        var administrator = new NpgsqlConnectionStringBuilder(fixture.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };
        await using var administration = new NpgsqlConnection(administrator.ConnectionString);
        await administration.OpenAsync();
        await ExecuteAsync(administration, $"CREATE DATABASE \"{databaseName}\"");
        try
        {
            var database = Options(administrator, databaseName,
                administrator.Username!, administrator.Password!, PrimaryDatabaseRole.Migrator) with
            {
                Schema = schema
            };
            var options = TestDbContextOptions.Create<CoLocatedPrivacyErasureAuthorityDbContext>();
            PrimaryDatabaseProviderComposition.ConfigureCoLocatedPrivacyErasureAuthority(options, database);
            await using var authority = new CoLocatedPrivacyErasureAuthorityDbContext(options.Options);
            await authority.GetService<IMigrator>().MigrateAsync("20261002043813_RetainedExternalIdentityFences");
            await using var connection = new NpgsqlConnection(
                PrimaryDatabaseConfiguration.BuildConnectionString(database).ConnectionString);
            await connection.OpenAsync();
            // The predecessor model lacks recovery columns, so seed its physical shape.
            await ExecuteAsync(connection, $"""
                INSERT INTO "{schema}".authority_counter
                    (singleton, last_sequence, retained_floor_sequence)
                VALUES (true, 9, 4);
                """);
            await authority.Database.MigrateAsync();
            var runtimeOptions = TestDbContextOptions.Create<CoLocatedPrivacyErasureAuthorityDbContext>();
            PrimaryDatabaseProviderComposition.ConfigureCoLocatedPrivacyErasureAuthority(
                runtimeOptions, database with { Role = PrimaryDatabaseRole.Runtime });
            await using var runtime = new CoLocatedPrivacyErasureAuthorityDbContext(runtimeOptions.Options);
            var counter = await runtime.AuthorityCounters.AsNoTracking().SingleAsync();
            await Assert.That(counter.LastSequence).IsEqualTo(9);
            await Assert.That(counter.RetainedFloorSequence).IsEqualTo(4);
            await Assert.That(counter.Revision).IsEqualTo(1);
            await Assert.That(counter.RecoveryGeneration).IsEqualTo(1);
            await Assert.That(counter.StoreId.Version).IsEqualTo(7);
            await authority.Database.MigrateAsync();
            await using (var reopened = new CoLocatedPrivacyErasureAuthorityDbContext(runtimeOptions.Options))
            {
                await Assert.That((await reopened.AuthorityCounters.AsNoTracking().SingleAsync()).StoreId)
                    .IsEqualTo(counter.StoreId);
            }
            foreach (string assignment in new[]
            {
                "revision = 0",
                "recovery_generation = -1",
                "store_id = '00000000-0000-4000-8000-000000000001'::uuid",
                "store_id = '00000000-0000-7000-0000-000000000001'::uuid"
            })
            {
                var rejected = await Assert.ThrowsAsync<PostgresException>(() =>
                    ExecuteAsync(connection, $"UPDATE \"{schema}\".authority_counter SET {assignment}"));
                await Assert.That(rejected!.SqlState).IsEqualTo(PostgresErrorCodes.CheckViolation);
                await Assert.That(rejected.ConstraintName)
                    .IsEqualTo("ck_privacy_erasure_authority_counter_recovery");
            }
            if (customSchema)
            {
                await using var query = new NpgsqlCommand(
                    "SELECT to_regclass('islamu_event.authority_counter') IS NULL", connection);
                await Assert.That((bool)(await query.ExecuteScalarAsync())!).IsTrue();
            }
        }
        finally
        {
            await ExecuteAsync(administration, $"DROP DATABASE \"{databaseName}\" WITH (FORCE)");
        }
    }

    [Test]
    [TUnit.Core.Executors.TestExecutor<FreshEfProcessExecutor>]
    public async Task MigrateAndSeedUsesConfiguredNamespaceForPoliciesAndSeedWithoutRuntimeCredentialPromotion()
    {
        string suffix = Guid.CreateVersion7().ToString("N");
        string databaseName = $"migration_namespace_{suffix}";
        string schema = $"event_{suffix}";
        await using (var cluster = NewMigrationCluster(databaseName, "namespace_migrator", NewPassword()))
        {
            await cluster.StartAsync();
            var administrator = new NpgsqlConnectionStringBuilder(cluster.GetConnectionString());
            var migrationOptions = Options(administrator, databaseName,
                administrator.Username!, administrator.Password!, PrimaryDatabaseRole.Migrator) with
            {
                Schema = schema
            };
            using var configuration = await EnrollMigrationClusterAsync(administrator,
                "namespace_runtime", NewPassword());
            await ExploreDatabaseMigrator.MigrateAndSeedAsync(
                ProductionHostEnvironment.Instance, configuration, migrationOptions, new MigrationOperationLogger());
            await using var verification = new NpgsqlConnection(
                PrimaryDatabaseConfiguration.BuildConnectionString(migrationOptions).ConnectionString);
            await verification.OpenAsync();
            await using var query = verification.CreateCommand();
            query.CommandText = $"""
                SELECT EXISTS (
                    SELECT 1 FROM "{schema}".ui_theme_presets
                    WHERE theme_key = 'enterprise-blue' AND tenant_id IS NULL),
                    NOT EXISTS (
                        SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                        WHERE n.nspname = 'islamu_event' AND c.relkind = 'r'),
                    EXISTS (
                        SELECT 1 FROM pg_policy p JOIN pg_class c ON c.oid = p.polrelid
                        JOIN pg_namespace n ON n.oid = c.relnamespace
                        WHERE n.nspname = @schema AND c.relname = 'tenant_setting_overrides'
                          AND c.relrowsecurity AND c.relforcerowsecurity
                          AND p.polname = 'tenant_isolation'
                          AND pg_catalog.obj_description(p.oid, 'pg_policy') LIKE 'event-tenant-policy:v2:%');
                """;
            query.Parameters.AddWithValue("schema", schema);
            await using var reader = await query.ExecuteReaderAsync();
            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert.That(reader.GetBoolean(0)).IsTrue();
            await Assert.That(reader.GetBoolean(1)).IsTrue();
            await Assert.That(reader.GetBoolean(2)).IsTrue();
        }
    }

    [Test]
    [ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
    public async Task CanonicalMigrationOwnsItsExecutionLeaseWithoutBindingTheCaller(PostgreSqlContainerFixture fixture)
    {
        var selected = fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Migrator);
        await using var container = new PostgreSqlBuilder(global::Event.Testing.Persistence.PostgreSqlTestImage.Reference)
            .WithDatabase("migration_lease_" + Guid.CreateVersion7().ToString("N"))
            .WithUsername(selected.Username!)
            .WithPassword(selected.Password!)
            .Build();
        await container.StartAsync();
        var endpoint = new NpgsqlConnectionStringBuilder(container.GetConnectionString());
        await using var migration = CreateContext(Options(endpoint, endpoint.Database!,
            selected.Username!, selected.Password!, PrimaryDatabaseRole.Migrator));
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Migrator:Username"] = fixture.NativeQueueEnrollment.MigratorLogin,
                ["Database:Global:Username"] = fixture.NativeQueueEnrollment.GlobalLogin,
                ["Database:Runtime:Username"] = fixture.NativeQueueEnrollment.RuntimeLogin,
                ["Database:EmailPolicyInstanceMutation:Username"] =
                    fixture.NativeQueueEnrollment.EmailInstanceMutationLogin,
                ["Database:EmailPolicyTenantMutation:Username"] =
                    fixture.NativeQueueEnrollment.EmailTenantMutationLogin,
                ["Database:TenantRetirement:Username"] =
                    fixture.NativeQueueEnrollment.TenantRetirementLogin,
                ["Database:InstanceKeyRead:Username"] =
                    fixture.GetNativeQueueOptions(PrimaryDatabaseRole.InstanceKeyRead).Username,
                ["Database:InstanceKeyWrite:Username"] =
                    fixture.GetNativeQueueOptions(PrimaryDatabaseRole.InstanceKeyWrite).Username,
                ["Database:InstanceKeyIssuance:Username"] =
                    fixture.GetNativeQueueOptions(PrimaryDatabaseRole.InstanceKeyIssuance).Username,
                ["Database:PlatformKeyReport:Username"] =
                    fixture.GetNativeQueueOptions(PrimaryDatabaseRole.PlatformKeyReport).Username
            }).Build();
        await migration.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)migration.Database.GetDbConnection();
        await AssertAuthorityAsync(connection, fixture.NativeQueueEnrollment.MigratorLogin, privileged: true);
        // Native role ownership is cluster-wide; start without unrelated fixture grants.
        foreach (var role in new[]
        {
            PrimaryDatabaseRole.Global, PrimaryDatabaseRole.Runtime,
            PrimaryDatabaseRole.EmailPolicyInstanceMutation, PrimaryDatabaseRole.EmailPolicyTenantMutation,
            PrimaryDatabaseRole.TenantRetirement,
            PrimaryDatabaseRole.InstanceKeyRead, PrimaryDatabaseRole.InstanceKeyWrite,
            PrimaryDatabaseRole.InstanceKeyIssuance, PrimaryDatabaseRole.PlatformKeyReport
        })
        {
            var account = fixture.GetNativeQueueOptions(role);
            string login = account.Username!.Replace("\"", "\"\"", StringComparison.Ordinal);
            string password = account.Password!.Replace("'", "''", StringComparison.Ordinal);
            await ExecuteAsync(connection, $"""
                CREATE ROLE "{login}" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
                    NOINHERIT NOREPLICATION NOBYPASSRLS PASSWORD '{password}';
                """);
        }

        await ExploreDatabaseMigrator.MigrateAsync(migration, configuration);

        await AssertMigrationHistoryAsync(migration);
        await AssertAuthorityAsync(connection, fixture.NativeQueueEnrollment.MigratorLogin, privileged: true);
        var unbound = Assert.Throws<InvalidOperationException>(() => migration.RequireBoundTenantLease());
        await Assert.That(unbound.Message).IsEqualTo("tenant_lease_not_bound");
        await Assert.That(migration.ChangeTracker.Entries()).IsEmpty();

        PrimaryDatabaseConnectionOptions ApplicationOptions(PrimaryDatabaseRole role)
        {
            var account = fixture.GetNativeQueueOptions(role);
            return Options(endpoint, endpoint.Database!, account.Username!, account.Password!, role);
        }
        var factories = new InstanceApiKeyDbContextFactories(
            ApplicationOptions(PrimaryDatabaseRole.Runtime),
            ApplicationOptions(PrimaryDatabaseRole.Global),
            [
                ApplicationOptions(PrimaryDatabaseRole.InstanceKeyRead),
                ApplicationOptions(PrimaryDatabaseRole.InstanceKeyWrite),
                ApplicationOptions(PrimaryDatabaseRole.InstanceKeyIssuance),
                ApplicationOptions(PrimaryDatabaseRole.PlatformKeyReport)
            ], PlatformApiKeySourceEnrollment.Bind(configuration));
        await factories.RequireReadyAsync(TestContext.Current!.Execution.CancellationToken);
        var globalFactory = new GlobalExploreDbContextFactory(ApplicationOptions(PrimaryDatabaseRole.Global));
        var admission = new GenericOutboxAdmission(globalFactory, TimeProvider.System);
        var claims = await admission.ClaimDueAsync(
            1, DateTime.UtcNow, TestContext.Current.Execution.CancellationToken);
        await Assert.That(claims).IsEmpty();
        var notificationClaims = await new NotificationOutboxAdmission(globalFactory, TimeProvider.System)
            .ClaimDueAsync(1, DateTime.UtcNow, TestContext.Current.Execution.CancellationToken);
        await Assert.That(notificationClaims).IsEmpty();
        var fanout = new NotificationFanoutAdmission(globalFactory,
            new TenantExploreDbContextFactory(ApplicationOptions(PrimaryDatabaseRole.Runtime)));
        var fanoutRound = await fanout.ClaimDueRoundAsync(
            new("migration-enrollment", DateTime.UtcNow, TimeSpan.FromMinutes(1), 1, 1, 1, 2, 1),
            TestContext.Current.Execution.CancellationToken);
        await Assert.That(fanoutRound.Claims).IsEmpty();
        await Assert.That(fanoutRound.CandidateCount).IsEqualTo(0);
        var fanoutSnapshot = await fanout.GetProcessorSnapshotAsync(
            DateTime.UtcNow, TestContext.Current.Execution.CancellationToken);
        await Assert.That(fanoutSnapshot.DueOccurrenceCount).IsEqualTo(0);
        await Assert.That(fanoutSnapshot.ActiveClaimCount).IsEqualTo(0);
        await Assert.That(fanoutSnapshot.OldestDueAt).IsNull();
        var queueHealth = await new QueueDrainHealthRepository(globalFactory).GetSnapshotAsync(
            DateTime.UtcNow, DateTime.UtcNow.AddMinutes(-5), TestContext.Current.Execution.CancellationToken);
        await Assert.That(queueHealth.IntegrationDue).IsEqualTo(0);
        await Assert.That(queueHealth.IncomingDue).IsEqualTo(0);
        await Assert.That(queueHealth.PdsDue).IsEqualTo(0);
        int reviewDepth = await new EventLocationPrivacyReviewReader(globalFactory)
            .CountNeedingPrivacyReviewAsync(TestContext.Current.Execution.CancellationToken);
        await Assert.That(reviewDepth).IsEqualTo(0);
        var effectHealth = await new IncomingWebhookEffectHealthReader(globalFactory, fixture.NativeQueueEnrollment)
            .ReadAsync(DateTime.UtcNow, TestContext.Current.Execution.CancellationToken);
        await Assert.That(effectHealth.DueEffects).IsEqualTo(0);
        await Assert.That(effectHealth.StaleLeases).IsEqualTo(0);
        var fairReturnHealth = await new FairReturnOrchestrationHealthReader(globalFactory, fixture.NativeQueueEnrollment)
            .ReadAsync(DateTime.UtcNow, TestContext.Current.Execution.CancellationToken);
        await Assert.That(fairReturnHealth.Pending).IsEqualTo(0);
        await Assert.That(fairReturnHealth.Processing).IsEqualTo(0);
        await Assert.That(fairReturnHealth.Unknown).IsEqualTo(0);
        await Assert.That(fairReturnHealth.DeadLettered).IsEqualTo(0);
        await Assert.That(fairReturnHealth.OldestPendingAt).IsNull();
        var pointers = await new EmailDispatchPointerPublicationStore(globalFactory, fixture.NativeQueueEnrollment)
            .GetPublishBatchAsync(1, DateTime.UtcNow, DateTime.UtcNow.AddSeconds(-30),
                TestContext.Current.Execution.CancellationToken);
        await Assert.That(pointers).IsEmpty();
        var directory = new TenantLookupSource(globalFactory);
        await Assert.That(await directory.GetTenantLookupsAsync(
            TestContext.Current.Execution.CancellationToken)).IsEmpty();
        DateTime healthAt = DateTime.UtcNow;
        var emailHealth = await new EmailDispatchHealthSnapshotReader(globalFactory).ReadAsync(
            healthAt, healthAt.AddMinutes(-5), 5, TestContext.Current.Execution.CancellationToken);
        await Assert.That(emailHealth.DueDispatchCount).IsEqualTo(0);
        await Assert.That(emailHealth.TenantBacklogSample).IsEmpty();
        await AssertAuthorityAsync(connection, fixture.NativeQueueEnrollment.MigratorLogin, privileged: true);
        await Assert.That(migration.ChangeTracker.Entries()).IsEmpty();
    }

    [Test]
    [TUnit.Core.Executors.TestExecutor<FreshEfProcessExecutor>]
    public async Task MigrateAndSeedAsync_OrdinaryRuntimeCannotOwnMigrationWork_MigratorCompletesAdjustmentsAndSeed()
    {
        string suffix = Guid.NewGuid().ToString("N");
        string databaseName = $"migration_authority_{suffix}";
        string migratorName = $"migration_owner_{suffix}";
        string runtimeName = $"migration_runtime_{suffix}";
        string migratorPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        string runtimePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        // Native catalogue ownership is cluster-wide; each authority witness needs an empty cluster.
        await using (var cluster = NewMigrationCluster(databaseName, migratorName, migratorPassword))
        {
            await cluster.StartAsync();
            var administrator = new NpgsqlConnectionStringBuilder(cluster.GetConnectionString());
            using var configuration = await EnrollMigrationClusterAsync(administrator, runtimeName, runtimePassword);

            PrimaryDatabaseConnectionOptions migrationOptions = Options(
                administrator, databaseName, migratorName, migratorPassword, PrimaryDatabaseRole.Migrator);
            PrimaryDatabaseConnectionOptions runtimeOptions = Options(
                administrator, databaseName, runtimeName, runtimePassword, PrimaryDatabaseRole.Runtime);
            await using ExploreDbContext migration = CreateContext(migrationOptions);
            await migration.Database.OpenConnectionAsync();
            var migrationConnection = (NpgsqlConnection)migration.Database.GetDbConnection();
            await AssertAuthorityAsync(migrationConnection, migratorName, privileged: true);

            // Arrange the pre-adjustment schema from the real migration chain.
            // The production migration-and-seed entry point is the action below.
            await migration.Database.MigrateAsync();
            await AssertMigrationHistoryAsync(migration);
            await PostgresModelConstraintApplier.ApplyAsync(migration);
            await PostgresTenantRowLevelSecurityModel.ApplyAsync(migration);

            await ExecuteAsync(migrationConnection,
                $"""
                REVOKE ALL ON DATABASE "{databaseName}" FROM PUBLIC;
                GRANT CONNECT ON DATABASE "{databaseName}" TO "{runtimeName}";
                REVOKE CREATE ON SCHEMA public FROM PUBLIC;
                REVOKE ALL ON SCHEMA islamu_event FROM PUBLIC;
                GRANT USAGE ON SCHEMA islamu_event TO "{runtimeName}";
                GRANT SELECT ON TABLE islamu_event.ui_theme_presets TO "{runtimeName}";
                DELETE FROM islamu_event.ui_theme_presets;
                ALTER TABLE islamu_event.event_sessions
                    DROP CONSTRAINT ex_event_session_room_no_overlap;
                ALTER TABLE islamu_event.event_sessions DISABLE ROW LEVEL SECURITY;
                ALTER TABLE islamu_event.event_sessions NO FORCE ROW LEVEL SECURITY;
                """);
            await AssertAdjustmentStateAsync(migrationConnection, completed: false);
            await Assert.That(await migration.UiThemePresets.AnyAsync()).IsFalse();

            await using ExploreDbContext runtime = CreateContext(runtimeOptions);
            await runtime.Database.OpenConnectionAsync();
            var runtimeConnection = (NpgsqlConnection)runtime.Database.GetDbConnection();
            await AssertAuthorityAsync(runtimeConnection, runtimeName, privileged: false);
            await AssertRuntimePrivilegesAsync(runtimeConnection, "before migration");

            // Negative probes are independent of the successful operation required below.
            PostgresException? deniedDdl = await Assert.That(async () =>
                    await ExecuteAsync(runtimeConnection,
                        "ALTER TABLE islamu_event.event_sessions ENABLE ROW LEVEL SECURITY"))
                .Throws<PostgresException>();
            await Assert.That(deniedDdl!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
            PostgresException? deniedElevation = await Assert.That(async () =>
                    await ExecuteAsync(runtimeConnection, $"SET ROLE \"{migratorName}\""))
                .Throws<PostgresException>();
            await Assert.That(deniedElevation!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
            await AssertAuthorityAsync(runtimeConnection, runtimeName, privileged: false);
            await AssertAuthorityAsync(migrationConnection, migratorName, privileged: true);

            var logger = new MigrationOperationLogger();

            // This call must complete; a privilege exception is the regression, not success.
            await ExploreDatabaseMigrator.MigrateAndSeedAsync(
                ProductionHostEnvironment.Instance,
                configuration,
                migrationOptions,
                logger);

            await Assert.That(logger.Operations).IsEquivalentTo(
                new[]
                {
                    "Application", "ProviderAdjustments", "DataProtection", "AuthorityCoLocatedPostgreSql",
                    // This logger records both start and completion for each seed operation.
                    "SeedLookups", "SeedLookups", "SeedTenantBranding", "SeedTenantBranding", "Seed"
                },
                TUnit.Assertions.Enums.CollectionOrdering.Matching);
            await AssertAdjustmentStateAsync(migrationConnection, completed: true);
            await AssertMigrationHistoryAsync(migration);
            await Assert.That(await migration.UiThemePresets.AsNoTracking()
                .AnyAsync(preset => preset.IsSystem && preset.TenantId == null
                    && preset.ThemeKey == "enterprise-blue")).IsTrue();
            await Assert.That(await migration.LocationKinds.AsNoTracking().AnyAsync()).IsTrue();

            var dataProtectionOptions = TestDbContextOptions.Create<DataProtectionKeyContext>();
            PrimaryDatabaseProviderComposition.ConfigureDataProtection(dataProtectionOptions, migrationOptions);
            await using var dataProtection = new DataProtectionKeyContext(dataProtectionOptions.Options);
            await AssertMigrationHistoryAsync(dataProtection);
            var authorityOptions = TestDbContextOptions.Create<CoLocatedPrivacyErasureAuthorityDbContext>();
            PrimaryDatabaseProviderComposition.ConfigureCoLocatedPrivacyErasureAuthority(authorityOptions, migrationOptions);
            await using var authority = new CoLocatedPrivacyErasureAuthorityDbContext(authorityOptions.Options);
            await AssertMigrationHistoryAsync(authority);

            await AssertAuthorityAsync(runtimeConnection, runtimeName, privileged: false);
            await AssertRuntimePrivilegesAsync(runtimeConnection, "after migration");
        }
    }

    private static PostgreSqlContainer NewMigrationCluster(string database, string migrator, string password) =>
        new PostgreSqlBuilder(global::Event.Testing.Persistence.PostgreSqlTestImage.Reference)
            .WithDatabase(database)
            .WithUsername(migrator)
            .WithPassword(password)
            .Build();

    private static async Task<ConfigurationRoot> EnrollMigrationClusterAsync(
        NpgsqlConnectionStringBuilder administrator, string runtimeLogin, string runtimePassword)
    {
        var enrollment = new PostgresNativeQueueEnrollment(
            administrator.Username!, "migration_global", runtimeLogin, "migration_email_instance",
            "migration_email_tenant", "migration_retirement");
        var logins = new Dictionary<PrimaryDatabaseRole, (string Username, string Password)>
        {
            [PrimaryDatabaseRole.Runtime] = (runtimeLogin, runtimePassword),
            [PrimaryDatabaseRole.Global] = (enrollment.GlobalLogin, NewPassword()),
            [PrimaryDatabaseRole.EmailPolicyInstanceMutation] = (enrollment.EmailInstanceMutationLogin, NewPassword()),
            [PrimaryDatabaseRole.EmailPolicyTenantMutation] = (enrollment.EmailTenantMutationLogin, NewPassword()),
            [PrimaryDatabaseRole.TenantRetirement] = (enrollment.TenantRetirementLogin, NewPassword()),
            [PrimaryDatabaseRole.InstanceKeyRead] = ("migration_key_read", NewPassword()),
            [PrimaryDatabaseRole.InstanceKeyWrite] = ("migration_key_write", NewPassword()),
            [PrimaryDatabaseRole.InstanceKeyIssuance] = ("migration_key_issuance", NewPassword()),
            [PrimaryDatabaseRole.PlatformKeyReport] = ("migration_key_report", NewPassword()),
            [PrimaryDatabaseRole.LocalIdentityWriter] = ("migration_identity_writer", NewPassword())
        };
        await PostgresTestRoleBootstrap.ProvisionAsync(administrator.ConnectionString, enrollment, logins);
        var values = new Dictionary<string, string?>
        {
            ["Database:Migrator:Username"] = enrollment.MigratorLogin,
            ["IdentityDatabase:Topology"] = "Colocated",
            ["PrivacyErasure:Authority:Topology"] = "CoLocated"
        };
        foreach (var (role, login) in logins)
            values.Add($"Database:{role}:Username", login.Username);
        return (ConfigurationRoot)new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static string NewPassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private static PrimaryDatabaseConnectionOptions Options(
        NpgsqlConnectionStringBuilder administrator,
        string database,
        string username,
        string password,
        PrimaryDatabaseRole role) => new()
        {
            Role = role,
            Provider = PrimaryDatabaseProvider.PostgreSql,
            Host = administrator.Host,
            Port = administrator.Port,
            Database = database,
            Username = username,
            Password = password,
            TlsMode = PrimaryDatabaseTlsMode.Disabled,
        };

    private static ExploreDbContext CreateContext(PrimaryDatabaseConnectionOptions database)
    {
        var options = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(options, database);
        return new ExploreDbContext(options.Options);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task AssertAuthorityAsync(
        NpgsqlConnection connection,
        string expectedUser,
        bool privileged)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT current_user::text, session_user::text, rolsuper, rolbypassrls,
                   rolcreatedb, rolcreaterole, rolreplication, rolinherit
            FROM pg_catalog.pg_roles WHERE rolname = current_user
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        await Assert.That(await reader.ReadAsync()).IsTrue();
        await Assert.That(reader.GetString(0)).IsEqualTo(expectedUser);
        await Assert.That(reader.GetString(1)).IsEqualTo(expectedUser);
        await Assert.That(reader.GetBoolean(2)).IsEqualTo(privileged);
        if (!privileged)
        {
            for (int column = 3; column <= 7; column++)
            {
                await Assert.That(reader.GetBoolean(column)).IsFalse();
            }
        }
    }

    private static async Task AssertRuntimePrivilegesAsync(NpgsqlConnection connection, string phase)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT
                has_database_privilege(current_user, current_database(), 'CREATE') AS database_create,
                has_database_privilege(current_user, current_database(), 'TEMP') AS database_temp,
                EXISTS (
                    SELECT 1 FROM pg_catalog.pg_namespace
                    WHERE has_schema_privilege(current_user, oid, 'CREATE')) AS schema_create,
                EXISTS (
                    SELECT 1 FROM pg_catalog.pg_roles
                    WHERE rolname <> current_user AND pg_has_role(current_user, oid, 'SET')) AS role_set,
                EXISTS (
                    SELECT 1 FROM pg_catalog.pg_shdepend
                    WHERE refclassid = 'pg_catalog.pg_authid'::regclass
                      AND refobjid = (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user)
                      AND deptype = 'o') AS owns_object,
                has_table_privilege(current_user, 'islamu_event.event_sessions', 'SELECT') AS sessions_select,
                has_table_privilege(current_user, 'islamu_event.event_sessions', 'INSERT') AS sessions_insert,
                has_table_privilege(current_user, 'islamu_event.ui_theme_presets', 'SELECT') AS themes_select,
                has_table_privilege(current_user, 'islamu_event.ui_theme_presets', 'INSERT') AS themes_insert,
                has_table_privilege(current_user, 'islamu_event.ui_theme_presets', 'UPDATE') AS themes_update,
                has_table_privilege(current_user, 'islamu_event.ui_theme_presets', 'DELETE') AS themes_delete
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        await Assert.That(await reader.ReadAsync()).IsTrue();
        // Include all mismatches so a failed run identifies the exact effective privilege
        // without exposing generated login names or connection details.
        var differences = new List<string>();
        for (int column = 0; column < reader.FieldCount; column++)
        {
            string privilege = reader.GetName(column);
            bool expected = privilege == "themes_select";
            bool actual = reader.GetBoolean(column);
            if (actual != expected)
                differences.Add($"{privilege}: expected {expected}, observed {actual}");
        }
        await reader.CloseAsync();
        if (differences.Any(difference => difference.StartsWith("role_set", StringComparison.Ordinal)))
        {
            // Name only the fixed contract roles; generated logins end in a 32-hex suffix and stay out of the report.
            await using var roles = new NpgsqlCommand(
                """
                SELECT string_agg(r.rolname, ', ' ORDER BY r.rolname)
                FROM pg_catalog.pg_roles r
                WHERE r.rolname <> current_user
                  AND pg_has_role(current_user, r.oid, 'SET')
                  AND r.rolname !~ '[0-9a-f]{32}$'
                """,
                connection);
            string? settable = await roles.ExecuteScalarAsync() as string;
            differences.Add($"role_set targets: {settable ?? "only generated logins"}");
        }
        await Assert.That(differences).IsEmpty().Because($"Runtime privileges {phase}: {string.Join("; ", differences)}");
    }

    private static async Task AssertAdjustmentStateAsync(NpgsqlConnection connection, bool completed)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT table_entry.relrowsecurity, table_entry.relforcerowsecurity,
                EXISTS (
                    SELECT 1 FROM pg_catalog.pg_constraint
                    WHERE conrelid = table_entry.oid
                      AND conname = 'ex_event_session_room_no_overlap' AND contype = 'x'),
                EXISTS (
                    SELECT 1 FROM pg_catalog.pg_policy
                    WHERE polrelid = table_entry.oid AND polname = 'tenant_isolation'),
                table_entry.relowner = (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user)
            FROM pg_catalog.pg_class AS table_entry
            WHERE table_entry.oid = 'islamu_event.event_sessions'::regclass
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        await Assert.That(await reader.ReadAsync()).IsTrue();
        for (int column = 0; column <= 2; column++)
        {
            await Assert.That(reader.GetBoolean(column)).IsEqualTo(completed);
        }
        await Assert.That(reader.GetBoolean(3)).IsTrue();
        await Assert.That(reader.GetBoolean(4)).IsTrue();
    }

    private static async Task AssertMigrationHistoryAsync(DbContext context)
    {
        string[] known = context.Database.GetMigrations().ToArray();
        await Assert.That(known).IsNotEmpty();
        await Assert.That((await context.Database.GetAppliedMigrationsAsync()).ToArray())
            .IsEquivalentTo(known, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }
}
