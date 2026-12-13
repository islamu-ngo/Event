using Explore.Domain;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using static Explore.Persistence.Security.PostgresContractAttestationSql;

namespace Explore.Persistence.Schema;

/// <summary>Installs fixed column grants. No routines or Runtime grants are created for tag mutations.</summary>
internal static partial class PostgresEventTagPermissions
{
    private static readonly Dictionary<Type, HashSet<string>> ReadColumns = new()
    {
        [typeof(EventTags)] = ["Id", "TenantId", "EventId", "TagId", "ConcurrencyStamp",
            "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy"],
        [typeof(Event)] = ["Id", "TenantId", "IsDeleted", "ActorId"],
        [typeof(Tag)] = ["Id", "TenantId"],
        [typeof(TenantUser)] = ["TenantId", "UserId", "StatusId", "IsDeleted"],
        [typeof(EventDiscoveryRevision)] = ["TenantId", "DisclosureEpoch"]
    };

    private sealed record Grant(Type Entity, string Privilege, string[] Properties);

    private static IEnumerable<Grant> Grants()
    {
        foreach (var (entity, properties) in ReadColumns)
            yield return new(entity, "SELECT", properties.Order(StringComparer.Ordinal).ToArray());
        yield return new(typeof(EventTags), "INSERT", ReadColumns[typeof(EventTags)].Order(StringComparer.Ordinal).ToArray());
        yield return new(typeof(EventTags), "UPDATE", ["EventId", "TagId", "ConcurrencyStamp", "UpdatedAt", "UpdatedBy"]);
        yield return new(typeof(EventTags), "DELETE", []);
        yield return new(typeof(EventDiscoveryRevision), "UPDATE", ["DisclosureEpoch"]);
    }

    internal static async Task ApplyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        CancellationToken cancellationToken)
    {
        enrollment.Validate();
        var login = enrollment.EventTagMutationLogin ?? throw new InvalidOperationException("event_tag_login_required");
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

    internal static async Task RequireReadyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        CancellationToken cancellationToken)
    {
        context.RequireBoundTenantLease();
        if (!context.IsEventTagMutationOwner || context.IsTenantFilterBypassed
            || context.TenantFilterTenantId is not { } tenantId || tenantId == Guid.Empty
            || context.Database.CurrentTransaction is null || enrollment.EventTagMutationLogin is not { } login)
            throw new UnauthorizedAccessException("event_tag_original_owner_required");
        var names = new HumanPrincipalSourceSql(context);
        string verification = $"""
            DO $admission$
            BEGIN
                {CheckSession(login)}
                IF pg_catalog.current_setting('transaction_isolation') <> 'serializable'
                    OR NULLIF(pg_catalog.current_setting('app.current_tenant_id',true),'')::uuid IS DISTINCT FROM '{tenantId:D}'::uuid
                THEN RAISE EXCEPTION 'event_tag_session_mismatch' USING ERRCODE = '42501'; END IF;
                {CheckStorage(context, names, enrollment)}
                {CheckLogin(names, login, allowEmpty: false)}
            END $admission$;
            """;
        await context.Database.ExecuteSqlRawAsync(EscapeFormatBraces(verification), cancellationToken);
    }

    // ExecuteSqlRaw processes composite format placeholders even in quoted role names.
    private static string EscapeFormatBraces(string sql) =>
        sql.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    private static string CheckSession(string login) => $"""
        IF current_user <> session_user OR session_user <> {Text(login)}
            OR pg_catalog.current_setting('role') NOT IN ('none', session_user::text)
            OR pg_catalog.current_setting('session_replication_role') <> 'origin'
        THEN RAISE EXCEPTION 'event_tag_session_mismatch' USING ERRCODE = '42501'; END IF;
        """;

    private static string CheckStorage(ExploreDbContext context, HumanPrincipalSourceSql names,
        PostgresNativeQueueEnrollment enrollment) => $"""
        {EventReadProjectionSql.PublicSourceGuard(context, names, ReadColumns, enrollment.MigratorLogin, "event_tag")}
        {EventReadProjectionSql.RuntimeCallerPrivilegeGuard(context, names, [typeof(EventTags)], enrollment, "event_tag")}
        {AssignmentRelationships(names)}
        """;

    // PostgreSQL exposes table and column grants separately. Compare the live ACL with
    // the same declarations that produced GRANT, including the grantor and grant option.
    private static string CheckLogin(HumanPrincipalSourceSql names, string login, bool allowEmpty)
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
                    WHERE policy.polrelid IN ({string.Join(",", ReadColumns.Keys.Select(type => Text(names.Table(type)) + "::regclass"))})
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
            THEN RAISE EXCEPTION 'event_tag_login_drift' USING ERRCODE = '55000'; END IF;
            """;
    }
}
