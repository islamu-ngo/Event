#nullable enable

using System.Data.Common;
using System.Globalization;
using System.Text;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Contracts.Infrastructure;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using TUnit.Assertions.Enums;

namespace Event.Persistence.IntegrationTests.Migrations;

[NotInParallel("CustomPropertyPatternLengthLifecycleDb")]
public sealed class CustomPropertyPatternLengthLifecycleTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public Task MySql_InitInstallsPatternStorageAndRepeatApplyPreservesDataAndHistory(bool exportedScript) =>
        AssertLifecycleAsync(PrimaryDatabaseProvider.MySql, exportedScript);

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public Task MariaDb_InitInstallsPatternStorageAndRepeatApplyPreservesDataAndHistory(bool exportedScript) =>
        AssertLifecycleAsync(PrimaryDatabaseProvider.MariaDb, exportedScript);

    private static async Task AssertLifecycleAsync(PrimaryDatabaseProvider provider, bool exportedScript)
    {
        // Each install path starts with its own empty database.
        await using var fixture = new MySqlMigrationGuardFixture();
        var options = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(options,
            await fixture.CreateOptionsAsync(provider));
        var tenantIdentity = new TenantIdentity(Guid.CreateVersion7());
        await using var context = new ExploreDbContext(options.Options) { TenantContext = tenantIdentity };
        context.BindTenantLease();
        string init = context.Database.GetMigrations().Single();
        await Assert.That(init).EndsWith("_Init");
        Type[] definitionTypes =
        [
            typeof(CustomPropertyDefinition),
            typeof(EventCustomPropertyDefinition),
            typeof(EventSessionCustomPropertyDefinition),
            typeof(EventTemplateCustomPropertyDefinition),
            typeof(EventSessionTemplateCustomPropertyDefinition)
        ];
        string[] definitionTables = definitionTypes.Select(type => context.Model.FindEntityType(type)!.GetTableName()!)
            .ToArray();
        await Assert.That(definitionTables.Distinct(StringComparer.Ordinal).Count()).IsEqualTo(5);
        string definitionTable = definitionTables[0];

        await context.Database.OpenConnectionAsync();
        IMigrator migrator = context.GetService<IMigrator>();
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsEmpty();
        if (exportedScript)
            await ExecuteAsync(context.Database.GetDbConnection(), migrator.GenerateScript(Migration.InitialDatabase, init));
        else
            await migrator.MigrateAsync();
        await AssertHistoryAsync(context, [init]);
        await AssertPatternStorageAsync(context, definitionTables);

        TenantStatus status = await context.Set<TenantStatus>().FindAsync((int)TenantStatusEnum.Active)
            ?? new TenantStatus
            {
                Id = (int)TenantStatusEnum.Active,
                MasterCode = "ACTIVE",
                FullName = "Active",
                IsActiveState = true
            };
        var tenant = new Tenant
        {
            Id = tenantIdentity.TenantId,
            Slug = "pattern-lifecycle-" + tenantIdentity.TenantId.ToString("N"),
            FullName = "Pattern migration lifecycle",
            TenantStatusId = status.Id,
            TenantStatus = status
        };
        string pattern = new string('a', 2045) + "\u00e9  ";
        var definition = new CustomPropertyDefinition
        {
            Id = Guid.CreateVersion7(),
            ConcurrencyStamp = Guid.CreateVersion7(),
            TenantId = tenant.Id,
            Tenant = tenant,
            EntityTypeName = EntityTypeName.Organization,
            Namespace = "migration",
            Key = "preserved-pattern",
            DisplayName = "Preserved pattern",
            PropertyType = PropertyType.Text,
            ExposureLevel = ExposureLevel.Internal,
            IsActive = true,
            RegexPattern = pattern
        };
        context.Add(definition);
        await context.SaveChangesAsync();
        await AssertPatternAsync(context, definitionTable, definition.Id, pattern);

        // Native reapply must recognize history recorded by either fresh install path.
        await migrator.MigrateAsync();
        await AssertHistoryAsync(context, [init]);
        await AssertPatternStorageAsync(context, definitionTables);
        await AssertPatternAsync(context, definitionTable, definition.Id, pattern);
        await Assert.That(await context.Tenants.Where(row => row.Id == tenant.Id)
            .Select(row => row.Slug).SingleAsync()).IsEqualTo(tenant.Slug);
    }

    private static async Task AssertHistoryAsync(ExploreDbContext context, string[] expected) =>
        await Assert.That(await context.Database.GetAppliedMigrationsAsync())
            .IsEquivalentTo(expected, CollectionOrdering.Matching);

    private static async Task AssertPatternStorageAsync(ExploreDbContext context, string[] tables)
    {
        DbConnection connection = context.Database.GetDbConnection();
        foreach (string table in tables)
        {
            await Assert.That(Convert.ToInt64(await ScalarAsync(connection,
                "SELECT character_maximum_length FROM information_schema.columns "
                + "WHERE table_schema = DATABASE() AND table_name = @table AND column_name = 'regex_pattern'",
                ("@table", table)), CultureInfo.InvariantCulture)).IsEqualTo(2048L);
            await Assert.That(Convert.ToInt32(await ScalarAsync(connection,
                "SELECT COUNT(*) FROM information_schema.table_constraints "
                + "WHERE constraint_schema = DATABASE() AND table_name = @table "
                + "AND constraint_type = 'CHECK' AND LOCATE('ck_varchar_narrowing_', constraint_name) = 1",
                ("@table", table)), CultureInfo.InvariantCulture)).IsEqualTo(0);
        }
    }

    private static async Task AssertPatternAsync(ExploreDbContext context, string table,
        Guid definitionId, string expected)
    {
        ISqlGenerationHelper sql = context.GetService<ISqlGenerationHelper>();
        await Assert.That(await ScalarAsync(context.Database.GetDbConnection(),
            $"SELECT HEX(regex_pattern) FROM {sql.DelimitIdentifier(table)} WHERE id = @id",
            ("@id", definitionId.ToString("D"))))
            .IsEqualTo(Convert.ToHexString(Encoding.UTF8.GetBytes(expected)));
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(DbConnection connection, string sql,
        params (string Name, object Value)[] parameters)
    {
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in parameters)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        return await command.ExecuteScalarAsync();
    }

    private sealed record TenantIdentity(Guid TenantId) : ITenantContext;
}
