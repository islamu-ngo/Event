using System.Data.Common;
using Event.Persistence.IntegrationTests.Database;
using Explore.Domain;
using Explore.Persistence;
using Explore.Persistence.Schema;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Event.Persistence.IntegrationTests;

public sealed class AtprotoFlowKindMigrationTests
{
    private const string Payload = "protected-existing-record";
    private const string ScopeConstraint = "ck_atproto_transients_tenant_purpose";

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FlowKindRemovalPreservesTargetedOAuthAndRefusesUnscopedOAuthWithoutSchemaChanges(bool unscoped)
    {
        await using var context = CreateContext();
        var current = context.GetService<IDesignTimeModel>().Model;
        var currentTable = CurrentTable(context, current);
        await context.Database.OpenConnectionAsync();
        await ExecuteOperationsAsync(context, [currentTable], current);
        string table = DelimitTable(context, currentTable);
        Guid id = Guid.CreateVersion7();
        Guid? tenant = unscoped ? null : Guid.CreateVersion7();
        await InsertAsync(context, table, new(id, 1, tenant, unscoped ? 2 : 1));

        string before = await ReadSchemaAsync(context);
        await using var projection = new FlowRemovalContext(
            TestDbContextOptions.Create<FlowRemovalContext>()
                .UseSqlite("Data Source=:memory:").Options, currentTable.Name);
        var target = projection.GetService<IDesignTimeModel>().Model;
        MigrationOperation[] operations =
        [
            new DropCheckConstraintOperation { Table = currentTable.Name, Name = ScopeConstraint },
            new DropColumnOperation { Table = currentTable.Name, Name = "flow_kind" }
        ];
        if (unscoped)
        {
            var failure = await Assert.ThrowsAsync<SqliteException>(
                () => ExecuteOperationsAsync(context, operations, target));
            await Assert.That(failure!.Message.Contains("CHECK constraint failed", StringComparison.OrdinalIgnoreCase))
                .IsTrue();
            await Assert.That(await ReadSchemaAsync(context)).IsEqualTo(before);
            await using var retained = context.Database.GetDbConnection().CreateCommand();
            retained.CommandText = $"SELECT protected_payload FROM {table} WHERE id=$id AND tenant_id IS NULL AND flow_kind=2";
            Add(retained, "$id", id);
            await Assert.That(await retained.ExecuteScalarAsync()).IsEqualTo(Payload);
        }
        else
        {
            await ExecuteOperationsAsync(context, operations, target);
            await using var retained = context.Database.GetDbConnection().CreateCommand();
            retained.CommandText = $"SELECT protected_payload FROM {table} WHERE id=$id AND tenant_id=$tenant AND purpose=1";
            Add(retained, "$id", id);
            Add(retained, "$tenant", tenant.GetValueOrDefault());
            await Assert.That(await retained.ExecuteScalarAsync()).IsEqualTo(Payload);
            await using var columns = context.Database.GetDbConnection().CreateCommand();
            columns.CommandText = "SELECT count(*) FROM pragma_table_info($table) WHERE name='flow_kind'";
            Add(columns, "$table", currentTable.Name);
            await Assert.That(Convert.ToInt64(await columns.ExecuteScalarAsync())).IsEqualTo(0L);
        }
    }

    [Test]
    public async Task AddingFlowKindClassifiesTargetedOAuthAndHandoffButNotHealth()
    {
        await using var context = CreateContext();
        var current = context.GetService<IDesignTimeModel>().Model;
        var source = CurrentTable(context, current);
        var flowKind = source.Columns.Single(column => column.Name == "flow_kind");
        var scope = source.CheckConstraints.Single(check => check.Name == ScopeConstraint);
        source.Columns.Remove(flowKind);
        source.CheckConstraints.Remove(scope);
        await context.Database.OpenConnectionAsync();
        await ExecuteOperationsAsync(context, [source], current);

        string table = DelimitTable(context, source);
        Guid tenant = Guid.CreateVersion7();
        for (int purpose = 1; purpose <= 3; purpose++)
        {
            await using var insert = context.Database.GetDbConnection().CreateCommand();
            insert.CommandText = $"INSERT INTO {table} (id,purpose,token_digest,tenant_id,protected_payload,expires_at_unix_milliseconds)"
                + " VALUES ($id,$purpose,$digest,$tenant,$payload,$expires)";
            Add(insert, "$id", Guid.CreateVersion7());
            Add(insert, "$purpose", purpose);
            Add(insert, "$digest", new string((char)('a' + purpose - 1), 64));
            Add(insert, "$tenant", purpose == 3 ? DBNull.Value : tenant);
            Add(insert, "$payload", Payload);
            Add(insert, "$expires", 1_900_000_000_000L);
            await insert.ExecuteNonQueryAsync();
        }

        await ExecuteOperationsAsync(context, [flowKind, scope], current);

        await using var read = context.Database.GetDbConnection().CreateCommand();
        read.CommandText = $"SELECT purpose,flow_kind,tenant_id,protected_payload FROM {table} ORDER BY purpose";
        await using var rows = await read.ExecuteReaderAsync();
        for (int purpose = 1; purpose <= 3; purpose++)
        {
            await Assert.That(await rows.ReadAsync()).IsTrue();
            await Assert.That(rows.GetInt32(0)).IsEqualTo(purpose);
            await Assert.That(rows.GetString(3)).IsEqualTo(Payload);
            if (purpose == 3)
            {
                await Assert.That(rows.IsDBNull(1)).IsTrue();
                await Assert.That(rows.IsDBNull(2)).IsTrue();
            }
            else
            {
                await Assert.That(rows.GetInt32(1)).IsEqualTo(1);
                await Assert.That(Guid.Parse(rows.GetString(2))).IsEqualTo(tenant);
            }
        }
        await Assert.That(await rows.ReadAsync()).IsFalse();
    }

    [Test]
    [Arguments(1, false, 1)] // Targeted OAuth requires a tenant.
    [Arguments(1, true, 2)] // Unscoped OAuth cannot carry a tenant.
    [Arguments(1, true, null)] // OAuth must have a flow kind.
    [Arguments(1, false, null)]
    [Arguments(1, true, 99)]
    [Arguments(2, false, 2)] // Handoff must be targeted.
    [Arguments(2, false, 1)]
    [Arguments(2, true, null)]
    [Arguments(3, false, 2)] // Health is never an authentication flow.
    [Arguments(3, true, null)]
    public async Task FreshSchemaRejectsInvalidPurposeScopeAndFlowKind(int purpose, bool scoped, int? flowKind)
    {
        await using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var table = CurrentTable(context, model);
        await context.Database.OpenConnectionAsync();
        await ExecuteOperationsAsync(context, [table], model);

        var invalid = new TransientRow(Guid.CreateVersion7(), purpose, scoped ? Guid.CreateVersion7() : null, flowKind);
        var failure = await Assert.ThrowsAsync<SqliteException>(
            () => InsertAsync(context, DelimitTable(context, table), invalid));
        await Assert.That(failure!.SqliteExtendedErrorCode).IsEqualTo(275); // SQLITE_CONSTRAINT_CHECK
        await Assert.That(failure.Message.Contains(ScopeConstraint, StringComparison.Ordinal)).IsTrue();
    }

    private static CreateTableOperation CurrentTable(ExploreDbContext context, IModel model)
    {
        string? name = model.FindEntityType(typeof(AtprotoTransientRecord))?.GetTableName();
        return context.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel())
            .OfType<CreateTableOperation>().Single(table => table.Name == name);
    }

    private static string DelimitTable(ExploreDbContext context, CreateTableOperation table) =>
        context.GetService<ISqlGenerationHelper>().DelimitIdentifier(table.Name, table.Schema);

    private static async Task ExecuteOperationsAsync(
        ExploreDbContext context, IReadOnlyList<MigrationOperation> operations, IModel model)
    {
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, model);
        foreach (var command in commands)
            await context.Database.ExecuteSqlRawAsync(command.CommandText);
    }

    private sealed record TransientRow(Guid Id, int Purpose, Guid? Tenant, int? FlowKind);

    private static async Task InsertAsync(ExploreDbContext context, string table, TransientRow row)
    {
        await using var insert = context.Database.GetDbConnection().CreateCommand();
        insert.CommandText = $"INSERT INTO {table} (id,purpose,token_digest,tenant_id,flow_kind,protected_payload,expires_at_unix_milliseconds)"
            + " VALUES ($id,$purpose,$digest,$tenant,$kind,$payload,$expires)";
        Add(insert, "$id", row.Id);
        Add(insert, "$purpose", row.Purpose);
        Add(insert, "$digest", new string('a', 64));
        Add(insert, "$tenant", (object?)row.Tenant ?? DBNull.Value);
        Add(insert, "$kind", (object?)row.FlowKind ?? DBNull.Value);
        Add(insert, "$payload", Payload);
        Add(insert, "$expires", 1_900_000_000_000L);
        await insert.ExecuteNonQueryAsync();
    }

    // A projection for SQLite's table-copy operation, not a catalog or migration destination.
    private sealed class FlowRemovalContext(DbContextOptions<FlowRemovalContext> options, string table) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var row = modelBuilder.SharedTypeEntity<Dictionary<string, object>>("Transient");
            row.ToTable(table);
            row.IndexerProperty<Guid>("id").ValueGeneratedNever();
            row.HasKey("id");
            row.IndexerProperty<int>("purpose");
            row.IndexerProperty<string>("token_digest").IsRequired();
            row.IndexerProperty<Guid?>("tenant_id");
            row.IndexerProperty<string>("protected_payload").IsRequired();
            row.IndexerProperty<long>("expires_at_unix_milliseconds");
        }
    }

    private static ExploreDbContext CreateContext()
    {
        using var provider = ExploreDbContextModelProviderTests.CreateContext("Sqlite");
        var options = TestDbContextOptions.Create(
            (DbContextOptions<ExploreDbContext>)provider.GetService<IDbContextOptions>());
        options.UseSqlite("Data Source=:memory:;Foreign Keys=True");
        options.UseSnakeCaseNamingConvention();
        options.ReplaceService<IMigrationsSqlGenerator, ConfigurableSqliteMigrationsSqlGenerator>();
        return new(options.Options);
    }

    private static void Add(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static async Task<string> ReadSchemaAsync(ExploreDbContext context)
    {
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT group_concat(type||':'||name||':'||coalesce(sql,''),'|')
            FROM (SELECT type,name,sql FROM sqlite_master ORDER BY type,name)
            """;
        return (string)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("The original database schema is absent."));
    }
}
