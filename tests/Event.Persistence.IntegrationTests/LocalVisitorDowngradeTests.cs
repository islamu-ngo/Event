using Explore.Persistence.Schema;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Event.Persistence.IntegrationTests;

public sealed class LocalVisitorDowngradeTests
{
    private const string Receipts = "ie_visitor_enrollment_operations";
    private const string Credentials = "ie_local_identity_credential_operation";

    [Test]
    [Arguments("receipt")]
    [Arguments("visitor")]
    [Arguments("unverified-administrator")]
    public async Task IncompatibleDataRefusesDowngradeBeforeAnyTableOrForeignKeyChange(string evidence)
    {
        await using var context = CreateContext();
        var connection = await CreateSourceAsync(context);
        string id = Guid.CreateVersion7().ToString();
        if (evidence == "receipt")
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO ie_visitor_enrollment_operations (id) VALUES ($id)";
            insert.Parameters.AddWithValue("$id", id);
            await insert.ExecuteNonQueryAsync();
        }
        else
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO ie_local_identity_credential_operation (id,kind,visitor_enrollment_operation_id)
                VALUES ($id,$kind,$origin)
                """;
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$kind", evidence == "visitor" ? 3 : 1);
            insert.Parameters.AddWithValue("$origin", evidence == "visitor" ? id : DBNull.Value);
            await insert.ExecuteNonQueryAsync();
        }
        // Exercise each destructive operation separately so a successful preflight for
        // the other table cannot modify the witness before the failing preflight runs.
        IReadOnlyList<MigrationOperation> operations = evidence == "receipt"
            ? [new DropTableOperation { Name = Receipts }]
            : RemoveCredentialProvenance();
        var commands = context.GetService<IMigrationsSqlGenerator>()
            .Generate(operations, context.GetService<IDesignTimeModel>().Model);
        var failure = await Assert.ThrowsAsync<SqliteException>(async () =>
        {
            foreach (var command in commands)
                await ExecuteAsync(connection, command.CommandText);
        });
        await Assert.That(failure!.Message.Contains("CHECK constraint failed", StringComparison.OrdinalIgnoreCase))
            .IsTrue();
        await using var state = connection.CreateCommand();
        state.CommandText = """
            SELECT (SELECT count(*) FROM sqlite_master
                    WHERE type='table' AND name='ie_visitor_enrollment_operations')=1
                AND (SELECT count(*) FROM sqlite_master
                    WHERE type='table' AND name='ie_local_identity_credential_operation')=1
                AND (SELECT count(*) FROM pragma_table_info('ie_visitor_enrollment_operations'))=1
                AND (SELECT count(*) FROM pragma_table_info('ie_local_identity_credential_operation'))=6
                AND (SELECT foreign_keys FROM pragma_foreign_keys)=1
            """;
        await Assert.That(Convert.ToInt64(await state.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture)).IsEqualTo(1L);
        await using var retained = connection.CreateCommand();
        retained.CommandText = evidence == "receipt"
            ? "SELECT id FROM ie_visitor_enrollment_operations"
            : """
                SELECT id FROM ie_local_identity_credential_operation
                WHERE initiating_application_user_id IS NULL AND verified_by_application_user_id IS NULL AND verified_at IS NULL
                    AND (($kind = 3 AND visitor_enrollment_operation_id = $id)
                        OR ($kind = 1 AND visitor_enrollment_operation_id IS NULL))
                    AND kind = $kind
                """;
        if (evidence != "receipt")
        {
            retained.Parameters.AddWithValue("$id", id);
            retained.Parameters.AddWithValue("$kind", evidence == "visitor" ? 3 : 1);
        }
        await Assert.That(await retained.ExecuteScalarAsync()).IsEqualTo(id);
    }

    [Test]
    public async Task RemovingEmptyVisitorStateKeepsVerifiedAdministratorEvidenceWithoutDefaults()
    {
        await using var context = CreateContext();
        var connection = await CreateSourceAsync(context);
        await using var administrator = connection.CreateCommand();
        administrator.CommandText = """
            INSERT INTO ie_local_identity_credential_operation
                (id,kind,initiating_application_user_id,verified_by_application_user_id,verified_at)
            VALUES ($id,1,$initiator,$verifier,$verified)
            """;
        administrator.Parameters.AddWithValue("$id", Guid.CreateVersion7());
        administrator.Parameters.AddWithValue("$initiator", Guid.CreateVersion7());
        administrator.Parameters.AddWithValue("$verifier", Guid.CreateVersion7());
        administrator.Parameters.AddWithValue("$verified", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await administrator.ExecuteNonQueryAsync();

        MigrationOperation[] operations = [.. RemoveCredentialProvenance(), new DropTableOperation { Name = Receipts }];
        foreach (var command in context.GetService<IMigrationsSqlGenerator>()
                     .Generate(operations, context.GetService<IDesignTimeModel>().Model))
            await ExecuteAsync(connection, command.CommandText);
        await using var state = connection.CreateCommand();
        state.CommandText = """
            SELECT (SELECT count(*) FROM sqlite_master
                    WHERE type='table' AND name='ie_visitor_enrollment_operations')=0
                AND (SELECT count(*) FROM pragma_table_info('ie_local_identity_credential_operation')
                    WHERE name='visitor_enrollment_operation_id')=0
                AND (SELECT count(*) FROM pragma_table_info('ie_local_identity_credential_operation')
                    WHERE name IN ('initiating_application_user_id','verified_by_application_user_id','verified_at')
                        AND "notnull"=1 AND dflt_value IS NULL)=3
                AND (SELECT foreign_keys FROM pragma_foreign_keys)=1
            """;
        await Assert.That(Convert.ToInt64(await state.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture)).IsEqualTo(1L);
        administrator.CommandText = """
            SELECT count(*) FROM ie_local_identity_credential_operation
            WHERE id = $id AND kind = 1 AND initiating_application_user_id = $initiator
                AND verified_by_application_user_id = $verifier AND verified_at = $verified
            """;
        await Assert.That(Convert.ToInt64(await administrator.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture)).IsEqualTo(1L);
    }

    [Test]
    public async Task SqlGenerationRestoresItsOriginalOperationsAfterRemovingUnsafeDefaults()
    {
        await using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var operations = RemoveCredentialProvenance();
        var original = operations.OfType<AlterColumnOperation>()
            .Select(operation => (operation, operation.DefaultValue, operation.DefaultValueSql)).ToArray();
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var first = generator.Generate(operations, model).Select(command => command.CommandText).ToArray();
        await AssertOriginalDefaultsAsync();
        var second = generator.Generate(operations, model).Select(command => command.CommandText).ToArray();
        await Assert.That(second.SequenceEqual(first)).IsTrue();
        await AssertOriginalDefaultsAsync();

        async Task AssertOriginalDefaultsAsync()
        {
            foreach (var (operation, value, sql) in original)
            {
                await Assert.That(operation.DefaultValue).IsEqualTo(value);
                await Assert.That(operation.DefaultValueSql).IsEqualTo(sql);
            }
        }
    }

    private static MigrationOperation[] RemoveCredentialProvenance() =>
    [
        new DropColumnOperation { Table = Credentials, Name = "visitor_enrollment_operation_id" },
        RequireEvidence("initiating_application_user_id", typeof(Guid), Guid.Empty),
        RequireEvidence("verified_by_application_user_id", typeof(Guid), Guid.Empty),
        RequireEvidence("verified_at", typeof(DateTime), defaultSql: "'0001-01-01 00:00:00'")
    ];

    private static AlterColumnOperation RequireEvidence(
        string name, Type type, object? scaffoldingDefault = null, string? defaultSql = null) => new()
        {
            Table = Credentials,
            Name = name,
            ClrType = type,
            ColumnType = "TEXT",
            IsNullable = false,
            DefaultValue = scaffoldingDefault,
            DefaultValueSql = defaultSql,
            OldColumn = new AddColumnOperation
            {
                Table = Credentials,
                Name = name,
                ClrType = type,
                ColumnType = "TEXT",
                IsNullable = true
            }
        };

    private static async Task<SqliteConnection> CreateSourceAsync(DbContext context)
    {
        await context.Database.OpenConnectionAsync();
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        await ExecuteAsync(connection, """
            CREATE TABLE ie_visitor_enrollment_operations (id TEXT NOT NULL PRIMARY KEY);
            CREATE TABLE ie_local_identity_credential_operation (
                id TEXT NOT NULL PRIMARY KEY, kind INTEGER NOT NULL,
                initiating_application_user_id TEXT, verified_by_application_user_id TEXT,
                verified_at TEXT, visitor_enrollment_operation_id TEXT);
            """);
        return connection;
    }

    private static RebuildContext CreateContext() =>
        new(TestDbContextOptions.Create<RebuildContext>()
            .UseSqlite("Data Source=:memory:;Foreign Keys=True")
            .ReplaceService<IMigrationsSqlGenerator, ConfigurableSqliteMigrationsSqlGenerator>()
            .Options);

    // SQLite rebuilds this one table using EF target metadata. This is not a migration destination.
    private sealed class RebuildContext(DbContextOptions<RebuildContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var credential = modelBuilder.SharedTypeEntity<Dictionary<string, object>>("Credential");
            credential.ToTable(Credentials);
            credential.IndexerProperty<Guid>("id").ValueGeneratedNever();
            credential.HasKey("id");
            credential.IndexerProperty<int>("kind");
            credential.IndexerProperty<Guid>("initiating_application_user_id");
            credential.IndexerProperty<Guid>("verified_by_application_user_id");
            credential.IndexerProperty<DateTime>("verified_at");
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
