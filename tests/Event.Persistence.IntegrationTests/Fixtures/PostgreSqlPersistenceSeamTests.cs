using Explore.Persistence.Database;
using Explore.Persistence.Schema;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Fixtures;

[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerClass)]
public sealed class PostgreSqlPersistenceSeamTests(PostgreSqlContainerFixture fixture)
{
    [Test]
    public async Task ResetPreservesDistinctLoginsAndProductionSettingsReadiness()
    {
        var globalOptions = fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global);
        var runtimeOptions = fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime);
        var globalFactory = new GlobalExploreDbContextFactory(globalOptions, poolSize: 1);
        var runtimeConnectionString = new NpgsqlConnectionStringBuilder(
            PrimaryDatabaseConfiguration.BuildConnectionString(runtimeOptions).ConnectionString)
        {
            Pooling = false,
        };

        await fixture.ResetAsync();

        await using var runtime = new NpgsqlConnection(runtimeConnectionString.ConnectionString);
        await runtime.OpenAsync();
        await using var runtimeLogin = new NpgsqlCommand("SELECT session_user::text", runtime);
        await Assert.That(await runtimeLogin.ExecuteScalarAsync() as string).IsEqualTo(runtimeOptions.Username);

        await using var global = await globalFactory.CreateDbContextAsync();
        await global.Database.OpenConnectionAsync();
        var globalLogin = await global.Database.SqlQueryRaw<string>("SELECT session_user::text AS \"Value\"").SingleAsync();
        await Assert.That(globalLogin).IsEqualTo(globalOptions.Username);
        await Assert.That(globalLogin).IsNotEqualTo(runtimeOptions.Username);

        // The real readiness gate checks grants, RLS policies and the installed completion contract.
        await PostgresSetupLiveStoragePermissions.RequireTrustedSettingsCurrentAsync(global, fixture.NativeQueueEnrollment);
    }
}
