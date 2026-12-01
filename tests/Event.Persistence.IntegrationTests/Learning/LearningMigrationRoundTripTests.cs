using System.Data.Common;
using Explore.Domain.Learning;
using Explore.Persistence;
using Explore.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Event.Persistence.IntegrationTests.Learning;

[Category("LearningProvider")]
public sealed class LearningMigrationRoundTripTests
{
    private static readonly (Type Entity, string[] UniqueKey)[] LearningStorage =
    [
        (typeof(TenantLearningSpace), [nameof(TenantLearningSpace.TenantId)]),
        (typeof(UserLearningState), [nameof(UserLearningState.TenantId), nameof(UserLearningState.UserId)]),
        (typeof(LearningTourProgress), [nameof(LearningTourProgress.TenantId), nameof(LearningTourProgress.UserLearningStateId),
            nameof(LearningTourProgress.Family), nameof(LearningTourProgress.MaterialVersion)]),
        (typeof(LearningTourStepProgress), [nameof(LearningTourStepProgress.TenantId), nameof(LearningTourStepProgress.TourProgressId),
            nameof(LearningTourStepProgress.StepKey), nameof(LearningTourStepProgress.StepVersion)]),
        (typeof(LearningPracticeState), [nameof(LearningPracticeState.TenantId), nameof(LearningPracticeState.UserLearningStateId),
            nameof(LearningPracticeState.ContextKey), nameof(LearningPracticeState.RecipeKey)]),
        (typeof(LearningRequirementAcknowledgement),
            [nameof(LearningRequirementAcknowledgement.TenantId), nameof(LearningRequirementAcknowledgement.UserLearningStateId),
             nameof(LearningRequirementAcknowledgement.RequirementKey), nameof(LearningRequirementAcknowledgement.MaterialVersion)])
    ];

    [Test]
    public async Task SqliteInitCreatesEmptyLearningStorageAndRepeatApplicationLeavesItIntact()
    {
        await using var context = CreateSqliteContext();
        await context.Database.OpenConnectionAsync();
        string init = await GetSoleInitAsync(context);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();
        await Assert.That(await ReadApplicationTablesAsync(context)).IsEmpty();

        await context.Database.MigrateAsync();
        await AssertInitAppliedAsync(context, init);
        string[] tables = await ReadApplicationTablesAsync(context);
        await AssertEmptyLearningSchemaAsync(context, tables);

        await context.Database.MigrateAsync();
        await AssertInitAppliedAsync(context, init);
        string[] repeatedTables = await ReadApplicationTablesAsync(context);
        await Assert.That(repeatedTables).IsEquivalentTo(tables);
        await AssertEmptyLearningSchemaAsync(context, repeatedTables);
    }

    [Test]
    public async Task SqliteInitDownToZeroRemovesApplicationTablesAndReapplyRestoresEmptyLearningStorage()
    {
        await using var context = CreateSqliteContext();
        await context.Database.OpenConnectionAsync();
        string init = await GetSoleInitAsync(context);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync();
        await AssertInitAppliedAsync(context, init);
        string[] tables = await ReadApplicationTablesAsync(context);
        await AssertEmptyLearningSchemaAsync(context, tables);

        await migrator.MigrateAsync(Migration.InitialDatabase);
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();
        await Assert.That(await ReadApplicationTablesAsync(context)).IsEmpty();

        await migrator.MigrateAsync();
        await AssertInitAppliedAsync(context, init);
        string[] restoredTables = await ReadApplicationTablesAsync(context);
        await Assert.That(restoredTables).IsEquivalentTo(tables);
        await AssertEmptyLearningSchemaAsync(context, restoredTables);
    }

    private static ExploreDbContext CreateSqliteContext()
    {
        var builder = TestDbContextOptions.Create<ExploreDbContext>();
        // Keep the application migration services while supplying a test-only connection.
        PrimaryDatabaseProviderComposition.ConfigureApplicationModel(builder, new PrimaryDatabaseConnectionOptions
        {
            Provider = PrimaryDatabaseProvider.Sqlite,
            Role = PrimaryDatabaseRole.Migrator
        });
        builder.UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = ":memory:",
            Pooling = false
        }.ToString());
        return new ExploreDbContext(builder.Options);
    }

    private static async Task<string> GetSoleInitAsync(ExploreDbContext context)
    {
        string init = context.Database.GetMigrations().Single();
        await Assert.That(init.EndsWith("_Init", StringComparison.Ordinal)).IsTrue();
        return init;
    }

    private static async Task AssertInitAppliedAsync(ExploreDbContext context, string init)
    {
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(new[] { init });
    }

    private static Task<string[]> ReadApplicationTablesAsync(ExploreDbContext context)
    {
        var history = PrimaryDatabaseProviderComposition.GetMigrationsHistoryTable(
            PrimaryDatabaseProvider.Sqlite, PrimaryDatabaseMigrationTarget.Application);
        // SQLite and EF can retain bookkeeping tables after all application migrations are rolled back.
        return ReadNamesAsync(context, """
            SELECT name FROM sqlite_schema
            WHERE type = 'table' AND name NOT GLOB 'sqlite_*'
                AND name <> @name AND name <> '__EFMigrationsLock'
            """, history.Table);
    }

    private static async Task AssertEmptyLearningSchemaAsync(ExploreDbContext context, string[] tables)
    {
        var sql = context.GetService<ISqlGenerationHelper>();
        foreach (var (type, uniqueKey) in LearningStorage)
        {
            var entity = context.Model.FindEntityType(type)!;
            string table = entity.GetTableName()!;
            await Assert.That(tables).Contains(table);

            var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
            string[] columns = await ReadNamesAsync(context, "SELECT name FROM pragma_table_info(@name)", table);
            foreach (var property in entity.GetProperties())
                await Assert.That(columns).Contains(property.GetColumnName(store)!);

            var uniqueIndexes = entity.GetIndexes().Where(index => index.IsUnique).ToArray();
            await Assert.That(uniqueIndexes.Any(index =>
                index.Properties.Select(property => property.Name).SequenceEqual(uniqueKey))).IsTrue();
            string[] indexes = await ReadNamesAsync(context,
                """SELECT name FROM pragma_index_list(@name) WHERE "unique" = 1 AND partial = 0""", table);
            foreach (var unique in uniqueIndexes)
            {
                string index = unique.GetDatabaseName()!;
                await Assert.That(indexes).Contains(index);
                string[] indexColumns = await ReadNamesAsync(context,
                    "SELECT name FROM pragma_index_info(@name) ORDER BY seqno", index);
                await Assert.That(indexColumns).IsEquivalentTo(
                    unique.Properties.Select(property => property.GetColumnName(store)!),
                    TUnit.Assertions.Enums.CollectionOrdering.Matching);
            }

            await using var count = context.Database.GetDbConnection().CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM {sql.DelimitIdentifier(table)}";
            await Assert.That((long)(await count.ExecuteScalarAsync())!).IsEqualTo(0L);
        }
    }

    private static async Task<string[]> ReadNamesAsync(ExploreDbContext context, string query, string name)
    {
        await using DbCommand command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = query;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "name";
        parameter.Value = name;
        command.Parameters.Add(parameter);
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(reader.GetString(0));
        return result.ToArray();
    }
}
