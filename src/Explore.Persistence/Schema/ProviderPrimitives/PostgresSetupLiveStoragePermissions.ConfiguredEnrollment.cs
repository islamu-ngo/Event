using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Explore.Application.Settings;
using Explore.Domain;
using Explore.Persistence.Database;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Schema;

public static partial class PostgresSetupLiveStoragePermissions
{
    private const string SetupDrift = "configured_setup_storage_not_ready";
    private sealed record SetupGrant(string Table, string Column, string Privilege);

    // Reuse the production enrollment inventory. Never mirror the live privileges of another login.
    private static HashSet<SetupGrant> SetupGrants(ExploreDbContext context)
    {
        var grants = new HashSet<SetupGrant>();
        var names = context.GetService<ISqlGenerationHelper>();
        void Add(Type type, string privilege, IEnumerable<string> properties)
        {
            var entity = context.Model.FindEntityType(type) ?? throw new InvalidOperationException(SetupDrift);
            var store = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            string table = names.DelimitIdentifier(store.Name, SetupSchema(context, store.Schema));
            foreach (string property in properties)
            {
                var column = entity.FindProperty(property)?.GetColumnName(store)
                    ?? throw new InvalidOperationException(SetupDrift);
                grants.Add(new(table, column, privilege));
            }
        }

        foreach (var source in ExternalTenantEnrollmentInventory.Sources)
        {
            ExternalTenantEnrollmentInventory.RequireModel(context, source);
            Add(source.Entity, "SELECT", source.Read);
            Add(source.Entity, "INSERT", source.Insert);
        }
        foreach (var item in GlobalCompletionStorage)
        {
            Add(item.Type, "SELECT", item.Properties);
            if (item.Insert) Add(item.Type, "INSERT", item.Properties);
        }
        // A pending first sign-in checks for retained moderation evidence without
        // obtaining access to recognition material or the ability to change it.
        Add(typeof(ModerationRecognitionPending), "SELECT", ["SubjectId"]);
        Add(typeof(ModerationRecognitionCaptureItem), "SELECT", ["Id"]);
        Add(typeof(ModerationHostBinding), "SELECT", ["Id"]);
        Add(typeof(TenantStatus), "SELECT", ["Id", "IsActiveState"]);
        // Tracked tenant validation checks every persisted foreign key, including lookups.
        Add(typeof(SettingValueTypeLookup), "SELECT", ["Id"]);
        Add(typeof(ActorType), "SELECT", ["Id"]);
        Add(typeof(AuthenticationProvider), "SELECT", ["Id"]);
        Add(typeof(TenantUserRoleGrant), "SELECT", ["TenantId", "TenantUserId", "RoleId", "RoleScopeId", "RevokedAt"]);
        var roleGrant = context.Model.FindEntityType(typeof(TenantUserRoleGrant))!;
        if (!PostgresTenantCreationPermissions.TryGetGlobalColumns(context, typeof(TenantUserRoleGrant),
            out _, out var insertColumns) || insertColumns.Count == 0)
            throw new InvalidOperationException(SetupDrift);
        string roleTable = names.DelimitIdentifier(roleGrant.GetTableName()!, SetupSchema(context, roleGrant.GetSchema()));
        foreach (var column in insertColumns) grants.Add(new(roleTable, column, "INSERT"));
        Add(typeof(AtprotoIdentity), "SELECT", ["Did", "IsDeleted"]);
        Add(typeof(UserAuthenticationToken), "SELECT", ["TenantId", "UserId", "Provider", "SubjectDid"]);
        Add(typeof(UserAuthenticationToken), "INSERT", [
            "Id", "TenantId", "UserId", "Provider", "SubjectDid", "SessionCiphertext", "EncryptionKeyId",
            "OAuthClientKeyId", "EnvelopeVersion", "ConcurrencyStamp", "PdsHost", "ExpiresAt",
            "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy"
        ]);
        Add(typeof(AtprotoIdentity), "INSERT", [
            "Id", "Did", "ActorId", "DidCustodyTypeId", "Handle", "PdsHost", "SigningKey", "IsActive",
            "IsSuspended", "SuspendedAt", "SuspendedBy", "ModerationReasonCode", "LastResolvedAt", "LastSeenAt",
            "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy", "IsDeleted", "DeletedAt", "DeletedBy", "ConcurrencyStamp"
        ]);
        Add(typeof(InstanceBootstrapState), "SELECT", BootstrapProperties);
        Add(typeof(InstanceBootstrapState), "UPDATE", [
            nameof(InstanceBootstrapState.Status), nameof(InstanceBootstrapState.CompletedAt),
            nameof(InstanceBootstrapState.CompletedByUserId), nameof(InstanceBootstrapState.CompletedIdentityFingerprint)
        ]);
        Add(typeof(SystemSetting), "SELECT", SettingProperties);
        Add(typeof(SystemSetting), "INSERT", SettingProperties);
        Add(typeof(SystemSetting), "UPDATE", SettingUpdates);
        return grants;
    }

    private static string SetupSchema(ExploreDbContext context, string? mapped) =>
        context.GetService<IDbContextOptions>().FindExtension<RelationalNamespaceOptionsExtension>()?.TargetSchema
        ?? mapped ?? "public";

    private static string SetupTenantPolicy<T>(ExploreDbContext context)
    {
        var entity = context.Model.FindEntityType(typeof(T)) ?? throw new InvalidOperationException(SetupDrift);
        string schema = SetupSchema(context, entity.GetSchema());
        var metadata = context.GetTenantTableInventory().Single(table =>
            table.TableName == entity.GetTableName() && (table.Schema ?? schema) == schema);
        var table = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, schema);
        string fingerprint = PostgresTenantRowLevelSecurityModel.BuildPolicyFingerprintPrefix(metadata, schema);
        return $"""
            EXISTS (SELECT 1 FROM relations t WHERE t.oid=pg_catalog.to_regclass({SettingText(table)})
                AND t.relrowsecurity AND t.relforcerowsecurity
                AND EXISTS (SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid=t.oid AND p.polname='tenant_isolation'
                    AND p.polcmd='*' AND p.polpermissive AND p.polroles=ARRAY[0::oid]
                    AND p.polqual IS NOT NULL AND p.polwithcheck IS NOT NULL
                    AND pg_catalog.obj_description(p.oid,'pg_policy')={SettingText(fingerprint)}
                        || pg_catalog.md5(p.polqual::text) || ':' || pg_catalog.md5(p.polwithcheck::text))
                AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid=t.oid AND p.polname<>'tenant_isolation'
                    AND ({ApplicablePolicy})))
            """;
    }

    private const string ApplicablePolicy = """
        0::oid=ANY(p.polroles) OR EXISTS (SELECT 1 FROM unnest(p.polroles) role_id
            WHERE pg_catalog.pg_has_role(r.oid,NULLIF(role_id,0::oid),'MEMBER'))
        """;

    private static string VisibleEvidence<T>(ExploreDbContext context)
    {
        var entity = context.Model.FindEntityType(typeof(T)) ?? throw new InvalidOperationException(SetupDrift);
        string table = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(
            entity.GetTableName()!, SetupSchema(context, entity.GetSchema()));
        // An empty result only proves absence if no row policy can conceal a retained record.
        return $"""
            EXISTS (SELECT 1 FROM relations evidence WHERE evidence.oid=pg_catalog.to_regclass({SettingText(table)})
                AND NOT evidence.relrowsecurity AND NOT evidence.relforcerowsecurity)
            """;
    }

    private static string SetupIdentity(string login) => $"""
        CURRENT_USER=SESSION_USER AND SESSION_USER={SettingText(login)}::name
        AND pg_catalog.current_setting('role') IN ('none',SESSION_USER::text)
        AND pg_catalog.current_setting('session_replication_role')='origin'
        """;

    private sealed record SetupPolicy(string Name, string Operation, char Command, string Condition)
    {
        internal string Stamp => "configured-setup:v1:" + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{Name}\n{Operation}\n{Condition}"))) + ":";
    }

    private static IEnumerable<SetupPolicy> SetupPolicies(ExploreDbContext context, string login)
    {
        var (_, columns) = SettingsSource(context);
        string key = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(columns["SettingKey"]);
        foreach (var (operation, command) in SettingOperations)
        {
            var keys = TrustedSetupSettingsWriter.Keys.Where(value =>
                operation != "UPDATE" || value != InstanceOperatorIdentitySettingKeys.OperatorIdentity);
            string allowed = string.Join(",", keys.Select(value =>
                $"pg_catalog.convert_to({SettingText(value)}::text,'UTF8'::name)"));
            string condition = $"{SetupIdentity(login)} AND {PostgresProvisioningPolicyPermissions.ConfiguredSetupSession} "
                + $"AND pg_catalog.convert_to({key}::text,'UTF8'::name) IN ({allowed})";
            yield return new("configured_enrollment_" + operation.ToLowerInvariant(), operation, command, condition);
        }
    }

    private static string SetupCatalogue(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment, bool installed)
    {
        string login = enrollment.ConfiguredSetupLogin ?? throw new InvalidOperationException(SetupDrift);
        var (settings, _) = SettingsSource(context);
        var grants = SetupGrants(context);
        string rows = string.Join(',', grants.Select(grant =>
            $"(pg_catalog.to_regclass({SettingText(grant.Table)}),{SettingText(grant.Column)},{SettingText(grant.Privilege)})"));
        string policies = string.Join(" AND ", SetupPolicies(context, login).Select(policy => $"""
            EXISTS (SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid=pg_catalog.to_regclass({SettingText(settings)})
                AND p.polname={SettingText(policy.Name)} AND p.polcmd='{policy.Command}' AND p.polpermissive
                AND p.polroles=ARRAY[r.oid]
                AND {(policy.Command == 'a' ? "p.polqual IS NULL" : "p.polqual IS NOT NULL")}
                AND {(policy.Command == 'r' ? "p.polwithcheck IS NULL" : "p.polwithcheck IS NOT NULL")}
                AND pg_catalog.obj_description(p.oid,'pg_policy')={SettingText(policy.Stamp)}
                    || COALESCE(pg_catalog.md5(p.polqual::text),'') || ':' || COALESCE(pg_catalog.md5(p.polwithcheck::text),''))
            """));
        string required = installed ? $"""
            AND ({policies})
            AND ({SettingsDisclosureBinding(login, enrollment.MigratorLogin)})
            AND NOT EXISTS (SELECT * FROM expected EXCEPT SELECT relid,attname,privilege FROM actual)
            AND NOT EXISTS (SELECT 1 FROM relations t WHERE NOT pg_catalog.has_schema_privilege(r.oid,t.relnamespace,'USAGE'))
            """ : "AND NOT EXISTS (SELECT 1 FROM actual)";
        return $"""
            (WITH expected(relid,attname,privilege) AS (VALUES {rows}),
            relations AS (SELECT t.* FROM pg_catalog.pg_class t WHERE t.oid IN (SELECT relid FROM expected)),
            actual AS (SELECT t.oid AS relid,a.attname::text,acl.privilege_type AS privilege,acl.is_grantable,
                acl.grantor=t.relowner AS by_owner,acl.grantee=login.oid AS direct
                FROM relations t JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid
                CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) acl
                JOIN pg_catalog.pg_roles login ON login.rolname={SettingText(login)}
                WHERE (acl.grantee=0 OR pg_catalog.pg_has_role(login.oid,NULLIF(acl.grantee,0::oid),'MEMBER'))
                    AND NOT a.attisdropped)
            SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname={SettingText(login)}
                AND r.rolcanlogin AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls)
                AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m WHERE m.roleid=r.oid)
                AND (SELECT count(*) FROM pg_catalog.pg_auth_members m WHERE m.member=r.oid)={(installed ? 1 : 0)}
                AND (SELECT count(*) FROM relations)={grants.Select(g => g.Table).Distinct(StringComparer.Ordinal).Count()}
                AND ({PostgresExternalTenantEnrollmentPermissions.ConfiguredSetupSources(context, enrollment, installed)})
                AND ({SetupTenantPolicy<TenantUserRoleGrant>(context)})
                AND ({SetupTenantPolicy<UserAuthenticationToken>(context)})
                AND ({VisibleEvidence<ModerationRecognitionPending>(context)})
                AND ({VisibleEvidence<ModerationRecognitionCaptureItem>(context)})
                AND ({VisibleEvidence<ModerationHostBinding>(context)})
                AND NOT EXISTS (SELECT 1 FROM relations t WHERE t.relkind<>'r' OR t.relpersistence<>'p' OR t.relispartition
                    OR EXISTS (SELECT 1 FROM pg_catalog.pg_inherits WHERE inhrelid=t.oid OR inhparent=t.oid)
                    OR EXISTS (SELECT 1 FROM pg_catalog.pg_rewrite WHERE ev_class=t.oid)
                    OR t.relowner<>(SELECT oid FROM pg_catalog.pg_roles WHERE rolname={SettingText(enrollment.MigratorLogin)})
                    OR pg_catalog.has_schema_privilege(r.oid,t.relnamespace,'CREATE')
                    OR pg_catalog.has_table_privilege(r.oid,t.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                    OR {PostgresPrivilegeGuard.MaintainPrivilegeSql("r.oid", "t.oid", false)})
                AND NOT EXISTS (SELECT 1 FROM actual WHERE is_grantable OR NOT by_owner OR NOT direct)
                AND NOT EXISTS (SELECT relid,attname,privilege FROM actual EXCEPT SELECT * FROM expected)
                AND EXISTS (SELECT 1 FROM relations t WHERE t.oid=pg_catalog.to_regclass({SettingText(settings)})
                    AND t.relrowsecurity AND t.relforcerowsecurity)
                AND (SELECT count(*) FROM pg_catalog.pg_policy p WHERE p.polrelid=pg_catalog.to_regclass({SettingText(settings)})
                    AND ({ApplicablePolicy} OR p.polname LIKE 'configured_enrollment_%'))={(installed ? SettingOperations.Length : 0)}
                {required}))
            """;
    }

    private static async Task InstallConfiguredSetupAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        Action requireOriginal, CancellationToken token)
    {
        if (enrollment.ConfiguredSetupLogin is not { } login) return;
        async Task<bool> Matches(bool installed)
        {
            requireOriginal();
            var valid = await SettingsScalar(context, "SELECT " + SetupCatalogue(context, enrollment, installed), token);
            requireOriginal();
            return valid is true;
        }

        if (await Matches(installed: true)) return;
        if (!await Matches(installed: false)) throw new InvalidOperationException(SetupDrift);

        // DDL cannot bind role or column identifiers as values. Use only provider-delimited
        // identifiers, compiled operations and escaped literals, without composite formatting.
        async Task InstallAsync(string statement)
        {
            requireOriginal();
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = statement;
            await command.ExecuteNonQueryAsync(token);
            requireOriginal();
        }

        var names = context.GetService<ISqlGenerationHelper>();
        string role = names.DelimitIdentifier(login);
        var (settings, _) = SettingsSource(context);
        string schema = SetupSchema(context, context.Model.FindEntityType(typeof(SystemSetting))!.GetSchema());
        await InstallAsync($"GRANT USAGE ON SCHEMA {names.DelimitIdentifier(schema)} TO {role}");
        await InstallAsync(
            $"GRANT {names.DelimitIdentifier(PostgresDiscoveryDisclosureContract.RuntimeRole)} TO {role} WITH INHERIT TRUE, SET FALSE, ADMIN FALSE");
        foreach (var group in SetupGrants(context).GroupBy(grant => (grant.Table, grant.Privilege)))
        {
            string columns = string.Join(',', group.Select(grant => names.DelimitIdentifier(grant.Column)));
            await InstallAsync($"GRANT {group.Key.Privilege} ({columns}) ON {group.Key.Table} TO {role}");
        }
        foreach (var policy in SetupPolicies(context, login))
        {
            string name = names.DelimitIdentifier(policy.Name);
            string clause = (policy.Command == 'a' ? "" : $"USING ({policy.Condition}) ")
                + (policy.Command == 'r' ? "" : $"WITH CHECK ({policy.Condition})");
            await InstallAsync($"CREATE POLICY {name} ON {settings} FOR {policy.Operation} TO {role} {clause}");
            string hash = await SettingsScalar(context, $"""
                SELECT COALESCE(pg_catalog.md5(p.polqual::text),'') || ':' || COALESCE(pg_catalog.md5(p.polwithcheck::text),'')
                FROM pg_catalog.pg_policy p WHERE p.polrelid=pg_catalog.to_regclass({SettingText(settings)})
                    AND p.polname={SettingText(policy.Name)}
                """, token) as string ?? throw new InvalidOperationException(SetupDrift);
            await InstallAsync($"COMMENT ON POLICY {name} ON {settings} IS {SettingText(policy.Stamp + hash)}");
        }
        if (!await Matches(installed: true)) throw new InvalidOperationException(SetupDrift);
    }

    private static string ConfiguredSetupReady(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment)
    {
        string login = enrollment.ConfiguredSetupLogin ?? throw new UnauthorizedAccessException(SetupDrift);
        return $"({SetupIdentity(login)}) AND ({SetupCatalogue(context, enrollment, installed: true)})"
            + $" AND ({PostgresProvisioningPolicyPermissions.CompleteCataloguePredicate(context, enrollment)})";
    }

    internal static DbCommand CreateConfiguredSetupReadiness(DbConnection connection, ExploreDbContext context,
        PostgresNativeQueueEnrollment enrollment)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT " + ConfiguredSetupReady(context, enrollment);
        return command;
    }

    internal static async Task RequireConfiguredSetupCurrentAsync(ExploreDbContext context,
        PostgresNativeQueueEnrollment enrollment, CancellationToken token)
    {
        context.RequireBoundTenantLease();
        if (context.SetupOwner is null || context.TenantFilterTenantId is not { } tenant || tenant == Guid.Empty
            || context.IsTenantFilterBypassed || System.Transactions.Transaction.Current is not null
            || context.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new UnauthorizedAccessException(SetupDrift);
        var sql = $"SELECT ({ConfiguredSetupReady(context, enrollment)}) AND ({PostgresProvisioningPolicyPermissions.ConfiguredSetupSession})"
            + $" AND pg_catalog.current_setting('app.current_tenant_id',true)={SettingText(tenant.ToString("D"))}";
        if (await SettingsScalar(context, sql, token) is not true)
            throw new UnauthorizedAccessException(SetupDrift);
        context.ValidateTenantLease();
    }
}
