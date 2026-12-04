using Explore.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TUnit.Core.Interfaces;

namespace Event.Api.IntegrationTests.Fixtures;

public sealed class OrganizerPaymentPolicyDatabase : IAsyncInitializer, IAsyncDisposable
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = $"organizer-policy-{Guid.NewGuid():N}",
        Mode = SqliteOpenMode.Memory,
        Cache = SqliteCacheMode.Shared,
        Pooling = false
    }.ToString();
    private SqliteConnection? _keepAlive;

    public async Task InitializeAsync()
    {
        _keepAlive = new SqliteConnection(_connectionString);
        await _keepAlive.OpenAsync();
        await using var seed = CreateReadContext();
        seed.EnableTenantFilterBypass("Seed the instance paid policy for organizer handler scenarios.");
        await seed.Database.EnsureCreatedAsync();
        await TicketingHttpSeed.SetInstancePaymentsAsync(seed, enabled: true);
    }

    internal ExploreDbContext CreateReadContext()
    {
        var options = new DbContextOptionsBuilder<ExploreDbContext>()
            .UseSqlite(_connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        var context = new ExploreDbContext(options);
        context.BindTenantLease();
        return context;
    }

    public ValueTask DisposeAsync() => _keepAlive?.DisposeAsync() ?? ValueTask.CompletedTask;
}
