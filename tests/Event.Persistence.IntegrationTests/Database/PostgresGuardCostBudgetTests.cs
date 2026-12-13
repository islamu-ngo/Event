using System.Globalization;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Persistence.Database;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Database;

[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
[NotInParallel]
public sealed class PostgresGuardCostBudgetTests(PostgreSqlContainerFixture fixture)
{
    // One representative statement per family. A statement can invoke several guards.
    // Row and TRUNCATE triggers cannot fire on a zero-row UPDATE.
    private sealed record Probe(string Statement, Dictionary<string, int> CeilingsMs);

    private static readonly Probe[] Probes =
    [
        new("UPDATE islamu_event.users SET id = id WHERE false", new(StringComparer.Ordinal)
        {
            ["mixed_settings_changed"] = 1130,
            ["local_administration_changed"] = 687,
            ["human_principal_source_write"] = 237,
            ["human_event_assignment_source_write"] = 112,
            ["provider_configuration_changed"] = 298,
            ["human_provisioning_changed"] = 1
        }),
        new("UPDATE islamu_event.support_access_audit_events SET id = id WHERE false", new(StringComparer.Ordinal)
        {
            ["support_administration_changed"] = 1089
        }),
        new("UPDATE islamu_event.user_preferences SET id = id WHERE false", new(StringComparer.Ordinal)
        {
            ["ordinary_settings_changed"] = 770
        }),
        new("UPDATE islamu_event.system_settings SET id = id WHERE false", new(StringComparer.Ordinal)
        {
            ["storage_probe_source_changed"] = 278,
            ["event_resource_provider_changed"] = 535,
            ["storage_configuration_changed"] = 375,
            ["human_support_access_source_write"] = 60
        }),
        new("UPDATE islamu_event.role_permissions SET role_id = role_id WHERE false", new(StringComparer.Ordinal)
        {
            ["policy_source_set_write"] = 36
        }),
        new("UPDATE islamu_event.webhook_consumers SET id = id WHERE false", new(StringComparer.Ordinal)
        {
            ["human_webhook_resource_source_write"] = 188
        })
    ];

    [Test]
    public async Task EveryStatementGuardStaysWithinItsOwnBudget()
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await using var connection = await GuardProbe.OpenAsync(fixture, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await GuardProbe.ExecuteAsync(connection, "SET LOCAL track_functions = 'all'", token);
        await using (var shape = new NpgsqlCommand("""
            SELECT current_setting('server_version'), count(*),
                (SELECT count(*) FROM pg_catalog.pg_roles), (SELECT count(*) FROM pg_catalog.pg_class),
                (SELECT count(*) FROM pg_catalog.pg_attribute), (SELECT count(*) FROM pg_catalog.pg_policy)
            FROM pg_catalog.pg_proc
            """, connection))
        await using (var reader = await shape.ExecuteReaderAsync(token))
        {
            await reader.ReadAsync(token);
            Console.WriteLine($"PostgreSQL {reader.GetString(0)} functions={reader.GetInt64(1)} roles={reader.GetInt64(2)} relations={reader.GetInt64(3)} attributes={reader.GetInt64(4)} policies={reader.GetInt64(5)}");
        }

        List<string> failures = [];
        foreach (var probe in Probes)
            await MeasureAsync(connection, probe, failures, token);
        await transaction.RollbackAsync(token);
        await Assert.That(failures).IsEmpty().Because(string.Join(Environment.NewLine, failures));
    }

    private static async Task MeasureAsync(
        NpgsqlConnection connection, Probe probe, List<string> failures, CancellationToken token)
    {
        const int sampleCount = 5;
        await Assert.That(await GuardProbe.ExecuteAsync(connection, probe.Statement, token)).IsEqualTo(0);
        var previous = await CountersAsync(connection, probe, token);
        var timings = probe.CeilingsMs.Keys.ToDictionary(name => name, _ => new List<double>(sampleCount), StringComparer.Ordinal);
        for (int sample = 0; sample < sampleCount; sample++)
        {
            await Assert.That(await GuardProbe.ExecuteAsync(connection, probe.Statement, token)).IsEqualTo(0);
            var current = await CountersAsync(connection, probe, token);
            foreach (string name in probe.CeilingsMs.Keys)
            {
                var before = previous[name];
                var after = current[name];
                await Assert.That(after.Calls - before.Calls).IsEqualTo(1L).Because(name);
                timings[name].Add(after.Milliseconds - before.Milliseconds);
            }
            previous = current;
        }

        foreach (var (name, samples) in timings)
        {
            double median = samples.Order().ElementAt(sampleCount / 2);
            string measurements = string.Join(", ", samples.Select(value => value.ToString("F3", CultureInfo.InvariantCulture)));
            string detail = FormattableString.Invariant(
                $"{name} median={median:F3} ms ceiling={probe.CeilingsMs[name]} ms samples=[{measurements}]");
            Console.WriteLine(detail);
            if (median <= 0 || median > probe.CeilingsMs[name]) failures.Add(detail);
        }
    }

    // Server-side transaction-local counters isolate co-triggered functions. They
    // include nested execution time, so never sum them or report them as CPU time.
    private static async Task<Dictionary<string, (long Calls, double Milliseconds)>> CountersAsync(
        NpgsqlConnection connection, Probe probe, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT funcname, calls, total_time
            FROM pg_catalog.pg_stat_xact_user_functions
            WHERE schemaname = 'islamu_event' AND calls > 0
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(token);
        Dictionary<string, (long, double)> counters = new(StringComparer.Ordinal);
        while (await reader.ReadAsync(token))
        {
            var name = reader.GetString(0);
            if (probe.CeilingsMs.ContainsKey(name))
                counters.Add(name, (reader.GetInt64(1), reader.GetDouble(2)));
        }
        await Assert.That(counters.Keys).IsEquivalentTo(probe.CeilingsMs.Keys);
        return counters;
    }
}

internal static class GuardProbe
{
    internal static async Task<NpgsqlConnection> OpenAsync(PostgreSqlContainerFixture fixture, CancellationToken token)
    {
        var options = fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Migrator);
        var connection = new NpgsqlConnection(PrimaryDatabaseConfiguration.BuildConnectionString(options).ConnectionString);
        try
        {
            await connection.OpenAsync(token);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync(token);
    }
}
