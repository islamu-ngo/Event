using Event.Persistence.IntegrationTests.Fixtures;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Database;

[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
[NotInParallel]
public sealed class PostgresGuardEquivalenceControlTests(PostgreSqlContainerFixture fixture)
{
    public sealed record AuthorityChange(string Statement, string Mutation, string Refusal);

    public static IEnumerable<AuthorityChange> UnexpectedAuthority()
    {
        foreach (var (family, source, key, refusal) in new[]
        {
            ("mixed_settings", "module_definitions", "id", "mixed_settings_authority_drift"),
            ("local_administration", "actor_pii", "actor_id", "local_administration_authority_drift"),
            ("support_administration", "support_access_audit_events", "id", "support_administration_authority_drift"),
            ("human_principal_source", "tenant_statuses", "id", "human_principal_authority_drift")
        })
        {
            string role = $"event_{family}_owner";
            string statement = $"UPDATE islamu_event.{source} SET {key} = {key} WHERE false";
            foreach (var change in new[]
            {
                $"GRANT EXECUTE ON FUNCTION guard_control.unrelated() TO {role}",
                $"ALTER FUNCTION guard_control.unrelated() OWNER TO {role}",
                $"GRANT CREATE ON SCHEMA guard_control TO {role}",
                $"GRANT USAGE ON SEQUENCE guard_control.numbers TO {role}",
                $"GRANT SELECT ON guard_control.outside TO {role}",
                $"GRANT SELECT (id) ON guard_control.outside TO {role}",
                $"ALTER TYPE guard_control.unrelated_type OWNER TO {role}"
            })
                yield return new(statement, change, refusal);
        }
    }

    [Test]
    [MethodDataSource(nameof(UnexpectedAuthority))]
    public async Task WarmGuardRejectsUnexpectedAuthority(AuthorityChange change)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await using var connection = await GuardProbe.OpenAsync(fixture, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        // Only one offender among the functions of the fully installed catalogue.
        await GuardProbe.ExecuteAsync(connection, """
            CREATE SCHEMA guard_control;
            CREATE FUNCTION guard_control.unrelated() RETURNS integer LANGUAGE sql RETURN 1;
            REVOKE ALL ON FUNCTION guard_control.unrelated() FROM PUBLIC;
            CREATE SEQUENCE guard_control.numbers;
            CREATE TABLE guard_control.outside (id integer);
            CREATE TYPE guard_control.unrelated_type AS ENUM ('probe');
            """, token);
        await RejectChangeAsync(connection, transaction, change, token);
        await transaction.RollbackAsync(token);
    }

    [Test]
    [Arguments("GRANT UPDATE (id) ON islamu_event.system_settings TO event_provider_configuration_owner")]
    [Arguments("REVOKE SELECT (id) ON islamu_event.system_settings FROM event_provider_configuration_owner")]
    [Arguments("GRANT SELECT (id) ON islamu_event.system_settings TO event_provider_configuration_owner WITH GRANT OPTION")]
    [Arguments("GRANT DELETE ON islamu_event.system_settings TO event_provider_configuration_owner")]
    [Arguments("GRANT MAINTAIN ON islamu_event.system_settings TO event_provider_configuration_owner")]
    public async Task DeclaredColumnAndTablePrivilegesRemainExact(string mutation)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await using var connection = await GuardProbe.OpenAsync(fixture, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        const string statement = "UPDATE islamu_event.system_settings SET id = id WHERE false";
        await RejectChangeAsync(connection, transaction, new(statement, mutation, "native_privilege_guard_not_ready"), token);
        await transaction.RollbackAsync(token);
    }

    private static async Task RejectChangeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        AuthorityChange change, CancellationToken token)
    {
        // Use the same backend before the change, immediately afterwards and after rollback.
        await Assert.That(await GuardProbe.ExecuteAsync(connection, change.Statement, token)).IsEqualTo(0);
        await transaction.SaveAsync("original", token);
        await GuardProbe.ExecuteAsync(connection, change.Mutation, token);
        var failure = await Assert.ThrowsAsync<PostgresException>(() =>
            GuardProbe.ExecuteAsync(connection, change.Statement, token));
        await Assert.That(failure!.SqlState).IsEqualTo(PostgresErrorCodes.ObjectNotInPrerequisiteState);
        await Assert.That(failure.MessageText).IsEqualTo(change.Refusal);
        await transaction.RollbackAsync("original", token);
        await transaction.ReleaseAsync("original", token);
        await Assert.That(await GuardProbe.ExecuteAsync(connection, change.Statement, token)).IsEqualTo(0);
    }
}
