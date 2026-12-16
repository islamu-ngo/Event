using Explore.Domain;
using Explore.Persistence.Security;
using static Explore.Persistence.Security.PostgresContractAttestationSql;

namespace Explore.Persistence.Schema;

internal static partial class PostgresEventTagPermissions
{
    // The command's duplicate check cannot replace a live unique index under concurrent writes.
    private static string AssignmentRelationships(HumanPrincipalSourceSql names)
    {
        string assignmentTable = Text(names.Table(typeof(EventTags)));
        string tenantColumn = Text(names.ColumnName(typeof(EventTags), nameof(EventTags.TenantId)));
        string eventColumn = Text(names.ColumnName(typeof(EventTags), nameof(EventTags.EventId)));
        string tagColumn = Text(names.ColumnName(typeof(EventTags), nameof(EventTags.TagId)));
        return $"""
            IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_index assignment_index
                WHERE assignment_index.indrelid = {assignmentTable}::regclass
                    AND assignment_index.indisunique AND assignment_index.indisvalid
                    AND assignment_index.indisready AND assignment_index.indimmediate
                    AND assignment_index.indpred IS NULL AND assignment_index.indexprs IS NULL
                    AND ARRAY(
                        SELECT attribute.attname
                        FROM pg_catalog.unnest(assignment_index.indkey::smallint[]) WITH ORDINALITY AS indexed(number,position)
                        JOIN pg_catalog.pg_attribute attribute ON attribute.attrelid = assignment_index.indrelid
                            AND attribute.attnum = indexed.number
                        WHERE indexed.position <= assignment_index.indnkeyatts ORDER BY indexed.position
                    ) = ARRAY[{tenantColumn},{eventColumn},{tagColumn}]::name[])
            THEN RAISE EXCEPTION 'event_tag_unique_index_drift' USING ERRCODE = '55000'; END IF;
            {RequireTenantForeignKey(typeof(Event), eventColumn)}
            {RequireTenantForeignKey(typeof(Tag), tagColumn)}
            """;

        string RequireTenantForeignKey(Type parentType, string assignmentParentColumn)
        {
            string parentTable = Text(names.Table(parentType));
            string parentTenant = Text(names.ColumnName(parentType, "TenantId"));
            string parentId = Text(names.ColumnName(parentType, "Id"));
            return $"""
                IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint foreign_key
                    WHERE foreign_key.contype = 'f' AND foreign_key.convalidated AND NOT foreign_key.condeferrable
                        AND foreign_key.confmatchtype = 's' AND foreign_key.confupdtype = 'a' AND foreign_key.confdeltype = 'c'
                        AND foreign_key.conrelid = {assignmentTable}::regclass
                        AND foreign_key.confrelid = {parentTable}::regclass
                        AND {ColumnNames("foreign_key.conrelid", "foreign_key.conkey")}
                            = ARRAY[{tenantColumn},{assignmentParentColumn}]::name[]
                        AND {ColumnNames("foreign_key.confrelid", "foreign_key.confkey")}
                            = ARRAY[{parentTenant},{parentId}]::name[]
                        AND EXISTS (SELECT 1 FROM pg_catalog.pg_trigger enforcement WHERE enforcement.tgconstraint = foreign_key.oid)
                        AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_trigger enforcement
                            WHERE enforcement.tgconstraint = foreign_key.oid AND enforcement.tgenabled NOT IN ('O','A')))
                THEN RAISE EXCEPTION 'event_tag_tenant_foreign_key_drift' USING ERRCODE = '55000'; END IF;
                """;
        }

        static string ColumnNames(string relation, string columnNumbers) => $"""
            ARRAY(SELECT attribute.attname FROM pg_catalog.unnest({columnNumbers}) WITH ORDINALITY AS required(number,position)
                JOIN pg_catalog.pg_attribute attribute ON attribute.attrelid = {relation}
                    AND attribute.attnum = required.number ORDER BY required.position)
            """;
    }
}
