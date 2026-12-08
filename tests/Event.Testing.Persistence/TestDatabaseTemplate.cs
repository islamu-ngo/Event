using Explore.Persistence.Database;
using Explore.Persistence.Schema;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using IConfiguration = Microsoft.Extensions.Configuration.IConfiguration;
using IAsyncInitializer = TUnit.Core.Interfaces.IAsyncInitializer;

namespace Event.Testing.Persistence;

/// <summary>
/// A SQLite database provisioned once per test session by the production migrator: migrations, provider
/// contracts, data-protection keys, the privacy-erasure authority and seed data, exactly as the migration
/// service, the Standalone host and API startup run them. Tests never write to it; each takes a clone.
/// </summary>
/// <remarks>
/// Share it with <c>[ClassDataSource&lt;TestDatabaseTemplate&gt;(Shared = SharedType.PerTestSession)]</c>;
/// TUnit initializes it once and disposes it after its last consumer.
/// </remarks>
public sealed class TestDatabaseTemplate : IAsyncInitializer, IAsyncDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "event-test-databases", Guid.CreateVersion7().ToString("N"));
    private readonly SemaphoreSlim _cloneGate = new(1, 1);
    private string? _templatePath;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        string templatePath = Path.Combine(_directory, "template.db");
        IConfiguration configuration = TestPersistenceComposition.Configuration(templatePath);

        await ExploreDatabaseMigrator.MigrateAndSeedAsync(
            TestPersistenceComposition.HostEnvironment(),
            configuration,
            PrimaryDatabaseConfiguration.BindMigrator(configuration),
            NullLogger.Instance,
            seedDevelopmentData: false);

        // The migrator's pooled connections would otherwise keep the template open for the whole session.
        SqliteConnection.ClearAllPools();
        await using (var checkpoint = new SqliteConnection(UnpooledConnectionString(templatePath)))
        {
            await checkpoint.OpenAsync();
            await using var command = checkpoint.CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await command.ExecuteNonQueryAsync();
        }
        _templatePath = templatePath;
    }

    /// <summary>
    /// Copies the template into a new file the caller owns. The SQLite online backup API copies a consistent
    /// snapshot even in WAL mode, where a raw file copy can miss committed pages still in the <c>-wal</c> file.
    /// Cloning is serialized across callers so concurrent unpooled WAL opens/closes never race on <c>-shm</c>
    /// recovery (<c>SQLITE_BUSY_RECOVERY</c>, error 261).
    /// </summary>
    public async Task<TestDatabase> CloneAsync(CancellationToken cancellationToken = default)
    {
        string templatePath = _templatePath
            ?? throw new InvalidOperationException("The test database template is used before TUnit initialized it.");
        string clonePath = Path.Combine(_directory, $"{Guid.CreateVersion7():N}.db");

        await _cloneGate.WaitAsync(cancellationToken);
        try
        {
            await using var template = new SqliteConnection(UnpooledConnectionString(templatePath));
            await using var clone = new SqliteConnection(UnpooledConnectionString(clonePath));
            await template.OpenAsync(cancellationToken);
            await clone.OpenAsync(cancellationToken);
            template.BackupDatabase(clone);
        }
        finally
        {
            _cloneGate.Release();
        }

        return new TestDatabase(clonePath);
    }

    public ValueTask DisposeAsync()
    {
        _cloneGate.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
        return ValueTask.CompletedTask;
    }

    private static string UnpooledConnectionString(string path) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
}
