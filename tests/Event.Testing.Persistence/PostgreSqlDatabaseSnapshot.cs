using System.Data;
using System.Globalization;
using Npgsql;

namespace Event.Testing.Persistence;

/// <summary>
/// The rows and sequence values of one arranged PostgreSQL database, written back in a single transaction.
/// </summary>
/// <remarks>
/// <para>
/// A reset that deletes and seeds again pays every statement-level guard trigger on each test. A restore switches those
/// triggers off, truncates every table, copies the captured rows back and switches the triggers on again, all in one
/// transaction, so no other session ever sees them disabled and the tests that follow run fully guarded.
/// </para>
/// <para>
/// The state is restored in place on purpose. The catalogue guards treat a function owned by their roles in any other
/// database of the cluster as authority drift, so a template clone of a provisioned database makes every guarded write
/// fail closed.
/// </para>
/// <para>
/// Only rows and sequences are restored: schema changes a test makes remain. Tests that share the database must not run
/// in parallel, as with any reset, and the connection must be a superuser.
/// </para>
/// </remarks>
public sealed class PostgreSqlDatabaseSnapshot
{
    private const string UserTables = """
        SELECT pg_catalog.format('%I.%I', n.nspname, c.relname)
        FROM pg_catalog.pg_class c
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE c.relkind = 'r' AND c.relpersistence <> 't'
            AND n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_toast%'
            AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_depend d
                WHERE d.classid = 'pg_catalog.pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e')
        ORDER BY 1
        """;

    // Triggers set to ALWAYS or REPLICA still fire under session_replication_role = replica.
    private const string TriggersThatSurviveReplicaRole = """
        SELECT pg_catalog.format('%I.%I', n.nspname, c.relname), pg_catalog.quote_ident(t.tgname),
            CASE t.tgenabled WHEN 'A' THEN 'ALWAYS' ELSE 'REPLICA' END
        FROM pg_catalog.pg_trigger t
        JOIN pg_catalog.pg_class c ON c.oid = t.tgrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE NOT t.tgisinternal AND t.tgenabled IN ('A', 'R') AND c.relkind = 'r'
        ORDER BY 1, 2
        """;

    private const string SequenceNames = """
        SELECT pg_catalog.format('%I.%I', schemaname, sequencename)
        FROM pg_catalog.pg_sequences
        ORDER BY 1
        """;

    private readonly string _connectionString;
    private readonly IReadOnlyList<(string Table, byte[] Rows)> _tables;
    private readonly IReadOnlyList<(string Table, string Trigger, string Mode)> _triggers;
    private readonly IReadOnlyList<(string Sequence, long Value, bool Called)> _sequences;

    private PostgreSqlDatabaseSnapshot(
        string connectionString,
        IReadOnlyList<(string, byte[])> tables,
        IReadOnlyList<(string, string, string)> triggers,
        IReadOnlyList<(string, long, bool)> sequences)
    {
        _connectionString = connectionString;
        _tables = tables;
        _triggers = triggers;
        _sequences = sequences;
    }

    /// <summary>Reads the current content of the database named by <paramref name="connectionString"/>.</summary>
    public static async Task<PostgreSqlDatabaseSnapshot> CaptureAsync(
        string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var tables = new List<(string, byte[])>();
        foreach (string table in await ReadAsync(connection, UserTables, row => row.GetString(0), cancellationToken))
        {
            await using var export = await connection.BeginRawBinaryCopyAsync(
                $"COPY {table} TO STDOUT (FORMAT BINARY)", cancellationToken);
            using var rows = new MemoryStream();
            await export.CopyToAsync(rows, cancellationToken);
            tables.Add((table, rows.ToArray()));
        }

        var triggers = await ReadAsync(connection, TriggersThatSurviveReplicaRole,
            row => (row.GetString(0), row.GetString(1), row.GetString(2)), cancellationToken);
        var sequences = new List<(string, long, bool)>();
        foreach (string sequence in await ReadAsync(connection, SequenceNames, row => row.GetString(0), cancellationToken))
        {
            var (value, called) = (await ReadAsync(connection, $"SELECT last_value, is_called FROM {sequence}",
                row => (row.GetInt64(0), row.GetBoolean(1)), cancellationToken)).Single();
            sequences.Add((sequence, value, called));
        }
        await transaction.CommitAsync(cancellationToken);
        return new PostgreSqlDatabaseSnapshot(connectionString, tables, triggers, sequences);
    }

    /// <summary>Replaces every row and sequence value with the captured ones, atomically.</summary>
    public async Task RestoreAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await ExecuteAsync(connection, "SET LOCAL session_replication_role = replica; SET LOCAL lock_timeout = '30s'", cancellationToken);
        foreach (var (table, trigger, _) in _triggers)
            await ExecuteAsync(connection, $"ALTER TABLE {table} DISABLE TRIGGER {trigger}", cancellationToken);
        await ExecuteAsync(connection, $"TRUNCATE TABLE {string.Join(", ", _tables.Select(table => table.Table))}", cancellationToken);
        foreach (var (table, rows) in _tables)
        {
            await using var import = await connection.BeginRawBinaryCopyAsync(
                $"COPY {table} FROM STDIN (FORMAT BINARY)", cancellationToken);
            await import.WriteAsync(rows, cancellationToken);
        }

        foreach (var (sequence, value, called) in _sequences)
        {
            // RESTART replaces the sequence storage transactionally. Restore is_called on that
            // replacement so a rollback also discards the setval, without advancing the sequence.
            await ExecuteAsync(connection,
                $"ALTER SEQUENCE {sequence} RESTART WITH {value.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
            if (!called)
                continue;
            await using var setval = new NpgsqlCommand("SELECT pg_catalog.setval($1::regclass, $2, true)", connection);
            setval.Parameters.Add(new NpgsqlParameter { Value = sequence });
            setval.Parameters.Add(new NpgsqlParameter { Value = value });
            await setval.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var (table, trigger, mode) in _triggers)
            await ExecuteAsync(connection, $"ALTER TABLE {table} ENABLE {mode} TRIGGER {trigger}", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // Every interpolated identifier above is quoted by the server's own %I or quote_ident when it is read.
    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<T>> ReadAsync<T>(
        NpgsqlConnection connection, string sql, Func<NpgsqlDataReader, T> map, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
            results.Add(map(reader));
        return results;
    }
}
