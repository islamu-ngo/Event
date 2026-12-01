#nullable enable

using System.Data.Common;
using System.Globalization;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Domain;
using Explore.Persistence;
using Explore.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using MySqlConnector;

namespace Event.Persistence.IntegrationTests.Migrations;

[ClassDataSource<AdmissionAuthorityProviderFixture>(Shared = SharedType.PerClass)]
public sealed class MySqlModerationNarrativeStorageTests(AdmissionAuthorityProviderFixture fixture)
{
    [Test]
    public Task MySql_MigratesNarrativeTextAndEnforcesCharacterLimits() =>
        AssertNarrativeStorageAsync(PrimaryDatabaseProvider.MySql, checkViolation: 3819);

    [Test]
    public Task MariaDb_MigratesNarrativeTextAndEnforcesCharacterLimits() =>
        AssertNarrativeStorageAsync(PrimaryDatabaseProvider.MariaDb, checkViolation: 4025);

    private async Task AssertNarrativeStorageAsync(PrimaryDatabaseProvider provider, int checkViolation)
    {
        var options = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(options,
            await fixture.CreateOptionsAsync(provider, PrimaryDatabaseRole.Migrator));
        await using var context = new ExploreDbContext(options.Options);
        await context.Database.MigrateAsync();
        await context.Database.OpenConnectionAsync();

        DbConnection connection = context.Database.GetDbConnection();
        ISqlGenerationHelper sql = context.GetService<ISqlGenerationHelper>();
        (Type Entity, string Property, int Limit, bool Nullable)[] cases =
        [
            (typeof(ModerationChildAgePolicySource), nameof(ModerationChildAgePolicySource.ChildRiskGrounds), 2048, false),
            (typeof(ModerationChildAgePolicySource),
                nameof(ModerationChildAgePolicySource.ProviderAssuranceReviewGrounds), 2048, true),
            (typeof(ModerationEventRightsSource), nameof(ModerationEventRightsSource.EventRightsGrounds), 2048, false),
            (typeof(ModerationNoticeDisclosureApproval), nameof(ModerationNoticeDisclosureApproval.RuleMeaning), 4000, false),
            (typeof(ModerationNoticeDisclosureApproval),
                nameof(ModerationNoticeDisclosureApproval.ContentRepresentativesJson), 8192, false),
        ];

        foreach (var (entity, propertyName, limit, nullable) in cases)
        {
            var mapping = context.Model.FindEntityType(entity)
                ?? throw new InvalidOperationException($"Model entity {entity.Name} was not found.");
            var store = StoreObjectIdentifier.Create(mapping, StoreObjectType.Table)
                ?? throw new InvalidOperationException($"Model entity {entity.Name} has no table.");
            var property = mapping.FindProperty(propertyName)
                ?? throw new InvalidOperationException($"Model property {entity.Name}.{propertyName} was not found.");
            string column = property.GetColumnName(store)
                ?? throw new InvalidOperationException($"Model property {entity.Name}.{propertyName} has no column.");
            await Assert.That(property.GetMaxLength()).IsEqualTo(limit);
            await Assert.That(property.IsNullable).IsEqualTo(nullable);
            await AssertStoredColumnAsync(connection, store.Name, column, nullable);
            string clause = await FindInstalledCheckAsync(connection, provider, store.Name, column, limit);
            await AssertCharacterBoundaryAsync(connection, sql.DelimitIdentifier(column), clause, limit,
                checkViolation, nullable);
        }
    }

    private static async Task AssertStoredColumnAsync(
        DbConnection connection, string table, string column, bool nullable)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DATA_TYPE, CHARACTER_SET_NAME, IS_NULLABLE
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND COLUMN_NAME = @column
            """;
        AddParameter(command, "@table", table);
        AddParameter(command, "@column", column);

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException($"Migrated column {table}.{column} was not found.");

        await Assert.That(reader.GetString(0)).IsEqualTo("text");
        await Assert.That(reader.GetString(1)).IsEqualTo("utf8mb4");
        await Assert.That(reader.GetString(2)).IsEqualTo(nullable ? "YES" : "NO");
    }

    private static async Task<string> FindInstalledCheckAsync(
        DbConnection connection, PrimaryDatabaseProvider provider, string table, string column, int limit)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT cc.CHECK_CLAUSE
            FROM information_schema.TABLE_CONSTRAINTS AS tc
            JOIN information_schema.CHECK_CONSTRAINTS AS cc
              ON cc.CONSTRAINT_SCHEMA = tc.CONSTRAINT_SCHEMA
             AND cc.CONSTRAINT_NAME = tc.CONSTRAINT_NAME
            WHERE tc.TABLE_SCHEMA = DATABASE() AND tc.TABLE_NAME = @table
              AND tc.CONSTRAINT_TYPE = 'CHECK'
            """ + (provider == PrimaryDatabaseProvider.MySql
                ? " AND tc.ENFORCED = 'YES'"
                : " AND cc.TABLE_NAME = tc.TABLE_NAME");
        AddParameter(command, "@table", table);

        // Compare the bound independently of each engine's quoting and outer parentheses.
        // The probe will use the actual catalog expression, not this comparison string.
        string expected = $"char_length({column})<={limit.ToString(CultureInfo.InvariantCulture)}";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            string clause = reader.GetString(0);
            string normalized = string.Concat(clause.Where(ch => ch != '`' && !char.IsWhiteSpace(ch))).Trim('(', ')');
            if (string.Equals(normalized, expected, StringComparison.OrdinalIgnoreCase))
                return clause;
        }

        throw new InvalidOperationException($"Migrated table {table} has no installed character bound {expected}.");
    }

    private static async Task AssertCharacterBoundaryAsync(
        DbConnection connection, string column, string clause, int limit,
        int checkViolation, bool nullable)
    {
        string probe = $"`narrative_probe_{Guid.NewGuid():N}`";
        await using var command = connection.CreateCommand();

        // Isolate this installed check from unrelated moderation keys and required state.
        command.CommandText = $"CREATE TABLE {probe} "
            + $"({column} TEXT CHARACTER SET utf8mb4 {(nullable ? "NULL" : "NOT NULL")}, CHECK ({clause})) ENGINE=InnoDB";
        await command.ExecuteNonQueryAsync();
        try
        {
            if (nullable)
            {
                command.CommandText = $"INSERT INTO {probe} ({column}) VALUES (NULL)";
                await Assert.That(await command.ExecuteNonQueryAsync()).IsEqualTo(1);
                command.CommandText = $"SELECT COUNT(*) FROM {probe} WHERE {column} IS NULL";
                await Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture))
                    .IsEqualTo(1);
            }

            // This BMP character occupies three UTF-8 bytes but only one SQL character.
            string boundary = new('\u754C', limit);
            command.CommandText = $"INSERT INTO {probe} ({column}) VALUES (@value)";
            DbParameter value = AddParameter(command, "@value", boundary);
            await Assert.That(await command.ExecuteNonQueryAsync()).IsEqualTo(1);

            value.Value = boundary + '\u754C';
            try
            {
                await command.ExecuteNonQueryAsync();
            }
            catch (MySqlException exception) when ((int)exception.ErrorCode == checkViolation)
            {
                command.Parameters.Clear();
                command.CommandText = $"SELECT {column} FROM {probe} WHERE {column} IS NOT NULL";
                await Assert.That(await command.ExecuteScalarAsync() as string).IsEqualTo(boundary);
                return;
            }

            throw new InvalidOperationException($"{column} accepted {limit + 1} characters in its CHECK probe.");
        }
        finally
        {
            command.Parameters.Clear();
            command.CommandText = $"DROP TABLE {probe}";
            await command.ExecuteNonQueryAsync();
        }
    }

    private static DbParameter AddParameter(DbCommand command, string name, string value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
        return parameter;
    }
}
