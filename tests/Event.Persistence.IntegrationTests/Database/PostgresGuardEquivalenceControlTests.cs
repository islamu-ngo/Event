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
        foreach (var (family, source, refusal) in new[]
        {
            ("ordinary_settings", "user_preferences", "ordinary_settings_closed_authority_drift"),
            ("provider_configuration", "event_participation_configurations", "provider_configuration_authority_drift"),
            ("resource_provider", "event_resource_provider_activations", "resource_provider_closed_authority_drift"),
            ("storage_configuration", "secret_bindings", "storage_configuration_authority_drift"),
            ("storage_probe_source", "secret_bindings", "storage_probe_source_authority_drift"),
            ("human_assignment_source", "event_role_assignments", "human_assignment_authority_drift"),
            ("human_support_source", "support_access_sessions", "human_support_authority_drift"),
            ("human_webhook_source", "webhook_consumers", "human_webhook_authority_drift")
        })
        {
            string role = $"event_{family}_owner";
            string statement = $"UPDATE islamu_event.{source} SET id = id WHERE false";
            yield return new(statement, $"GRANT EXECUTE ON FUNCTION guard_control.unrelated() TO {role}", refusal);
            yield return new(statement, $"ALTER FUNCTION guard_control.unrelated() OWNER TO {role}", refusal);
            yield return new(statement, $"ALTER TYPE guard_control.unrelated_type OWNER TO {role}", refusal);
        }

        yield return new("UPDATE islamu_event.user_preferences SET id = id WHERE false",
            "GRANT EXECUTE ON FUNCTION islamu_event.discovery_disclosure_dependencies(text,uuid[]) TO event_ordinary_settings_owner WITH GRANT OPTION",
            "native_routine_acl_drift");

        const string localWrite = "UPDATE islamu_event.actor_pii SET actor_id = actor_id WHERE false";
        const string extraRoute = "CREATE FUNCTION islamu_event.guard_route_control() RETURNS integer LANGUAGE sql RETURN 1;";
        yield return new(localWrite,
            extraRoute + " GRANT EXECUTE ON FUNCTION islamu_event.guard_route_control() TO event_human_route_source_owner",
            "human_route_extra_routine_authority");
        yield return new(localWrite,
            extraRoute + " ALTER FUNCTION islamu_event.guard_route_control() OWNER TO event_human_route_source_owner",
            "human_route_extra_routine_authority");

        foreach (var (routine, source, refusal) in new[]
        {
            ("ordinary_settings_changed", "user_preferences", "ordinary_settings_closed_authority_drift"),
            ("provider_configuration_changed", "event_participation_configurations", "provider_configuration_authority_drift"),
            ("storage_configuration_changed", "secret_bindings", "storage_configuration_authority_drift"),
            ("storage_probe_source_changed", "secret_bindings", "storage_probe_source_anchor_drift"),
            ("event_resource_provider_changed", "event_resource_provider_activations", "resource_provider_closed_authority_drift")
        })
        {
            foreach (string target in new[] { "guard_control.outside", $"islamu_event.{source}" })
                yield return new($"UPDATE islamu_event.{source} SET id = id WHERE false",
                    $"CREATE TRIGGER unexpected_guard AFTER UPDATE ON {target} FOR EACH STATEMENT EXECUTE FUNCTION islamu_event.{routine}()",
                    refusal);
        }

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
    [Arguments("GRANT DELETE ON islamu_event.system_settings TO ")]
    [Arguments("REVOKE INSERT (id) ON islamu_event.system_settings FROM ")]
    [Arguments("GRANT UPDATE (id) ON islamu_event.system_settings TO ")]
    public async Task MixedSettingsRejectsAmbientWrites(string mutation)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await using var connection = await GuardProbe.OpenAsync(fixture, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        using var builder = new NpgsqlCommandBuilder();
        string login = builder.QuoteIdentifier(fixture.NativeQueueEnrollment.GlobalLogin);
        var change = new AuthorityChange("UPDATE islamu_event.module_definitions SET id = id WHERE false",
            mutation + login, "mixed_settings_ambient_scalar_authority");
        await RejectChangeAsync(connection, transaction, change, token);
        await transaction.RollbackAsync(token);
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
    [Arguments("event_role_assignments", "human_event_assignment_source_epoch", "event_human_assignment_source_owner")]
    [Arguments("module_definitions", "mixed_settings_source", "event_mixed_settings_owner")]
    public async Task SharedWriterKeepsBothPrivilegeInventoriesAndOriginalRefusalOrder(
        string source, string anchor, string owner)
    {
        var token = TestContext.Current!.Execution.CancellationToken;
        await using var connection = await GuardProbe.OpenAsync(fixture, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        string statement = $"UPDATE islamu_event.{source} SET id = id WHERE false";
        string removeSiblingRead = $"REVOKE SELECT (id) ON islamu_event.{anchor} FROM {owner}";
        const string removeProvisioningRead =
            "REVOKE SELECT (id) ON islamu_event.human_provisioning_source FROM event_human_provisioning_owner";
        const string missingWriter =
            "ALTER TABLE islamu_event.tenants DISABLE TRIGGER human_provisioning_changed";

        await RejectChangeAsync(connection, transaction,
            new(statement, removeSiblingRead, "native_privilege_guard_not_ready"), token);
        await RejectChangeAsync(connection, transaction,
            new(statement, removeProvisioningRead, "native_privilege_guard_not_ready"), token);
        await RejectChangeAsync(connection, transaction,
            new(statement, $"{missingWriter}; {removeSiblingRead}", "human_provisioning_shared_writer_drift"), token);
        await transaction.RollbackAsync(token);
    }

    [Test]
    [Arguments("GRANT UPDATE (id) ON islamu_event.system_settings TO event_provider_configuration_owner")]
    [Arguments("REVOKE SELECT (id) ON islamu_event.system_settings FROM event_provider_configuration_owner")]
    [Arguments("GRANT SELECT (id) ON islamu_event.system_settings TO event_provider_configuration_owner WITH GRANT OPTION")]
    [Arguments("GRANT DELETE ON islamu_event.system_settings TO event_provider_configuration_owner")]
    [Arguments("GRANT MAINTAIN ON islamu_event.system_settings TO event_provider_configuration_owner")]
    [Arguments("GRANT SELECT (id) ON islamu_event.system_settings TO PUBLIC")]
    [Arguments("GRANT SELECT ON islamu_event.system_settings TO PUBLIC")]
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
