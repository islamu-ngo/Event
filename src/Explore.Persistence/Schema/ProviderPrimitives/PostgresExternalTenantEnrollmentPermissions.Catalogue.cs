using Explore.Persistence.Database;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using SourceColumn = Explore.Persistence.Security.PostgresContractAttestationSql.SourceColumn;

namespace Explore.Persistence.Schema;

public static partial class PostgresExternalTenantEnrollmentPermissions
{
    /// <summary>Pure declared columns for intersecting owners; never derives authority from installed ACLs.</summary>
    internal static IReadOnlyList<(string Column, string Privilege)> RuntimeColumns(ExploreDbContext context, Type type) =>
        Sources(context).SingleOrDefault(source => source.Type == type)?.Own
            .Select(grant => (grant.Column, grant.Privilege)).ToArray() ?? [];

    internal static bool Includes(Type type) =>
        ExternalTenantEnrollmentInventory.Sources.Any(source => source.Entity == type);

    /// <summary>A leaf catalogue proof: no executable guard or composed permission owner is called here.</summary>
    internal static string OptionalCataloguePredicate(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment)
    {
        var sources = Sources(context);
        string catalogue = Catalogue(context, sources, enrollment, complete: false);
        string schemas = string.Join(" AND ", sources.Select(source => source.Schema).Distinct(StringComparer.Ordinal)
            .Select(schema => $"pg_catalog.has_schema_privilege({Role(enrollment.RuntimeLogin)},pg_catalog.to_regnamespace({Text(schema)}),'USAGE')"));
        return $"(({catalogue}) AND ((({RequiredGrants(sources, enrollment)}) AND ({schemas})) OR ({Absent(sources, enrollment)})))";
    }

    // Baseline grants can coexist with enrollment but cannot stand in for its own grants.
    private static string RequiredGrants(Source[] sources, PostgresNativeQueueEnrollment enrollment)
    {
        var rows = from source in sources
                   from grant in source.Own
                   select $"({Text(source.Table)},{Text(grant.Column)},{Text(grant.Privilege)})";
        return $"""
            NOT EXISTS (SELECT 1 FROM (VALUES {string.Join(',', rows)}) required(relation,column_name,privilege)
                WHERE NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a
                    CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) acl
                    WHERE a.attrelid=pg_catalog.to_regclass(required.relation) AND a.attname=required.column_name
                        AND acl.grantee={Role(enrollment.RuntimeLogin)} AND acl.grantor={Role(enrollment.MigratorLogin)}
                        AND acl.privilege_type=required.privilege AND NOT acl.is_grantable))
            """;
    }

    /// <summary>Shares a leaf inside one SQL expression, never an observed result across statements or role changes.</summary>
    internal static string ComposeCataloguePredicate(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        string? catalogueReference, Func<string, string> predicate)
    {
        if (catalogueReference is not null)
            return predicate(catalogueReference);

        return $"""
            (WITH external_enrollment_catalogue AS MATERIALIZED
                (SELECT ({OptionalCataloguePredicate(context, enrollment)}) AS ready)
            SELECT ({predicate("(SELECT ready FROM external_enrollment_catalogue)")}))
            """;
    }

    internal static string RuntimeColumnPredicate(ExploreDbContext context, Type type, string runtimeLogin,
        string roleOid, string relationOid, string columnName, string privilege)
    {
        var source = Sources(context).SingleOrDefault(value => value.Type == type);
        if (source is null || source.Own.Length == 0) return "false";
        string allowed = string.Join(" OR ", source.Own.Select(grant =>
            $"({columnName}={Text(grant.Column)} AND {privilege}={Text(grant.Privilege)})"));
        return $"""
            ({roleOid}={Role(runtimeLogin)} AND {relationOid}=pg_catalog.to_regclass({Text(source.Table)})
                AND ({allowed})
                AND EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a_owned
                    JOIN pg_catalog.pg_class t_owned ON t_owned.oid=a_owned.attrelid
                    CROSS JOIN LATERAL pg_catalog.aclexplode(a_owned.attacl) acl_owned
                    WHERE a_owned.attrelid={relationOid} AND a_owned.attname={columnName} AND a_owned.attnum>0
                        AND acl_owned.grantee={roleOid} AND acl_owned.grantor=t_owned.relowner
                        AND acl_owned.privilege_type={privilege} AND NOT acl_owned.is_grantable)
                AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a_public
                    CROSS JOIN LATERAL pg_catalog.aclexplode(a_public.attacl) acl_public
                    WHERE a_public.attrelid={relationOid} AND a_public.attname={columnName}
                        AND acl_public.grantee=0 AND acl_public.privilege_type={privilege}))
            """;
    }

    private static string Absent(Source[] sources, PostgresNativeQueueEnrollment enrollment) =>
        string.Join(" AND ", sources.Select(source =>
        {
            var addition = source.Own.Except(source.Baseline).ToArray();
            if (addition.Length == 0) return "true";
            return $"""
                NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a
                    CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) acl
                    WHERE a.attrelid=pg_catalog.to_regclass({Text(source.Table)})
                        AND acl.grantee={Role(enrollment.RuntimeLogin)}
                        AND ({string.Join(" OR ", addition.Select(grant => $"(a.attname={Text(grant.Column)} AND acl.privilege_type={Text(grant.Privilege)})"))}))
                """;
        }));

    private static string Catalogue(ExploreDbContext context, Source[] sources, PostgresNativeQueueEnrollment enrollment, bool complete)
    {
        enrollment.Validate();
        string expected = string.Join(',', sources.SelectMany(source => source.Own.Concat(source.Baseline).Distinct()
            .Select(grant => $"({Text(source.Table)},{Text(grant.Column)},{Text(grant.Privilege)})")));
        string tables = "ARRAY[" + string.Join(',', sources.Select(source => Text(source.Table))) + "]::text[]";
        string required = complete ? RequiredGrants(sources, enrollment) : "true";
        return $"""
            COALESCE((WITH RECURSIVE expected(relation,column_name,privilege) AS (VALUES {expected}),
            member_oids(oid) AS (
                SELECT principal.oid FROM pg_catalog.pg_roles principal WHERE principal.oid={Role(enrollment.RuntimeLogin)}
                UNION
                SELECT edge.roleid FROM member_oids current_member
                JOIN pg_catalog.pg_auth_members edge ON edge.member=current_member.oid),
            members AS MATERIALIZED (SELECT r.* FROM member_oids m JOIN pg_catalog.pg_roles r ON r.oid=m.oid)
            SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE oid={Role(enrollment.RuntimeLogin)} AND rolcanlogin)
                AND EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE oid={Role(enrollment.MigratorLogin)} AND rolcanlogin)
                AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members WHERE roleid={Role(enrollment.RuntimeLogin)})
                AND NOT pg_catalog.pg_has_role({Role(enrollment.RuntimeLogin)},{Role(enrollment.GlobalLogin)},'MEMBER')
                AND NOT pg_catalog.pg_has_role({Role(enrollment.GlobalLogin)},{Role(enrollment.RuntimeLogin)},'MEMBER')
                AND NOT EXISTS (SELECT 1 FROM members r WHERE r.rolsuper OR r.rolbypassrls OR r.rolcreatedb
                    OR r.rolcreaterole OR r.rolreplication
                    OR EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend pin
                        WHERE pin.classid='pg_catalog.pg_authid'::regclass AND pin.objid=r.oid AND pin.deptype='p')
                    OR EXISTS (SELECT 1 FROM unnest({tables}) target(relation)
                        JOIN pg_catalog.pg_class t ON t.oid=pg_catalog.to_regclass(target.relation)
                        WHERE r.oid=t.relowner OR pg_catalog.has_schema_privilege(r.oid,t.relnamespace,'CREATE')
                            OR pg_catalog.has_table_privilege(r.oid,t.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                            OR {PostgresPrivilegeGuard.MaintainPrivilegeSql("r.oid", "t.oid", false)}))
                AND NOT EXISTS (SELECT 1 FROM unnest({tables}) target(relation)
                    JOIN pg_catalog.pg_class t ON t.oid=pg_catalog.to_regclass(target.relation)
                    JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid
                    CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) acl
                    WHERE a.attnum<>0 AND NOT a.attisdropped AND a.attacl IS NOT NULL
                        AND (acl.grantee=0 OR acl.grantee IN (SELECT m.oid FROM members m))
                        AND NOT (acl.grantee={Role(enrollment.RuntimeLogin)} AND a.attnum>0
                            AND acl.grantor={Role(enrollment.MigratorLogin)} AND NOT acl.is_grantable
                            AND EXISTS (SELECT 1 FROM expected e WHERE e.relation=target.relation
                                AND e.column_name=a.attname AND e.privilege=acl.privilege_type)))
                AND ({required})
                AND ({string.Join(" AND ", sources.Select(source => SourcePredicate(context, source, enrollment.MigratorLogin, enrollment.RuntimeLogin, complete)))})),false)
            """;
    }

    private static Source[] Sources(ExploreDbContext context) =>
        ExternalTenantEnrollmentInventory.Sources.Select(item =>
        {
            ExternalTenantEnrollmentInventory.RequireModel(context, item);
            var entity = context.Model.FindEntityType(item.Entity)!;
            string name = entity.GetTableName()!;
            string schema = context.GetService<IDbContextOptions>().FindExtension<RelationalNamespaceOptionsExtension>()?.TargetSchema
                ?? entity.GetSchema() ?? "public";
            var store = StoreObjectIdentifier.Table(name, entity.GetSchema());
            var columns = entity.GetProperties().ToDictionary(property => property.Name,
                property => new SourceColumn(property.GetColumnName(store)!, property.GetRelationalTypeMapping().StoreType, !property.IsNullable),
                StringComparer.Ordinal);
            Grant[] own = [.. item.Read.Select(property => new Grant(columns[property].Name, "SELECT")),
                .. item.Insert.Select(property => new Grant(columns[property].Name, "INSERT"))];
            PostgresTenantMembershipMutationPermissions.TryGetRuntimeColumns(context, item.Entity, out var membershipRead, out var membershipUpdate, out _);
            PostgresActorOwnershipReadPermissions.TryGetRuntimeReadColumns(context, item.Entity, out var ownershipRead);
            Grant[] baseline = [.. membershipRead.Concat(ownershipRead)
                    .Concat(PostgresTenantApiKeyStoragePermissions.RuntimeParentReadColumns(context, item.Entity))
                    .Distinct().Select(column => new Grant(column, "SELECT")),
                .. membershipUpdate.Select(column => new Grant(column, "UPDATE"))];
            return new Source(item.Entity, schema, name, context.GetService<ISqlGenerationHelper>().DelimitIdentifier(name, schema),
                columns, own, baseline);
        }).ToArray();

    private sealed record Grant(string Column, string Privilege);
    private sealed record Source(Type Type, string Schema, string Name, string Table,
        Dictionary<string, SourceColumn> Columns, Grant[] Own, Grant[] Baseline);
}
