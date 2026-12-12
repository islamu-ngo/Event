using Explore.Persistence;
using Explore.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Event.Testing.Persistence;

/// <summary>
/// One test's own clone of the <see cref="TestDatabaseTemplate"/>, composed by the production persistence root.
/// Contexts come only from the production tenant and global factories, so tenant leases, query filters and
/// security-source gates behave as they do in production.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    /// <summary>The fixed instant every clone's clock starts at; tests move it with <see cref="Time"/>.</summary>
    public static readonly DateTimeOffset ClockStart = new(2026, 1, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly string _path;
    private readonly ServiceProvider _services;

    internal TestDatabase(string path)
    {
        _path = path;
        Time = new FakeTimeProvider(ClockStart);
        Configuration = TestPersistenceComposition.Configuration(path);
        _services = TestPersistenceComposition.Compose(Configuration, Time);
    }

    /// <summary>The clone's SQLite file path, for fixtures composing production persistence over the same database.</summary>
    public string DatabasePath => _path;

    /// <summary>The in-memory persistence configuration pointing at this clone's SQLite database.</summary>
    public IConfiguration Configuration { get; }

    /// <summary>The clock every production service in <see cref="Services"/> reads. It moves only when the test advances it.</summary>
    public FakeTimeProvider Time { get; }

    /// <summary>The production persistence composition for this clone.</summary>
    public IServiceProvider Services => _services;

    /// <summary>A Runtime context leased to exactly <paramref name="tenantId"/>, from the production tenant factory.</summary>
    public Task<ExploreDbContext> CreateTenantContextAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
        _services.GetRequiredService<ITenantExploreDbContextFactory>().CreateDbContextAsync(tenantId, cancellationToken);

    /// <summary>Isolates fault injection in a separate Runtime pool so it cannot affect another lease.</summary>
    public ExploreDbContext CreateTenantContext(Guid tenantId, params IInterceptor[] interceptors) =>
        new TenantExploreDbContextFactory(PrimaryDatabaseConfiguration.BindRuntime(Configuration),
            poolSize: 1, interceptors: interceptors).CreateDbContext(tenantId);

    public ExploreDbContext CreateTenantContext<TStrategyFactory>(Guid tenantId, params IInterceptor[] interceptors)
        where TStrategyFactory : class, IExecutionStrategyFactory =>
        TenantExploreDbContextFactory.WithExecutionStrategy<TStrategyFactory>(
            PrimaryDatabaseConfiguration.BindRuntime(Configuration), interceptors).CreateDbContext(tenantId);

    /// <summary>An identity-free context from the production global factory.</summary>
    public Task<ExploreDbContext> CreateGlobalContextAsync(CancellationToken cancellationToken = default) =>
        _services.GetRequiredService<IGlobalExploreDbContextFactory>().CreateDbContextAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        // Pooled connections keep the clone's file handles open after their contexts are disposed.
        SqliteConnection.ClearAllPools();
        foreach (string file in (string[])[_path, _path + "-wal", _path + "-shm"])
            File.Delete(file);
    }
}
