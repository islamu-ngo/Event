using Event.Testing.Persistence;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Fixtures;

/// <summary>
/// The snapshot is exercised on a database of its own, so restoring it never touches the shared fixture database.
/// </summary>
[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
public sealed class PostgreSqlDatabaseSnapshotTests(PostgreSqlContainerFixture fixture)
{
    [Test]
    public async Task RestoreReturnsCapturedRowsAndSequenceValues()
    {
        string connectionString = await fixture.CreateIsolatedDatabaseAsync("snapshot_probe_");
        await ExecuteAsync(connectionString, """
            CREATE TABLE parent (id serial PRIMARY KEY, name text NOT NULL);
            CREATE TABLE child (id int PRIMARY KEY, parent_id int NOT NULL REFERENCES parent);
            INSERT INTO parent (name) VALUES ('kept');
            INSERT INTO child VALUES (1, 1);
            """);
        var snapshot = await PostgreSqlDatabaseSnapshot.CaptureAsync(connectionString);

        await ExecuteAsync(connectionString, """
            INSERT INTO parent (name) VALUES ('later');
            INSERT INTO child VALUES (2, 2);
            UPDATE parent SET name = 'changed' WHERE id = 1;
            DELETE FROM child WHERE id = 1;
            """);
        await snapshot.RestoreAsync();
        await snapshot.RestoreAsync();

        await Assert.That(await ScalarAsync(connectionString, "SELECT string_agg(id || ':' || name, ',' ORDER BY id) FROM parent"))
            .IsEqualTo("1:kept");
        await Assert.That(await ScalarAsync(connectionString, "SELECT string_agg(id || ':' || parent_id, ',' ORDER BY id) FROM child"))
            .IsEqualTo("1:1");
        await Assert.That(await ScalarAsync(connectionString, "INSERT INTO parent (name) VALUES ('next') RETURNING id::text"))
            .IsEqualTo("2");
    }

    [Test]
    public async Task RestoreDoesNotFireAlwaysEnabledGuardsAndLeavesThemEnforcing()
    {
        string connectionString = await fixture.CreateIsolatedDatabaseAsync("snapshot_probe_");
        await ExecuteAsync(connectionString, """
            CREATE TABLE guarded (id int PRIMARY KEY);
            INSERT INTO guarded VALUES (1);
            CREATE FUNCTION refuse_writes() RETURNS trigger LANGUAGE plpgsql
                AS $$ BEGIN RAISE EXCEPTION 'guard_fired'; END $$;
            CREATE TRIGGER refuse_writes BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON guarded
                FOR EACH STATEMENT EXECUTE FUNCTION refuse_writes();
            ALTER TABLE guarded ENABLE ALWAYS TRIGGER refuse_writes;
            """);
        var snapshot = await PostgreSqlDatabaseSnapshot.CaptureAsync(connectionString);

        await snapshot.RestoreAsync();

        await Assert.That(await ScalarAsync(connectionString, "SELECT string_agg(id::text, ',') FROM guarded"))
            .IsEqualTo("1");
        var refused = await Assert.That(() => ExecuteAsync(connectionString, "INSERT INTO guarded VALUES (2)"))
            .Throws<PostgresException>();
        await Assert.That(refused!.MessageText).IsEqualTo("guard_fired");
        await Assert.That(await ScalarAsync(connectionString,
            "SELECT tgenabled::text FROM pg_catalog.pg_trigger WHERE tgname = 'refuse_writes'"))
            .IsEqualTo("A");
    }

    [Test]
    public async Task FailedRestoreLeavesLiveRowsAndSequenceValuesUnchanged()
    {
        string connectionString = await fixture.CreateIsolatedDatabaseAsync("snapshot_probe_");
        await ExecuteAsync(connectionString, """
            CREATE TABLE sample (id int PRIMARY KEY);
            INSERT INTO sample VALUES (1);
            CREATE SEQUENCE a_first;
            CREATE SEQUENCE z_missing;
            SELECT nextval('a_first');
            """);
        var snapshot = await PostgreSqlDatabaseSnapshot.CaptureAsync(connectionString);
        await ExecuteAsync(connectionString, """
            INSERT INTO sample VALUES (2);
            SELECT setval('a_first', 42);
            DROP SEQUENCE z_missing;
            """);

        var refused = await Assert.That(() => snapshot.RestoreAsync()).Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo("42P01");
        await Assert.That(await ScalarAsync(connectionString, "SELECT string_agg(id::text, ',' ORDER BY id) FROM sample"))
            .IsEqualTo("1,2");
        await Assert.That(await ScalarAsync(connectionString, "SELECT nextval('a_first')::text"))
            .IsEqualTo("43");
    }

    [Test]
    public async Task RestoreRetainsUnusedRestartValueAndExhaustedDescendingSequence()
    {
        string connectionString = await fixture.CreateIsolatedDatabaseAsync("snapshot_probe_");
        await ExecuteAsync(connectionString, """
            CREATE TABLE sample (id int PRIMARY KEY);
            CREATE SEQUENCE unused_number;
            ALTER SEQUENCE unused_number RESTART WITH 42;
            CREATE SEQUENCE exhausted_number INCREMENT BY -2 MINVALUE 1 MAXVALUE 5 START WITH 1;
            SELECT nextval('exhausted_number');
            """);
        var snapshot = await PostgreSqlDatabaseSnapshot.CaptureAsync(connectionString);
        await ExecuteAsync(connectionString, """
            ALTER SEQUENCE unused_number RESTART WITH 3;
            ALTER SEQUENCE exhausted_number RESTART WITH 5;
            """);

        await snapshot.RestoreAsync();

        await Assert.That(await ScalarAsync(connectionString, "SELECT nextval('unused_number')::text"))
            .IsEqualTo("42");
        var exhausted = await Assert.That(() => ScalarAsync(connectionString, "SELECT nextval('exhausted_number')::text"))
            .Throws<PostgresException>();
        await Assert.That(exhausted!.SqlState).IsEqualTo("2200H");
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync() as string;
    }
}
