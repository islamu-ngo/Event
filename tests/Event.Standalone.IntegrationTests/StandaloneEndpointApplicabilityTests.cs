using Event.Testing.Persistence;
using Event.Standalone.IntegrationTests.Fixtures;
using Explore.Persistence;
using Explore.ServiceDefaults.Diagnostics;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Standalone.IntegrationTests;

public sealed class StandaloneEndpointApplicabilityTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task CompiledCombinedInventoryRetainsApiAndBrowserBoundaries()
    {
        await using var clone = await DatabaseTemplate.CloneAsync();
        await using var factory = new StandaloneWebApplicationFactory(clone);
        using HttpClient client = factory.CreateClient();
        IReadOnlyList<EndpointSecurityDescription> endpoints = EndpointSecurityInventory.Capture(
            factory.Services.GetServices<EndpointDataSource>());

        await Assert.That(endpoints.Count).IsGreaterThan(0);
        await Assert.That(endpoints.Any(endpoint => endpoint.ControllerType?.StartsWith("Explore.API.",
            StringComparison.Ordinal) == true)).IsTrue();
        await Assert.That(endpoints.Any(endpoint => endpoint.RoutePattern?.TrimStart('/').StartsWith("bff/",
            StringComparison.OrdinalIgnoreCase) == true)).IsTrue();
        await Assert.That(endpoints.Any(endpoint => endpoint.RoutePattern?.Contains("_blazor",
            StringComparison.OrdinalIgnoreCase) == true)).IsTrue();
        await Assert.That(endpoints.Any(endpoint => endpoint.ExcludedFromApiDescription)).IsTrue();
    }

    [Test]
    public async Task CombinedHostUsesPersistedSqliteWithProductionMigrationHistory()
    {
        await using var clone = await DatabaseTemplate.CloneAsync();
        await using var factory = new StandaloneWebApplicationFactory(clone);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ExploreDbContext>();

        await Assert.That(database.Database.IsSqlite()).IsTrue();
        var settings = new SqliteConnectionStringBuilder(database.Database.GetDbConnection().ConnectionString);
        await Assert.That(File.Exists(settings.DataSource)).IsTrue();
        await Assert.That(settings.DataSource).IsEqualTo(clone.DatabasePath);
        await Assert.That((await database.Database.GetAppliedMigrationsAsync()).ToArray()).IsNotEmpty();
        await Assert.That(await database.Database.GetPendingMigrationsAsync()).IsEmpty();
    }
}
