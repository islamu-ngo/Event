using Explore.Domain;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using static Explore.Persistence.Security.PostgresContractAttestationSql;

namespace Explore.Persistence.Schema;

internal sealed record ScopedColumnGrant(Type Entity, string Privilege, string[] Properties);

/// <summary>Installs and verifies the exact privileges of a tenant-bound EF Core login.</summary>
internal sealed class PostgresScopedLoginPermissions(
    string diagnosticPrefix,
    IReadOnlyDictionary<Type, HashSet<string>> readColumns,
    IReadOnlyList<ScopedColumnGrant> writes,
    Func<ExploreDbContext, HumanPrincipalSourceSql, PostgresNativeQueueEnrollment, string> additionalChecks)
{
    private IEnumerable<ScopedColumnGrant> Grants()
    {
        foreach (var (entity, properties) in readColumns)
            yield return new(entity, "SELECT", properties.Order(StringComparer.Ordinal).ToArray());
        foreach (var grant in writes) yield return grant;
    }

    internal async Task ApplyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment, string login,
        CancellationToken cancellationToken)
    {
        enrollment.Validate();
        var names = new HumanPrincipalSourceSql(context);
        await using var owned = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken) : null;

        var role = names.Quote(login);
        var grants = Grants().Select(grant =>
        {
            string columns = grant.Properties.Length == 0 ? "" : " (" + string.Join(", ",
                grant.Properties.Select(property => names.Column(grant.Entity, property))) + ")";
            return $"GRANT {grant.Privilege}{columns} ON {names.Table(grant.Entity)} TO {role};";
        });
        string installation = $"""
            DO $before$
            BEGIN
                {CheckSession(enrollment.MigratorLogin)}
                {CheckStorage(context, names, enrollment)}
                {CheckLogin(names, login, allowEmpty: true)}
            END $before$;
            GRANT USAGE ON SCHEMA {names.Quote(names.Schema)} TO {role};
            {string.Join("\n", grants)}
            DO $after$
            BEGIN
                {CheckLogin(names, login, allowEmpty: false)}
            END $after$;
            """;
        await context.Database.ExecuteSqlRawAsync(EscapeFormatBraces(installation), cancellationToken);
        if (owned is not null)
            await owned.CommitAsync(cancellationToken);
    }

    internal async Task RequireReadyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment, string login,
        CancellationToken cancellationToken)
    {
        context.RequireBoundTenantLease();
        if (context.IsTenantFilterBypassed
            || context.TenantFilterTenantId is not { } tenantId || tenantId == Guid.Empty
            || context.Database.CurrentTransaction is null)
            throw new UnauthorizedAccessException($"{diagnosticPrefix}_original_owner_required");
        var names = new HumanPrincipalSourceSql(context);
        string verification = $"""
            DO $admission$
            BEGIN
                {CheckSession(login)}
                IF pg_catalog.current_setting('transaction_isolation') <> 'serializable'
                    OR NULLIF(pg_catalog.current_setting('app.current_tenant_id',true),'')::uuid IS DISTINCT FROM '{tenantId:D}'::uuid
                THEN RAISE EXCEPTION '{diagnosticPrefix}_session_mismatch' USING ERRCODE = '42501'; END IF;
                {CheckStorage(context, names, enrollment)}
                {CheckLogin(names, login, allowEmpty: false)}
            END $admission$;
            """;
        await context.Database.ExecuteSqlRawAsync(EscapeFormatBraces(verification), cancellationToken);
    }

    // ExecuteSqlRaw processes composite format placeholders even in quoted role names.
    private static string EscapeFormatBraces(string sql) =>
        sql.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    private string CheckSession(string login) => $"""
        IF current_user <> session_user OR session_user <> {Text(login)}
            OR pg_catalog.current_setting('role') NOT IN ('none', session_user::text)
            OR pg_catalog.current_setting('session_replication_role') <> 'origin'
        THEN RAISE EXCEPTION '{diagnosticPrefix}_session_mismatch' USING ERRCODE = '42501'; END IF;
        """;

    private string CheckStorage(ExploreDbContext context, HumanPrincipalSourceSql names,
        PostgresNativeQueueEnrollment enrollment) => $"""
        {EventReadProjectionSql.PublicSourceGuard(context, names, readColumns, enrollment.MigratorLogin, diagnosticPrefix)}
        {additionalChecks(context, names, enrollment)}
        """;

    // PostgreSQL exposes table and column grants separately. Compare the live ACL with
    // the same declarations that produced GRANT, including the grantor and grant option.
    private string CheckLogin(HumanPrincipalSourceSql names, string login, bool allowEmpty)
    {
        var expected = Grants().SelectMany(grant => grant.Properties.DefaultIfEmpty()
            .Select(property => $"({Text(names.Table(grant.Entity))}::regclass::oid," +
                $"{(property is null ? "NULL::text" : Text(names.ColumnName(grant.Entity, property)))},{Text(grant.Privilege)})"));
        string role = $"(SELECT oid FROM pg_catalog.pg_roles WHERE rolname = {Text(login)})";
        string schemaUsage = allowEmpty ? "true" : $"pg_catalog.has_schema_privilege({role},{Text(names.Schema)},'USAGE')";
        return $"""
            IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles principal WHERE principal.oid = {role}
                AND principal.rolcanlogin AND NOT principal.rolsuper AND NOT principal.rolbypassrls
                AND NOT principal.rolcreatedb AND NOT principal.rolcreaterole AND NOT principal.rolreplication
                AND {schemaUsage})
                OR EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members membership
                    WHERE {role} IN (membership.roleid, membership.member))
                OR EXISTS (SELECT 1 FROM pg_catalog.pg_namespace namespace_entry
                    WHERE pg_catalog.has_schema_privilege({role}, namespace_entry.oid, 'CREATE'))
                OR EXISTS (SELECT 1 FROM pg_catalog.pg_database database_entry
                    WHERE pg_catalog.has_database_privilege({role}, database_entry.oid, 'CREATE'))
                OR EXISTS (SELECT 1 FROM pg_catalog.pg_proc routine
                    WHERE routine.pronamespace = pg_catalog.to_regnamespace({Text(names.Schema)})
                        AND (routine.prosecdef OR routine.proowner = {role})
                        AND pg_catalog.has_function_privilege({role}, routine.oid, 'EXECUTE'))
                OR EXISTS (SELECT 1 FROM pg_catalog.pg_class relation WHERE relation.relowner = {role})
                OR EXISTS (SELECT 1 FROM pg_catalog.pg_policy policy
                    WHERE policy.polrelid IN ({string.Join(",", readColumns.Keys.Select(type => Text(names.Table(type)) + "::regclass"))})
                        AND policy.polname <> 'tenant_isolation' AND ({role} = ANY(policy.polroles) OR 0 = ANY(policy.polroles)))
                OR (WITH expected(relation_id, column_name, privilege) AS (VALUES {string.Join(",", expected)}),
                    relations AS (
                        SELECT relation.oid, relation.relowner, relation.relacl
                        FROM pg_catalog.pg_class relation
                        JOIN pg_catalog.pg_namespace namespace_entry ON namespace_entry.oid = relation.relnamespace
                        WHERE namespace_entry.nspname NOT IN ('pg_catalog','information_schema')
                            AND namespace_entry.nspname NOT LIKE 'pg_toast%'),
                    actual AS (
                        SELECT relation.oid, NULL::text, permission.privilege_type,
                            permission.grantee = {role} AND permission.grantor = relation.relowner AND NOT permission.is_grantable
                        FROM relations relation CROSS JOIN LATERAL pg_catalog.aclexplode(relation.relacl) permission
                        WHERE permission.grantee IN (0,{role})
                        UNION ALL
                        SELECT relation.oid, attribute.attname::text, permission.privilege_type,
                            permission.grantee = {role} AND permission.grantor = relation.relowner AND NOT permission.is_grantable
                        FROM relations relation JOIN pg_catalog.pg_attribute attribute ON attribute.attrelid = relation.oid
                        CROSS JOIN LATERAL pg_catalog.aclexplode(attribute.attacl) permission
                        WHERE attribute.attacl IS NOT NULL AND permission.grantee IN (0,{role}))
                    SELECT NOT ({Boolean(allowEmpty)} AND NOT EXISTS (SELECT 1 FROM actual)) AND (
                        EXISTS (TABLE actual EXCEPT SELECT *, true FROM expected)
                        OR EXISTS (SELECT *, true FROM expected EXCEPT TABLE actual)))
            THEN RAISE EXCEPTION '{diagnosticPrefix}_login_drift' USING ERRCODE = '55000'; END IF;
            """;
    }
}
