using System.Security.Cryptography;
using Explore.Application.Contracts.Infrastructure;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Schema;
using Explore.Persistence.Seed;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Testcontainers.PostgreSql;
using TUnit.Core.Interfaces;

namespace Event.Persistence.IntegrationTests.Fixtures;

/// <summary>
/// Lightweight container fixture scoped to projection integration tests. It does not rely on
/// migration files, constructs schema directly from the current model via
/// <see cref="DatabaseFacade.EnsureCreatedAsync"/>, and repairs expected lookup rows before use.
/// </summary>
public class ProjectionTestContainerFixture : IAsyncInitializer, IAsyncDisposable
{
    private readonly PostgreSqlContainer _container;

    public ProjectionTestContainerFixture()
    {
        _container = new PostgreSqlBuilder(global::Event.Testing.Persistence.PostgreSqlTestImage.Reference)
            .WithDatabase("explore_db_projection")
            .WithUsername("postgres")
            .WithPassword(Convert.ToHexString(RandomNumberGenerator.GetBytes(24)))
            .ApplyBoundedResourcePolicy(Event.Testing.ContainerServiceRole.PostgreSql)
            .Build();
    }

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var context = CreateDbContextInternal(PrimaryDatabaseRole.Migrator);
        context.BindTenantLease();
        await context.Database.EnsureCreatedAsync();
        await PostgresDiscoveryDisclosureContract.ApplyAsync(context);
        await LookupTableSeeder.SeedAsync(context);
    }

    public async ValueTask DisposeAsync()
    {
        await _container.StopAsync();
        await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public ExploreDbContext CreateDbContext()
    {
        var context = CreateDbContextInternal();
        context.EnableTenantFilterBypass("Projection integration test system context.");
        context.BindTenantLease();
        return context;
    }

    public ExploreDbContext CreateDbContext(ITenantContext tenantContext)
    {
        var context = CreateDbContextInternal();
        context.TenantContext = tenantContext;
        context.BindTenantLease();
        return context;
    }

    private ExploreDbContext CreateDbContextInternal(PrimaryDatabaseRole role = PrimaryDatabaseRole.Runtime)
    {
        var connection = new NpgsqlConnectionStringBuilder(_container.GetConnectionString());
        var database = new PrimaryDatabaseConnectionOptions
        {
            Role = role,
            Provider = PrimaryDatabaseProvider.PostgreSql,
            Host = connection.Host,
            Port = connection.Port,
            Database = connection.Database,
            Schema = RelationalModelNamespace.DefaultSchema,
            Username = connection.Username,
            Password = connection.Password,
            TlsMode = PrimaryDatabaseTlsMode.Disabled,
        };
        var builder = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, database);
        return new ExploreDbContext(builder.Options);
    }
}
