using Explore.Domain;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Explore.Persistence.Schema;

/// <summary>Fixed, bounded reads through forced RLS. Only a non-login function owner can read across tenants.</summary>
public static class PostgresOrganizerPaymentReadContract
{
    private const string Reader = "event_organizer_payment_bounded_owner";
    private static string Schema(ExploreDbContext db) => db.GetService<IDbContextOptions>().FindExtension<Database.RelationalNamespaceOptionsExtension>()?.TargetSchema
        ?? db.Model.FindEntityType(typeof(OrganizerPaymentProviderConnection))!.GetSchema() ?? "public";
    internal static string Name(ExploreDbContext db, string name) => db.GetService<ISqlGenerationHelper>().DelimitIdentifier(name, Schema(db));

    internal static Task<bool> HasConflictAsync(ExploreDbContext db, string provider, string platform, string account, Guid? allowed, CancellationToken token) =>
        db.Database.SqlQueryRaw<bool>($"SELECT {Name(db, "organizer_binding_conflict")}(@provider,@platform,@account,@allowed) AS \"Value\"",
            new NpgsqlParameter("provider", provider), new NpgsqlParameter("platform", platform), new NpgsqlParameter("account", account),
            new NpgsqlParameter("allowed", NpgsqlDbType.Uuid) { Value = (object?)allowed ?? DBNull.Value }).SingleAsync(token);

    public static async Task ApplyAsync(ExploreDbContext db, PostgresNativeQueueEnrollment enrollment, CancellationToken token = default)
    {
        if (!db.Database.IsNpgsql()) return;
        db.RequireBoundTenantLease();
        enrollment.Validate();
        var names = db.GetService<ISqlGenerationHelper>();
        string table = Name(db, db.Model.FindEntityType(typeof(OrganizerPaymentProviderConnection))!.GetTableName()!);
        string schema = names.DelimitIdentifier(Schema(db));
        string runtime = names.DelimitIdentifier(enrollment.RuntimeLogin), global = names.DelimitIdentifier(enrollment.GlobalLogin);
        string currency = Name(db, db.Model.FindEntityType(typeof(OrganizerPaymentProviderConnectionSupportedCurrency))!.GetTableName()!);
        string conflict = Name(db, "organizer_binding_conflict"), route = Name(db, "organizer_webhook_route"), due = Name(db, "organizer_due_keys");
        await using var tx = await db.Database.BeginTransactionAsync(token);
        if (!await PostgresGlobalReadPermissionsHelper.IsTrueAsync(db, PostgresGlobalReadPermissionsHelper.IdentitySql(enrollment.MigratorLogin), token))
            throw new InvalidOperationException("organizer_read_installer_identity");
        string sql = $"""
            DO $install$ BEGIN
                IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname='{Reader}') THEN
                    CREATE ROLE {Reader} NOLOGIN NOINHERIT NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB NOREPLICATION;
                END IF;
                IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname='{Reader}' AND NOT (rolcanlogin OR rolinherit OR rolsuper OR rolbypassrls OR rolcreaterole OR rolcreatedb OR rolreplication))
                    OR EXISTS (SELECT FROM pg_catalog.pg_auth_members WHERE roleid='{Reader}'::regrole OR member='{Reader}'::regrole) THEN
                    RAISE EXCEPTION 'organizer_read_role_drift';
                END IF;
            END $install$;
            GRANT USAGE, CREATE ON SCHEMA {schema} TO {Reader};
            GRANT SELECT (tenant_id,id,provider_code,connect_platform_id,external_account_id,is_deleted,status_id,last_readiness_observed_at,created_at)
                ON {table} TO {Reader};
            DROP POLICY IF EXISTS organizer_bounded_read ON {table};
            CREATE POLICY organizer_bounded_read ON {table} FOR SELECT TO {Reader} USING (true);
            CREATE OR REPLACE FUNCTION {conflict}(p text, platform text, account text, allowed uuid) RETURNS boolean
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $fn$
                SELECT EXISTS (SELECT FROM {table} c WHERE c.provider_code=p AND c.connect_platform_id=platform AND c.external_account_id=account
                    AND NOT (allowed IS NOT NULL AND c.id=allowed AND c.tenant_id IS NOT DISTINCT FROM nullif(current_setting('app.current_tenant_id',true),'')::uuid
                        AND NOT c.is_deleted AND c.status_id NOT IN ({(int)Explore.Domain.Enums.OrganizerPaymentProviderConnectionStatusEnum.Disabled},{(int)Explore.Domain.Enums.OrganizerPaymentProviderConnectionStatusEnum.Replaced})))
            $fn$;
            CREATE OR REPLACE FUNCTION {route}(p text, account text) RETURNS TABLE (tenant uuid, matches bigint)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $fn$
                SELECT CASE WHEN count(*)=1 THEN (array_agg(h.tenant_id))[1] END, count(*) FROM
                    (SELECT tenant_id FROM {table} WHERE provider_code=p AND external_account_id=account ORDER BY created_at,id LIMIT 2) h
            $fn$;
            CREATE OR REPLACE FUNCTION {due}(cutoff timestamptz, batch integer) RETURNS TABLE ("TenantId" uuid, "Id" uuid)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $fn$
                SELECT tenant_id,id FROM {table} WHERE NOT is_deleted AND status_id IN ({(int)Explore.Domain.Enums.OrganizerPaymentProviderConnectionStatusEnum.PendingOnboarding},{(int)Explore.Domain.Enums.OrganizerPaymentProviderConnectionStatusEnum.Restricted})
                    AND (last_readiness_observed_at IS NULL OR last_readiness_observed_at<cutoff)
                    ORDER BY last_readiness_observed_at NULLS FIRST,created_at,id LIMIT CASE WHEN batch BETWEEN 1 AND 100 THEN batch ELSE 0 END
            $fn$;
            ALTER FUNCTION {conflict}(text,text,text,uuid) OWNER TO {Reader};
            ALTER FUNCTION {route}(text,text) OWNER TO {Reader};
            ALTER FUNCTION {due}(timestamptz,integer) OWNER TO {Reader};
            REVOKE CREATE ON SCHEMA {schema} FROM {Reader};
            REVOKE ALL ON FUNCTION {conflict}(text,text,text,uuid), {route}(text,text), {due}(timestamptz,integer) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION {conflict}(text,text,text,uuid) TO {runtime};
            GRANT EXECUTE ON FUNCTION {route}(text,text), {due}(timestamptz,integer) TO {global};
            DO $writer$ BEGIN
                IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname='event_organizer_readiness_writer') THEN
                    CREATE ROLE event_organizer_readiness_writer NOLOGIN NOINHERIT NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB NOREPLICATION;
                END IF;
                IF EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname='event_organizer_readiness_writer' AND (rolcanlogin OR rolinherit OR rolsuper OR rolbypassrls OR rolcreaterole OR rolcreatedb OR rolreplication)) THEN
                    RAISE EXCEPTION 'organizer_writer_role_drift';
                END IF;
                IF EXISTS (SELECT FROM pg_catalog.pg_auth_members m WHERE m.member='event_organizer_readiness_writer'::regrole
                    OR (m.roleid='event_organizer_readiness_writer'::regrole AND
                        (m.member<>{PostgresGlobalReadPermissionsHelper.Text(enrollment.GlobalLogin)}::regrole OR m.inherit_option OR m.admin_option OR NOT m.set_option))) THEN
                    RAISE EXCEPTION 'organizer_writer_membership_drift';
                END IF;
            END $writer$;
            GRANT USAGE ON SCHEMA {schema} TO event_organizer_readiness_writer;
            GRANT SELECT ON {table},{currency} TO event_organizer_readiness_writer;
            GRANT UPDATE (merchant_country_code,charge_capability_state_id,requirements_state_id,last_readiness_observed_at,last_readiness_evidence_revision,status_id,concurrency_stamp,updated_at,updated_by)
                ON {table} TO event_organizer_readiness_writer;
            GRANT INSERT, DELETE ON {currency} TO event_organizer_readiness_writer;
            GRANT event_organizer_readiness_writer TO {global} WITH INHERIT FALSE, SET TRUE, ADMIN FALSE;
            DO $verify$ BEGIN
                IF pg_has_role({PostgresGlobalReadPermissionsHelper.Text(enrollment.RuntimeLogin)},'event_organizer_readiness_writer','MEMBER')
                    OR has_any_column_privilege({PostgresGlobalReadPermissionsHelper.Text(enrollment.GlobalLogin)}, {PostgresGlobalReadPermissionsHelper.Text(table)}, 'SELECT')
                    OR has_function_privilege({PostgresGlobalReadPermissionsHelper.Text(enrollment.RuntimeLogin)}, {PostgresGlobalReadPermissionsHelper.Text(route + "(text,text)")}, 'EXECUTE')
                    OR has_function_privilege({PostgresGlobalReadPermissionsHelper.Text(enrollment.RuntimeLogin)}, {PostgresGlobalReadPermissionsHelper.Text(due + "(timestamptz,integer)")}, 'EXECUTE') THEN
                    RAISE EXCEPTION 'organizer_bounded_purpose_drift';
                END IF;
            END $verify$;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, token);
        await tx.CommitAsync(token);
    }
}
