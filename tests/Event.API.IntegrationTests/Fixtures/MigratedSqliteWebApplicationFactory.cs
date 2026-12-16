using Event.Testing.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Event.Api.IntegrationTests.Fixtures;

/// <summary>One migrated SQLite clone per host, with the application's original context factories.</summary>
public abstract class MigratedSqliteWebApplicationFactory : WebApplicationFactory<Program>
{
    private TestDatabase? _database;

    protected TestDatabase Database => _database ?? throw new InvalidOperationException("The test host has no database.");
    protected virtual string EnvironmentName => "Testing";

    protected async Task InitializeDatabaseAsync() =>
        _database ??= await PersistenceTestDatabases.CloneAsync().ConfigureAwait(false);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // WebApplicationFactory configures the host synchronously, before any scoped service exists.
        InitializeDatabaseAsync().GetAwaiter().GetResult();
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("PrivacyErasure:Authority:Topology", "CoLocated");
        builder.UseSetting("Database:Database", Database.DatabasePath);
        builder.UseSetting("Database:Runtime:Database", Database.DatabasePath);
        builder.UseSetting("Database:Global:Database", Database.DatabasePath);
    }

    protected override void Dispose(bool disposing)
    {
        try { base.Dispose(disposing); }
        finally
        {
            if (disposing)
                ReleaseDatabaseAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally
        {
            await ReleaseDatabaseAsync();
            GC.SuppressFinalize(this);
        }
    }

    private ValueTask ReleaseDatabaseAsync() =>
        Interlocked.Exchange(ref _database, null)?.DisposeAsync() ?? ValueTask.CompletedTask;
}
