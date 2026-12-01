using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Domain;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Event.Persistence.IntegrationTests.Migrations;

public sealed class SqliteApplicationInitialLifecycleTests
{
    [Test]
    public async Task GeneratedInitial_AppliesRollsBackAndReapplies()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"application-initial-lifecycle-{Guid.CreateVersion7():N}.db");
        try
        {
            await AssertLifecycleAsync(new PrimaryDatabaseConnectionOptions
            {
                Role = PrimaryDatabaseRole.Migrator,
                Provider = PrimaryDatabaseProvider.Sqlite,
                Database = path
            });
            await AssertDataProtectionLifecycleAsync(new PrimaryDatabaseConnectionOptions
            {
                Role = PrimaryDatabaseRole.Migrator,
                Provider = PrimaryDatabaseProvider.Sqlite,
                Database = path
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    internal static async Task AssertLifecycleAsync(
        PrimaryDatabaseConnectionOptions databaseOptions)
    {
        var options = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(options, databaseOptions);
        await using var context = new ExploreDbContext(options.Options);
        IMigrator migrator = context.GetService<IMigrator>();
        string[] migrations = context.Database.GetMigrations().ToArray();
        await Assert.That(migrations).HasSingleItem();
        string initialMigration = migrations.Single();
        await Assert.That(initialMigration).EndsWith("_Init");

        await migrator.MigrateAsync(initialMigration);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync())
            .IsEquivalentTo(migrations, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(await context.Database.CanConnectAsync()).IsTrue();

        // Applying the full catalog again must leave the sole Init history entry unchanged.
        await migrator.MigrateAsync();
        await Assert.That(await context.Database.GetAppliedMigrationsAsync())
            .IsEquivalentTo(migrations, TUnit.Assertions.Enums.CollectionOrdering.Matching);

        await EventLocationContractionAssertions.AssertStoreAsync(context, databaseOptions);

        await migrator.MigrateAsync(Migration.InitialDatabase);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();

        // Schema-less providers share the fixed table prefix, so exercise the external catalogue while application tables are absent.
        await AssertExternalIdentityLifecycleAsync(databaseOptions);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();

        await migrator.MigrateAsync();
        await Assert.That(await context.Database.GetAppliedMigrationsAsync())
            .IsEquivalentTo(migrations, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(await context.Database.CanConnectAsync()).IsTrue();
        await EventLocationContractionAssertions.AssertStoreAsync(context, databaseOptions);
    }

    private static async Task AssertExternalIdentityLifecycleAsync(
        PrimaryDatabaseConnectionOptions databaseOptions)
    {
        var options = TestDbContextOptions.Create<ExternalIdentityDbContext>();
        IdentityDatabaseProviderComposition.Configure(options, new ExternalIdentityDatabaseDescriptor(
            databaseOptions.Provider,
            PrimaryDatabaseConfiguration.BuildConnectionString(databaseOptions).ConnectionString,
            IdentityDatabaseConfiguration.DefaultSchema,
            databaseOptions.ServerVersion,
            databaseOptions.ServerFlavor));
        await using var context = new ExternalIdentityDbContext(options.Options);
        IMigrator migrator = context.GetService<IMigrator>();
        string[] migrations = context.Database.GetMigrations().ToArray();
        await Assert.That(migrations).IsNotEmpty();
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();

        Exception? primaryFailure = null;
        try
        {
            for (int applyPass = 0; applyPass < 2; applyPass++)
            {
                await migrator.MigrateAsync();
                await Assert.That(await context.Database.GetAppliedMigrationsAsync())
                    .IsEquivalentTo(migrations, TUnit.Assertions.Enums.CollectionOrdering.Matching);
                var eligibility = await context.Set<LocalIdentityEligibility>()
                    .AsNoTracking()
                    .Select(row => new
                    {
                        row.Id,
                        row.LocalSubjectId,
                        row.CurrentOperationId,
                        row.PersonalActorId,
                        row.ExternalLoginId,
                        row.State,
                        row.Generation,
                        row.CreatedAt,
                        row.UpdatedAt,
                        row.LockoutUntilUtc
                    })
                    .ToArrayAsync();
                await Assert.That(eligibility.Length).IsEqualTo(0);

                if (applyPass == 0)
                {
                    await migrator.MigrateAsync(Migration.InitialDatabase);
                    await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();
                }
            }
        }
        catch (Exception failure)
        {
            primaryFailure = failure;
            throw;
        }
        finally
        {
            try
            {
                await migrator.MigrateAsync(Migration.InitialDatabase);
                await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();
            }
            catch (Exception cleanupFailure) when (primaryFailure is not null)
            {
                throw new AggregateException(
                    "External identity migration lifecycle and cleanup both failed.",
                    primaryFailure,
                    cleanupFailure);
            }
        }
    }

    internal static async Task AssertDataProtectionLifecycleAsync(
        PrimaryDatabaseConnectionOptions databaseOptions)
    {
        var options = TestDbContextOptions.Create<DataProtectionKeyContext>();
        PrimaryDatabaseProviderComposition.ConfigureDataProtection(options, databaseOptions);
        await using var context = new DataProtectionKeyContext(options.Options);
        IMigrator migrator = context.GetService<IMigrator>();
        string migration = context.Database.GetMigrations().Single();

        await migrator.MigrateAsync(migration);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync())
            .IsEquivalentTo([migration]);

        await migrator.MigrateAsync(Migration.InitialDatabase);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();

        await migrator.MigrateAsync(migration);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync())
            .IsEquivalentTo([migration]);
    }
}

[ClassDataSource<AdmissionAuthorityProviderFixture>(Shared = SharedType.PerClass)]
[NotInParallel("ApplicationInitialLifecycle")]
public sealed class SqlServerApplicationInitialLifecycleTests(
    AdmissionAuthorityProviderFixture fixture)
{
    [Test]
    [Arguments(PrimaryDatabaseProvider.SqlServer)]
    [Arguments(PrimaryDatabaseProvider.MariaDb)]
    [Arguments(PrimaryDatabaseProvider.MySql)]
    public async Task GeneratedInitial_AppliesRollsBackAndReapplies(
        PrimaryDatabaseProvider provider)
    {
        PrimaryDatabaseConnectionOptions source =
            await fixture.CreateOptionsAsync(provider);
        var options = new PrimaryDatabaseConnectionOptions
        {
            Role = PrimaryDatabaseRole.Migrator,
            Provider = source.Provider,
            Host = source.Host,
            Port = source.Port,
            Database = source.Database,
            Schema = source.Schema,
            Username = source.Username,
            Password = source.Password,
            TlsMode = source.TlsMode,
            TrustServerCertificate = source.TrustServerCertificate,
            ServerFlavor = source.ServerFlavor,
            ServerVersion = source.ServerVersion
        };
        await SqliteApplicationInitialLifecycleTests.AssertLifecycleAsync(options);
        await SqliteApplicationInitialLifecycleTests.AssertDataProtectionLifecycleAsync(options);
    }
}
