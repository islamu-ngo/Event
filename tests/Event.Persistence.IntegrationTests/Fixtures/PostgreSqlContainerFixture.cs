using System.Collections.Concurrent;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Images;
using Event.Testing;
using Event.Testing.PostgreSql;
using Event.Testing.Persistence;
using Explore.Application.Contracts.Infrastructure;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Identity;
using Explore.Persistence.Privacy.ErasureAuthority;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using Testcontainers.PostgreSql;
using TUnit.Core;
using TUnit.Core.Interfaces;

namespace Event.Persistence.IntegrationTests.Fixtures;

/// <summary>
/// Shared PostgreSQL container fixture with production provisioning and in-place data restore.
/// Supports dynamic schema-per-run isolation (SET search_path = test_<run_id>) for race-free test execution.
/// </summary>
public class PostgreSqlContainerFixture : IAsyncInitializer, IAsyncDisposable
{
    private const string OwnerLabel = "islamu.assurance.owner";
    private const string ResourceLabel = "islamu.assurance.resource";
    private const string FixtureLabel = "islamu.assurance.fixture";
    private PostgreSqlContainer? _container;
    private AssuranceOwnershipContext? _assurance;
    private readonly string _fixtureNonce = Guid.CreateVersion7().ToString("N");
    private readonly DateTime _constructedAtUtc = DateTime.UtcNow;
    private readonly DateTime _constructorReturnedAtUtc;
    private string? _intendedContainerName;
    private int _stageSequence;
    private readonly IdentityDatabaseTopology _identityTopology;
    private readonly object _initializationLock = new();
    private Task? _initialization;
    private Task? _localIdentityWriterPreparation;
    private int _disposed;
    private readonly ConcurrentBag<string> _isolatedSchemas = new();
    private readonly ConcurrentBag<string> _isolatedDatabases = new();
    private readonly MemoryCache _metadataCache = new(new MemoryCacheOptions());
    private string? _runtimeConnectionString;
    private PostgreSqlTestDatabase? _database;
    private ITenantExploreDbContextFactory? _tenantFactory;
    internal ITenantExploreDbContextFactory TenantFactory => _tenantFactory
        ?? throw new InvalidOperationException("Fixture not initialized. Call InitializeAsync first.");
    private readonly IReadOnlyDictionary<PrimaryDatabaseRole, (string Username, string Password)> _nativeQueueLogins;
    public PostgresNativeQueueEnrollment NativeQueueEnrollment { get; }

    public PostgreSqlContainerFixture() : this(IdentityDatabaseTopology.Colocated)
    {
    }

    protected PostgreSqlContainerFixture(
        IdentityDatabaseTopology identityTopology, bool distinctMigrator = false, string? globalLoginSuffix = null)
    {
        if (!Enum.IsDefined(identityTopology))
            throw new ArgumentOutOfRangeException(nameof(identityTopology));
        _identityTopology = identityTopology;
        string suffix = Guid.CreateVersion7().ToString("N");
        var purposes = new[]
        {
            PrimaryDatabaseRole.Global, PrimaryDatabaseRole.Runtime,
            PrimaryDatabaseRole.EmailPolicyInstanceMutation, PrimaryDatabaseRole.EmailPolicyTenantMutation,
            PrimaryDatabaseRole.InstanceKeyRead, PrimaryDatabaseRole.InstanceKeyWrite,
            PrimaryDatabaseRole.InstanceKeyIssuance, PrimaryDatabaseRole.PlatformKeyReport,
            PrimaryDatabaseRole.LocalIdentityWriter, PrimaryDatabaseRole.TenantRetirement,
            PrimaryDatabaseRole.EventTagMutation,
            PrimaryDatabaseRole.AtprotoSignIn,
            PrimaryDatabaseRole.AtprotoEnrollment,
            PrimaryDatabaseRole.ConfiguredSetup
        }.ToList();
        if (distinctMigrator) purposes.Add(PrimaryDatabaseRole.Migrator);
        _nativeQueueLogins = purposes.ToDictionary(role => role, role => (
            Username: $"queue_{(int)role}_{suffix}" + (role == PrimaryDatabaseRole.Global ? globalLoginSuffix : null),
            Password: Convert.ToHexString(RandomNumberGenerator.GetBytes(24))));
        NativeQueueEnrollment = new PostgresNativeQueueEnrollment(
            _nativeQueueLogins.TryGetValue(PrimaryDatabaseRole.Migrator, out var migrator)
                ? migrator.Username : "postgres",
            _nativeQueueLogins[PrimaryDatabaseRole.Global].Username,
            _nativeQueueLogins[PrimaryDatabaseRole.Runtime].Username,
            _nativeQueueLogins[PrimaryDatabaseRole.EmailPolicyInstanceMutation].Username,
            _nativeQueueLogins[PrimaryDatabaseRole.EmailPolicyTenantMutation].Username,
            _nativeQueueLogins[PrimaryDatabaseRole.TenantRetirement].Username)
        {
            IdentityTopology = identityTopology,
            EventTagMutationLogin = _nativeQueueLogins[PrimaryDatabaseRole.EventTagMutation].Username,
            AtprotoSignInLogin = _nativeQueueLogins[PrimaryDatabaseRole.AtprotoSignIn].Username,
            AtprotoEnrollmentLogin = _nativeQueueLogins[PrimaryDatabaseRole.AtprotoEnrollment].Username,
            ConfiguredSetupLogin = _nativeQueueLogins[PrimaryDatabaseRole.ConfiguredSetup].Username
        };
        _constructorReturnedAtUtc = DateTime.UtcNow;
    }

    /// <summary>
    /// Connection string for the running PostgreSQL container.
    /// </summary>
    public string ConnectionString => _runtimeConnectionString ?? Container.GetConnectionString();

    private PostgreSqlContainer Container => _container
        ?? throw new InvalidOperationException("postgresql_fixture_not_started");

    public Task InitializeAsync()
    {
        lock (_initializationLock)
            return _initialization ??= InitializeCoreAsync();
    }

    /// <summary>
    /// Activates the API host's declared writer profile; independent installer tests retain a fresh profile.
    /// </summary>
    internal Task PrepareLocalIdentityWriterAsync()
    {
        lock (_initializationLock)
            return _localIdentityWriterPreparation ??= PrepareLocalIdentityWriterCoreAsync();
    }

    private async Task PrepareLocalIdentityWriterCoreAsync()
    {
        await InitializeAsync();
        await using var migrator = CreateMigratorContext();
        var enrollment = new PostgresLocalIdentityWriterEnrollment(
            NativeQueueEnrollment.MigratorLogin,
            NativeQueueEnrollment.RuntimeLogin,
            _nativeQueueLogins[PrimaryDatabaseRole.LocalIdentityWriter].Username,
            NativeQueueEnrollment.GlobalLogin);
        await PostgresLocalIdentityWriterPermissions.ApplyAsync(migrator, enrollment,
            _identityTopology, LocalIdentityWriterInventory.Store.Application);
    }

    private async Task InitializeCoreAsync()
    {
        _assurance = await AssuranceOwnershipContext.ValidateAssuranceContextAsync(
            Environment.GetEnvironmentVariable("ISLAMU_TEST_RUN_ID"),
            Environment.GetEnvironmentVariable("ISLAMU_TEST_ROOT"), Path.GetTempPath(),
            Environment.GetEnvironmentVariable("DOCKER_HOST"));
        if (_assurance is not null)
            _intendedContainerName = $"islamu-assurance-postgres-{_assurance.Owner}-{_fixtureNonce}";
        RecordStage(AssuranceStage.ConstructorReturned);
        RecordStage(AssuranceStage.InitializationEntered);
        RecordStage(AssuranceStage.CreationEntered);
        var builder = new PostgreSqlBuilder(PostgreSqlTestImage.Reference)
            .WithDatabase("explore_db_test")
            .WithUsername("postgres")
            .WithPassword(Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
        if (_assurance is { } owner)
            builder = builder.WithDockerEndpoint(owner.DockerEndpoint)
                .WithName(_intendedContainerName!)
                .WithLabel(OwnerLabel, owner.Owner).WithLabel(ResourceLabel, "postgres")
                .WithLabel(FixtureLabel, _fixtureNonce).WithImagePullPolicy(PullPolicy.Never);
        builder = builder.ApplyBoundedResourcePolicy(
            ContainerServiceRole.PostgreSql,
            hasAssuranceOwner: _assurance is not null,
            hasExplicitContainerName: !string.IsNullOrWhiteSpace(_intendedContainerName));
        _container = builder.Build();
        await _container.StartAsync();
        RecordStage(AssuranceStage.ContainerStartReturned);
        await ProvisionNativeQueueLoginsAsync();
        RecordStage(AssuranceStage.PurposeLoginsReturned);

        _database = await PostgreSqlTestDatabase.CreateAsync(
            CreateDatabaseOptions(PrimaryDatabaseRole.Migrator), _nativeQueueLogins, _identityTopology);
        _tenantFactory = new TenantExploreDbContextFactory(GetNativeQueueOptions(PrimaryDatabaseRole.Runtime));
        RecordStage(AssuranceStage.ContractsReturned);
        RecordStage(AssuranceStage.ResetReady);
    }

    internal enum AssuranceStage
    {
        ConstructorReturned, InitializationEntered, CreationEntered, ContainerStartReturned,
        PurposeLoginsReturned, MigrationsReturned, ContractsReturned, ResetReady,
        DisposalEntered, StopReturned, ContainerDisposalReturned,
        SettlementEntered, SharedSeedReturned, RetainedMirrorReturned, PurposeEnrollmentReturned,
        OrdinaryBoundariesReturned, ReplayEntered, ReplayReturned, ReplayRepeatReturned,
        ExpectedFaultAsserted, CommittedStateAsserted, SettlementAssertionsReturned,
        ForgedTupleEntered, ForgedTupleRefusalAsserted, ForgedTupleStateAsserted,
        ProtectedWorkEntered, ProtectedWorkRefusalAsserted, ProtectedWorkStateAsserted
    }

    /// <summary>Persists only a closed source-stage observation, never a test result or creation acknowledgement.</summary>
    internal void RecordStage(AssuranceStage stage, bool? injectFailure = null)
    {
        if (!Enum.IsDefined(stage)) throw new InvalidOperationException("test_resource_witness_invalid");
        if (_assurance is not { } owner) return;
        if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("test_resource_witness_invalid");
        int sequence = Interlocked.Increment(ref _stageSequence);
        string file = $"postgres-{_fixtureNonce}-{sequence:D3}-{stage}.json";
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            owner = owner.Owner,
            fixtureNonce = _fixtureNonce,
            writerPid = Environment.ProcessId,
            constructedAtUtc = _constructedAtUtc,
            constructorReturnedAtUtc = _constructorReturnedAtUtc,
            recordedAtUtc = DateTime.UtcNow,
            sequence,
            stage = stage.ToString(),
            injectFailure,
            resource = "postgres",
            intendedContainerName = _intendedContainerName,
            imageReference = PostgreSqlTestImage.Reference,
            imagePullPolicy = "never",
            dockerEndpointSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner.DockerEndpoint.OriginalString))),
            intendedLabels = new Dictionary<string, string>
            {
                [OwnerLabel] = owner.Owner,
                [ResourceLabel] = "postgres",
                [FixtureLabel] = _fixtureNonce
            }
        });
        FileStream? stream = null;
        var failures = new List<Exception>();
        try
        {
            stream = new FileStream(Path.Combine(owner.Root, file), new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                Options = FileOptions.WriteThrough
            });
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            try { stream?.Dispose(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count != 0) throw new AggregateException("Test resource witness persistence failed.", failures);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        var failures = new List<Exception>();
        try { RecordStage(AssuranceStage.DisposalEntered); }
        catch (Exception failure) { failures.Add(failure); }
        try
        {
            if (!_isolatedSchemas.IsEmpty)
            {
                await using var connection = new NpgsqlConnection(ConnectionString);
                await connection.OpenAsync();
                foreach (var schema in _isolatedSchemas)
                {
                    try
                    {
                        await using var cmd = connection.CreateCommand();
                        cmd.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;";
                        await cmd.ExecuteNonQueryAsync();
                    }
                    catch (DbException)
                    {
                        // Best-effort schema cleanup before container disposal
                    }
                }
            }

            if (!_isolatedDatabases.IsEmpty && _container is not null)
            {
                NpgsqlConnection.ClearAllPools();
                await using var adminConnection = new NpgsqlConnection(_container.GetConnectionString());
                await adminConnection.OpenAsync();
                foreach (var database in _isolatedDatabases)
                {
                    try
                    {
                        await using var cmd = adminConnection.CreateCommand();
                        cmd.CommandText = $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE);";
                        await cmd.ExecuteNonQueryAsync();
                    }
                    catch (DbException)
                    {
                        // Best-effort logical database cleanup before container disposal
                    }
                }
            }
        }
        catch (DbException)
        {
            // Container teardown takes precedence
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            if (_container is { } container)
            {
                try
                {
                    await container.StopAsync();
                    RecordStage(AssuranceStage.StopReturned);
                }
                catch (Exception failure) { failures.Add(failure); }
                try
                {
                    await container.DisposeAsync();
                    RecordStage(AssuranceStage.ContainerDisposalReturned);
                }
                catch (Exception failure) { failures.Add(failure); }
            }
            try { _metadataCache.Dispose(); }
            catch (Exception failure) { failures.Add(failure); }
            GC.SuppressFinalize(this);
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count != 0) throw new AggregateException("PostgreSQL fixture cleanup failed.", failures);
    }

    /// <summary>
    /// Creates a fresh DbContext connected to the test container.
    /// Schema and lookup data are already present from initialization.
    /// </summary>
    public ExploreDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        var context = CreateDbContextInternal(PrimaryDatabaseRole.Runtime, interceptors);
        context.EnableTenantFilterBypass("Persistence integration test system context.");
        return context;
    }

    /// <summary>
    /// Creates a dedicated dynamic PostgreSQL schema (e.g. test_<guid>) to isolate test runs
    /// and prevent concurrency collisions with other test classes.
    /// </summary>
    public async Task<string> CreateIsolatedSchemaAsync(string schemaPrefix = "test_")
    {
        var schemaName = $"{schemaPrefix}{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE SCHEMA IF NOT EXISTS \"{schemaName}\";";
        await command.ExecuteNonQueryAsync();
        _isolatedSchemas.Add(schemaName);
        return schemaName;
    }

    /// <summary>
    /// Drops an isolated schema and all its objects.
    /// </summary>
    public async Task DropIsolatedSchemaAsync(string schemaName)
    {
        if (string.IsNullOrWhiteSpace(schemaName) ||
            schemaName == ApplicationSchema ||
            schemaName == RelationalModelNamespace.DefaultSchema)
        {
            return;
        }

        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP SCHEMA IF EXISTS \"{schemaName}\" CASCADE;";
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Creates an empty, isolated logical database inside the shared PostgreSQL container and returns its admin connection string.
    /// Useful for tests that execute EnsureCreatedAsync or schema-specific MigrateAsync without spawning a dedicated container.
    /// </summary>
    public async Task<string> CreateIsolatedDatabaseAsync(string databasePrefix = "test_")
    {
        string sanitizedPrefix = string.Concat(
            (databasePrefix ?? "test_").Select(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_' ? char.ToLowerInvariant(ch) : '_'));
        string databaseName = $"{sanitizedPrefix}{Guid.NewGuid():N}";
        if (databaseName.Length > 63)
        {
            databaseName = databaseName[..63];
        }

        await using var adminConnection = new NpgsqlConnection(Container.GetConnectionString());
        await adminConnection.OpenAsync();
        await using (var command = adminConnection.CreateCommand())
        {
            command.CommandText = $"CREATE DATABASE \"{databaseName}\";";
            await command.ExecuteNonQueryAsync();
        }

        _isolatedDatabases.Add(databaseName);
        var builder = new NpgsqlConnectionStringBuilder(Container.GetConnectionString())
        {
            Database = databaseName,
        };
        return builder.ConnectionString;
    }

    /// <summary>
    /// Creates a fresh DbContext with dynamic schema-per-run isolation.
    /// Sets search_path to the isolated schema with fallback to the seeded application schema.
    /// </summary>
    public async Task<ExploreDbContext> CreateIsolatedDbContextAsync(
        string? schemaPrefix = "test_",
        params IInterceptor[] interceptors)
    {
        var schema = await CreateIsolatedSchemaAsync(schemaPrefix ?? "test_");
        var searchPathInterceptor = new PostgresSearchPathInterceptor(schema, ApplicationSchema);
        var combinedInterceptors = interceptors.Length > 0
            ? interceptors.Append(searchPathInterceptor).ToArray()
            : [searchPathInterceptor];

        var context = CreateDbContextInternal(PrimaryDatabaseRole.Runtime, combinedInterceptors, schema);
        context.EnableTenantFilterBypass("Persistence integration test isolated schema context.");
        return context;
    }

    /// <summary>
    /// Creates a DbContext configured to use a specific schema and search path.
    /// </summary>
    public ExploreDbContext CreateDbContextForSchema(
        string schema,
        params IInterceptor[] interceptors)
    {
        var searchPathInterceptor = new PostgresSearchPathInterceptor(schema, ApplicationSchema);
        var combinedInterceptors = interceptors.Length > 0
            ? interceptors.Append(searchPathInterceptor).ToArray()
            : [searchPathInterceptor];

        var context = CreateDbContextInternal(PrimaryDatabaseRole.Runtime, combinedInterceptors, schema);
        context.EnableTenantFilterBypass("Persistence integration test explicit schema context.");
        return context;
    }

    /// <summary>
    /// Creates a DbContext with tenant filters enforced. Use for tenant-isolation tests.
    /// </summary>
    public ExploreDbContext CreateTenantFilteredDbContext(
        ITenantContext? tenantContext = null,
        params IInterceptor[] interceptors)
    {
        var context = CreateDbContextInternal(PrimaryDatabaseRole.Runtime, interceptors);
        context.TenantContext = tenantContext;
        return context;
    }

    /// <summary>
    /// Resets the database to a clean state, preserving schema and lookup data.
    /// Call at the start of tests that need deterministic state.
    /// </summary>
    public Task ResetAsync() => (_database
        ?? throw new InvalidOperationException("Fixture not initialized. Call InitializeAsync first.")).RestoreAsync();

    /// <summary>Stable declared purpose accounts; test-specific grants never extend this enrollment.</summary>
    public PrimaryDatabaseConnectionOptions GetNativeQueueOptions(PrimaryDatabaseRole role, string? schema = null)
    {
        PrimaryDatabaseConnectionOptions options = CreateDatabaseOptions(role, schema);
        if (role == PrimaryDatabaseRole.Migrator)
            return options;
        if (!_nativeQueueLogins.TryGetValue(role, out var login))
            throw new ArgumentOutOfRangeException(nameof(role), role, null);
        return options with { Username = login.Username, Password = login.Password };
    }

    /// <summary>Scenario setup uses the migrator login and the production session interceptor.</summary>
    public ExploreDbContext CreateMigratorContext(ITenantContext? tenantContext = null)
    {
        var context = CreateDbContextInternal(PrimaryDatabaseRole.Migrator, [PostgresTenantSessionInterceptor.Instance]);
        context.TenantContext = tenantContext;
        context.BindTenantLease();
        return context;
    }

    /// <summary>Uses the actual enrolled Runtime login and enforced original tenant, without test bypass.</summary>
    public ExploreDbContext CreateEnrolledTenantDbContext(
        ITenantContext tenantContext, params IInterceptor[] interceptors)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        if (tenantContext.TenantId == Guid.Empty)
            throw new ArgumentException("An enrolled Runtime owner requires its exact tenant.", nameof(tenantContext));
        return CreateEnrolledRuntimeDbContext(tenantContext, interceptors);
    }

    /// <summary>Uses the actual Runtime account with an explicitly absent tenant for subject/instance work.</summary>
    public ExploreDbContext CreateEnrolledTenantlessDbContext(params IInterceptor[] interceptors) =>
        CreateEnrolledRuntimeDbContext(null, interceptors);

    private ExploreDbContext CreateEnrolledRuntimeDbContext(ITenantContext? tenantContext, IInterceptor[] interceptors)
    {
        var builder = TestDbContextOptions.Create<ExploreDbContext>().UseMemoryCache(_metadataCache);
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder,
            GetNativeQueueOptions(PrimaryDatabaseRole.Runtime));
        builder.AddInterceptors(PostgresTenantSessionInterceptor.RuntimeInstance);
        builder.AddInterceptors(interceptors);
        return new ExploreDbContext(builder.Options) { TenantContext = tenantContext };
    }

    private Task ProvisionNativeQueueLoginsAsync() =>
        PostgresTestRoleBootstrap.ProvisionAsync(Container.GetConnectionString(), NativeQueueEnrollment, _nativeQueueLogins);

    private ExploreDbContext CreateDbContextInternal(
        PrimaryDatabaseRole role = PrimaryDatabaseRole.Runtime,
        IReadOnlyList<IInterceptor>? interceptors = null,
        string? schema = null)
    {
        // Provider/schema and interceptor variants belong to this fixture, not EF's process-wide cache.
        var optionsBuilder = TestDbContextOptions.Create<ExploreDbContext>()
            .UseMemoryCache(_metadataCache);
        PrimaryDatabaseConnectionResult database = PrimaryDatabaseProviderComposition.ConfigureApplication(
            optionsBuilder,
            CreateDatabaseOptions(role, schema));
        // Match migration seeding. Each guarded statement gets its own batch in the same SaveChanges transaction.
        if (role == PrimaryDatabaseRole.Migrator)
            new NpgsqlDbContextOptionsBuilder(optionsBuilder).MaxBatchSize(1);
        optionsBuilder.ConfigureWarnings(warnings =>
        {
            warnings.Ignore(RelationalEventId.PendingModelChangesWarning);
        });
        if (interceptors is { Count: > 0 })
        {
            optionsBuilder.AddInterceptors(interceptors);
        }
        if (role == PrimaryDatabaseRole.Runtime && schema is null)
        {
            _runtimeConnectionString = database.ConnectionString;
        }

        return new ExploreDbContext(optionsBuilder.Options);
    }

    private PrimaryDatabaseConnectionOptions CreateDatabaseOptions(
        PrimaryDatabaseRole role,
        string? schema = null)
    {
        var container = new NpgsqlConnectionStringBuilder(Container.GetConnectionString());
        bool declaredMigrator = _nativeQueueLogins.TryGetValue(PrimaryDatabaseRole.Migrator, out var migrator);
        return new PrimaryDatabaseConnectionOptions
        {
            Role = role,
            Provider = PrimaryDatabaseProvider.PostgreSql,
            Host = container.Host,
            Port = container.Port,
            Database = container.Database,
            Schema = schema ?? RelationalModelNamespace.DefaultSchema,
            Username = declaredMigrator ? migrator.Username : container.Username,
            Password = declaredMigrator ? migrator.Password : container.Password,
            TlsMode = PrimaryDatabaseTlsMode.Disabled,
        };
    }

    /// <summary>
    /// Application schema shared by migration and reset.
    /// </summary>
    private string ApplicationSchema => GetApplicationSchema(ConnectionString);

    private static string GetApplicationSchema(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString).SearchPath?
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
        ?? RelationalModelNamespace.DefaultSchema;

}

/// <summary>
/// EF Core connection interceptor that sets PostgreSQL search_path on each connection open for dynamic schema isolation.
/// </summary>
public sealed class PostgresSearchPathInterceptor(string schema, string? fallbackSchema = null) : DbConnectionInterceptor
{
    private readonly string _fallbackSchema = fallbackSchema ?? RelationalModelNamespace.DefaultSchema;

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SET search_path TO \"{schema}\", \"{_fallbackSchema}\", public;";
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SET search_path TO \"{schema}\", \"{_fallbackSchema}\", public;";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
