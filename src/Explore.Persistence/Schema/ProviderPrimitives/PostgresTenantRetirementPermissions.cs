using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Explore.Domain;
using Explore.Domain.Interfaces;
using Explore.Persistence.Database;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Explore.Persistence.Schema;

/// <summary>Fixed storage rights for the existing C# human tenant-retirement owner.</summary>
public static class PostgresTenantRetirementPermissions
{
    private const string Policy = "tenant_retirement_storage";
    private const string Stamp = "tenant-retirement-storage:v1:";
    private const string NotReady = "tenant_retirement_permissions_not_ready";
    private static readonly Source[] Sources =
    [
        new(typeof(Tenant), [], [], [nameof(Tenant.Id)], true, true),
        new(typeof(EventSeries), [nameof(EventSeries.TenantId), nameof(EventSeries.FeaturedImageId)], [], [], false),
        new(typeof(StorageObject), [], [], [nameof(StorageObject.ConcurrencyStamp)], false, true),
        new(typeof(EventDiscoveryAlias), [nameof(ITenantEntity.TenantId)], [], [], true),
        new(typeof(EventDiscoveryIdentity), [nameof(ITenantEntity.TenantId)], [], [], true),
        new(typeof(EventDiscoveryRevision), [nameof(ITenantEntity.TenantId)], [], [], true),
        new(typeof(EventDiscoverySnapshotItem), [nameof(ITenantEntity.TenantId)], [], [], true),
        new(typeof(EventDiscoverySnapshot), [nameof(ITenantEntity.TenantId)], [], [], true),
        new(typeof(EventDiscoverySnapshotReservation), [nameof(ITenantEntity.TenantId)],
            [nameof(ITenantEntity.TenantId)], [nameof(ITenantEntity.TenantId)], true)
    ];

    public static async Task ApplyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(enrollment);
        if (!context.Database.IsNpgsql()) return;
        enrollment.Validate();
        await using var owned = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        var transaction = context.Database.CurrentTransaction!;
        string savepoint = "tenant_retirement_permissions_" + Guid.CreateVersion7().ToString("N");
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        try
        {
            if (await ScalarAsync(context, $"SELECT {SessionSql(enrollment.MigratorLogin)}",
                    cancellationToken) is not true)
                throw new UnauthorizedAccessException("tenant_retirement_installer_wrong_identity");
            bool complete = await ScalarAsync(context,
                "SELECT " + ReadySql(context, enrollment.TenantRetirementLogin), cancellationToken) is true;
            if (!complete)
            {
                if (await ScalarAsync(context, "SELECT " + Privileges(context, enrollment.TenantRetirementLogin, false)
                        + " AND " + Policies(context, enrollment.TenantRetirementLogin, false), cancellationToken) is not true)
                    throw new InvalidOperationException("tenant_retirement_permissions_drift");
                string login = Names(context).DelimitIdentifier(enrollment.TenantRetirementLogin);
                foreach (var source in Sources)
                {
                    var entity = context.Model.FindEntityType(source.Type)!;
                    await ExecuteAsync(context, $"GRANT USAGE ON SCHEMA {Names(context).DelimitIdentifier(entity.GetSchema()!)} TO {login}",
                        cancellationToken);
                    foreach (var (columns, privilege) in new[]
                    {
                        (Columns(context, source, true), "SELECT"),
                        (source.Insert, "INSERT"),
                        (source.Update, "UPDATE")
                    })
                        if (columns.Length != 0)
                            await ExecuteAsync(context,
                                $"GRANT {privilege} ({string.Join(',', columns.Select(column => Column(context, source, column)))}) "
                                + $"ON {Table(context, source)} TO {login}", cancellationToken);
                    if (source.Delete)
                        await ExecuteAsync(context, $"GRANT DELETE ON {Table(context, source)} TO {login}", cancellationToken);
                    if (typeof(ITenantEntity).IsAssignableFrom(source.Type))
                    {
                        string condition = Condition(context, source, enrollment.TenantRetirementLogin);
                        await ExecuteAsync(context, $"CREATE POLICY {Names(context).DelimitIdentifier(Policy)} "
                            + $"ON {Table(context, source)} AS PERMISSIVE FOR ALL TO {login} "
                            + $"USING ({condition}) WITH CHECK ({condition})", cancellationToken);
                        string hash = (string)(await ScalarAsync(context,
                            "SELECT COALESCE(pg_catalog.md5(p.polqual::text),'') || ':' "
                            + $"|| COALESCE(pg_catalog.md5(p.polwithcheck::text),'') FROM pg_catalog.pg_policy p "
                            + $"WHERE p.polrelid=pg_catalog.to_regclass({Text(Table(context, source))}) "
                            + $"AND p.polname={Text(Policy)}", cancellationToken))!;
                        await ExecuteAsync(context, $"COMMENT ON POLICY {Names(context).DelimitIdentifier(Policy)} "
                            + $"ON {Table(context, source)} IS {Text(PolicyStamp(context, source, enrollment.TenantRetirementLogin) + hash)}",
                            cancellationToken);
                    }
                }
                if (await ScalarAsync(context, "SELECT " + ReadySql(context, enrollment.TenantRetirementLogin),
                        cancellationToken) is not true)
                    throw new InvalidOperationException("tenant_retirement_permissions_drift");
            }
            await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
        }
        catch
        {
            await transaction.RollbackToSavepointAsync(savepoint, CancellationToken.None);
            try { await transaction.ReleaseSavepointAsync(savepoint, CancellationToken.None); } catch { }
            throw;
        }
        if (owned is not null) await owned.CommitAsync(cancellationToken);
    }

    internal static DbCommand CreateReadinessCommand(
        DbConnection connection, ExploreDbContext context, PostgresNativeQueueEnrollment enrollment)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(enrollment);
        enrollment.Validate();
        var command = connection.CreateCommand();
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandTimeout = context.Database.GetCommandTimeout() ?? 30;
        // ConnectionOpened proves retirement identity, exact privileges, and RLS coverage before binding the tenant GUC.
        command.CommandText = $"SELECT CASE WHEN ({SessionSql(enrollment.TenantRetirementLogin)}) "
            + $"THEN ({ReadySql(context, enrollment.TenantRetirementLogin)}) ELSE false END";
        return command;
    }

    internal static async Task RequireCurrentAsync(
        ExploreDbContext context, PostgresNativeQueueEnrollment? enrollment, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Database.IsNpgsql()) return;
        if (!context.IsTenantRetirementOwner || enrollment is null)
            throw new UnauthorizedAccessException(NotReady);
        enrollment.Validate();
        if (context.Database.GetDbConnection() is not NpgsqlConnection connection || connection.State != ConnectionState.Open)
            throw new UnauthorizedAccessException(NotReady);
        var contextId = context.ContextId;
        var tenant = context.TenantContext;
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        int backend = connection.ProcessID;
        bool interrupted = false;
        void Changed(object? sender, StateChangeEventArgs args) => interrupted = true;
        void RequireOriginal()
        {
            cancellationToken.ThrowIfCancellationRequested();
            context.RequireBoundTenantLease();
            if (context.ContextId != contextId || interrupted || !ReferenceEquals(tenant, context.TenantContext)
                || !context.IsTenantRetirementOwner || context.IsTenantFilterBypassed
                || context.IsConfigurationInstanceImportOwner
                || System.Transactions.Transaction.Current is not null
                || !ReferenceEquals(connection, context.Database.GetDbConnection()) || connection.State != ConnectionState.Open
                || connection.ProcessID != backend || !ReferenceEquals(transaction, context.Database.CurrentTransaction?.GetDbTransaction())
                || transaction is not null && !ReferenceEquals(transaction.Connection, connection))
                throw new UnauthorizedAccessException(NotReady);
        }
        connection.StateChange += Changed;
        try
        {
            RequireOriginal();
            await using var command = CreateReadinessCommand(connection, context, enrollment);
            if (await command.ExecuteScalarAsync(cancellationToken) is not true)
                throw new UnauthorizedAccessException(NotReady);
            RequireOriginal();
            string? selectedTenant = context.TenantFilterTenantId?.ToString();
            if (await ScalarAsync(context,
                    $"SELECT NULLIF(pg_catalog.current_setting('app.current_tenant_id',true),'') IS NOT DISTINCT FROM {(selectedTenant is null ? "NULL::text" : Text(selectedTenant))}",
                    cancellationToken) is not true)
                throw new UnauthorizedAccessException(NotReady);
            RequireOriginal();
        }
        finally { connection.StateChange -= Changed; }
    }

    internal static string ReadySql(ExploreDbContext context, string login) =>
        $"({Identity(login)}) AND ({Privileges(context, login, true)}) AND ({Policies(context, login, true)}) AND ({TenantSecuritySql(context, login)})";

    internal static string PolicyException(ExploreDbContext context, string login) =>
        string.Join(" OR ", Sources.Where(source => typeof(ITenantEntity).IsAssignableFrom(source.Type))
            .Select(source => $"(p.polrelid=pg_catalog.to_regclass({Text(Table(context, source))}) "
                + $"AND ({PolicyPredicate(context, source, login)}))"));

    private static string SessionSql(string login) =>
        $"session_user={Text(login)} AND current_user=session_user "
        + "AND pg_catalog.current_setting('role') IN ('none',session_user::text)";

    private static string Identity(string login) => $"""
        EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname={Text(login)}
            AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolbypassrls AND NOT r.rolcreatedb
            AND NOT r.rolcreaterole AND NOT r.rolreplication)
        AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r
            WHERE (pg_catalog.pg_has_role({Text(login)},r.oid,'USAGE')
                OR pg_catalog.pg_has_role({Text(login)},r.oid,'SET'))
                AND (r.rolsuper OR r.rolbypassrls OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication))
        """;

    private static string Privileges(ExploreDbContext context, string login, bool complete)
    {
        string schema = context.Model.FindEntityType(typeof(Tenant))!.GetSchema()!;
        string deletes = string.Join(" OR ", Sources.Where(source => complete && source.Delete)
            .Select(source => $"c.oid=pg_catalog.to_regclass({Text(Table(context, source))})"));
        if (deletes.Length == 0) deletes = "false";
        string ColumnsAllowed(string privilege) => string.Join(" OR ", Sources.Select(source =>
        {
            string[] properties = !complete ? []
                : privilege switch
                {
                    "SELECT" => Columns(context, source, true),
                    "INSERT" => source.Insert,
                    "UPDATE" => source.Update,
                    _ => []
                };
            return properties.Length == 0 ? "false"
                : $"(a.attrelid=pg_catalog.to_regclass({Text(Table(context, source))}) "
                    + $"AND a.attname IN ({string.Join(',', properties.Select(property => Text(ColumnName(context, source, property))))}))";
        }));
        string schemaUsage = complete
            ? $"pg_catalog.has_schema_privilege({Text(login)},{Text(schema)},'USAGE') AND "
            : "";
        return $"""
            {schemaUsage}NOT pg_catalog.has_schema_privilege({Text(login)},{Text(schema)},'CREATE')
            AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c
                JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname={Text(schema)} AND c.relkind IN ('r','p','v','m','f')
                    AND (pg_catalog.pg_has_role({Text(login)},c.relowner,'USAGE')
                        OR pg_catalog.pg_has_role({Text(login)},c.relowner,'SET')
                        OR pg_catalog.has_table_privilege({Text(login)},c.oid,'DELETE') IS DISTINCT FROM ({deletes})
                        OR pg_catalog.has_table_privilege({Text(login)},c.oid,'DELETE WITH GRANT OPTION')
                        OR pg_catalog.has_table_privilege({Text(login)},c.oid,'TRUNCATE,REFERENCES,TRIGGER')
                        OR ({PostgresPrivilegeGuard.MaintainPrivilegeSql(Text(login), "c.oid", false)})))
            AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a
                JOIN pg_catalog.pg_class c ON c.oid=a.attrelid
                JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname={Text(schema)} AND c.relkind IN ('r','p','v','m','f')
                    AND a.attnum>0 AND NOT a.attisdropped
                    AND (pg_catalog.has_column_privilege({Text(login)},c.oid,a.attnum,'SELECT')
                            IS DISTINCT FROM ({ColumnsAllowed("SELECT")})
                        OR pg_catalog.has_column_privilege({Text(login)},c.oid,a.attnum,'INSERT')
                            IS DISTINCT FROM ({ColumnsAllowed("INSERT")})
                        OR pg_catalog.has_column_privilege({Text(login)},c.oid,a.attnum,'UPDATE')
                            IS DISTINCT FROM ({ColumnsAllowed("UPDATE")})
                        OR pg_catalog.has_column_privilege({Text(login)},c.oid,a.attnum,
                            'REFERENCES,SELECT WITH GRANT OPTION,INSERT WITH GRANT OPTION,UPDATE WITH GRANT OPTION')))
            """;
    }

    private static string TenantSecuritySql(ExploreDbContext context, string login)
    {
        string? defaultSchema = context.GetService<IDbContextOptions>()
            .FindExtension<RelationalNamespaceOptionsExtension>()?.TargetSchema;
        var tables = context.GetTenantTableInventory();
        string expectedRows = string.Join(",", tables.Select(table =>
            $"({Text(table.Schema ?? defaultSchema ?? "public")},{Text(table.TableName)},"
            + $"{Text(PostgresTenantRowLevelSecurityModel.BuildPolicyFingerprintPrefix(table, defaultSchema))})"));
        string schemas = "ARRAY[" + string.Join(",", tables.Select(table => Text(table.Schema ?? defaultSchema ?? "public")).Distinct(StringComparer.Ordinal)) + "]::text[]";
        string names = "ARRAY[" + string.Join(",", tables.Select(table => Text(table.TableName))) + "]::text[]";
        return $"""
            NOT EXISTS (
                SELECT 1 FROM (VALUES {expectedRows}) AS expected(schema_name, table_name, fingerprint)
                LEFT JOIN pg_catalog.pg_namespace n ON n.nspname = expected.schema_name
                LEFT JOIN pg_catalog.pg_class c ON c.relnamespace = n.oid AND c.relname = expected.table_name
                WHERE c.oid IS NULL OR NOT c.relrowsecurity OR NOT c.relforcerowsecurity
                    OR NOT EXISTS (
                        SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid = c.oid
                            AND p.polname = '{PostgresTenantRowLevelSecurityModel.PolicyName}'
                            AND p.polcmd = '*' AND p.polroles = ARRAY[0::oid] AND p.polpermissive
                            AND p.polqual IS NOT NULL AND p.polwithcheck IS NOT NULL
                            AND pg_catalog.obj_description(p.oid, 'pg_policy') =
                                expected.fingerprint || pg_catalog.md5(p.polqual::text)
                                    || ':' || pg_catalog.md5(p.polwithcheck::text)))
            AND NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_policy p
                JOIN pg_catalog.pg_class c ON c.oid = p.polrelid
                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = ANY({schemas}) AND c.relname = ANY({names})
                    AND p.polname <> '{PostgresTenantRowLevelSecurityModel.PolicyName}' AND p.polpermissive
                    AND NOT ({PolicyException(context, login)})
                    AND EXISTS (
                        SELECT 1 FROM unnest(p.polroles) AS role_id
                        WHERE role_id = 0 OR pg_catalog.pg_has_role({Text(login)}, role_id, 'USAGE')))
            """;
    }

    private static string Policies(ExploreDbContext context, string login, bool complete) =>
        string.Join(" AND ", Sources.Where(source => typeof(ITenantEntity).IsAssignableFrom(source.Type))
            .Select(source => complete
                ? $"EXISTS (SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid="
                    + $"pg_catalog.to_regclass({Text(Table(context, source))}) AND ({PolicyPredicate(context, source, login)}))"
                : $"NOT EXISTS (SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid="
                    + $"pg_catalog.to_regclass({Text(Table(context, source))}) AND p.polname={Text(Policy)})"));

    private static string PolicyPredicate(ExploreDbContext context, Source source, string login) =>
        $"p.polname={Text(Policy)} AND p.polcmd='*' AND p.polpermissive "
        + $"AND p.polroles=ARRAY[pg_catalog.to_regrole({Text(login)})::oid] "
        + "AND p.polqual IS NOT NULL AND p.polwithcheck IS NOT NULL "
        + $"AND pg_catalog.obj_description(p.oid,'pg_policy')={Text(PolicyStamp(context, source, login))} "
        + "|| COALESCE(pg_catalog.md5(p.polqual::text),'') || ':' || COALESCE(pg_catalog.md5(p.polwithcheck::text),'')";

    private static string Condition(ExploreDbContext context, Source source, string login) =>
        $"session_user={Text(login)} AND current_user=session_user "
        + "AND pg_catalog.current_setting('role') IN ('none',session_user::text) "
        + "AND (NULLIF(pg_catalog.current_setting('app.current_tenant_id',true),'') IS NULL OR "
        + $"{Column(context, source, nameof(ITenantEntity.TenantId))}="
        + "NULLIF(pg_catalog.current_setting('app.current_tenant_id',true),'')::uuid)";

    private static string PolicyStamp(ExploreDbContext context, Source source, string login) =>
        Stamp + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            Table(context, source) + "|" + Condition(context, source, login)))) + ":";

    private static string[] Columns(ExploreDbContext context, Source source, bool select) =>
        source.AllSelect && select
            ? context.Model.FindEntityType(source.Type)!.GetProperties().Select(property => property.Name).ToArray()
            : source.Select;

    private static string ColumnName(ExploreDbContext context, Source source, string property)
    {
        var entity = context.Model.FindEntityType(source.Type)!;
        return entity.FindProperty(property)!.GetColumnName(
            StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema()))!;
    }

    private static string Column(ExploreDbContext context, Source source, string property) =>
        Names(context).DelimitIdentifier(ColumnName(context, source, property));
    private static string Table(ExploreDbContext context, Source source)
    {
        var entity = context.Model.FindEntityType(source.Type)!;
        return Names(context).DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
    }
    private static ISqlGenerationHelper Names(ExploreDbContext context) => context.GetService<ISqlGenerationHelper>();
    private static string Text(string value) => "E'" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("'", "''", StringComparison.Ordinal).Replace("$", "\\044", StringComparison.Ordinal) + "'";

    private static DbCommand Command(ExploreDbContext context, string sql)
    {
        var command = context.Database.GetDbConnection().CreateCommand();
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        command.CommandTimeout = context.Database.GetCommandTimeout() ?? command.CommandTimeout;
        return command;
    }
    private static async Task<object?> ScalarAsync(ExploreDbContext context, string sql, CancellationToken token)
    {
        await using var command = Command(context, sql);
        return await command.ExecuteScalarAsync(token);
    }
    private static async Task ExecuteAsync(ExploreDbContext context, string sql, CancellationToken token)
    {
        await using var command = Command(context, sql);
        await command.ExecuteNonQueryAsync(token);
    }
    private sealed record Source(Type Type, string[] Select, string[] Insert, string[] Update, bool Delete, bool AllSelect = false);
}
