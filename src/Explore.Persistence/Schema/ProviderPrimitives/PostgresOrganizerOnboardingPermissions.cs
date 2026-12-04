using Explore.Domain;
using Explore.Persistence.Database;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Schema;

/// <summary>Tenant Runtime may reserve an onboarding operation and bind a new connection, not rewrite historical recipients.</summary>
public static class PostgresOrganizerOnboardingPermissions
{
    public static async Task ApplyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment, CancellationToken token = default)
    {
        if (!context.Database.IsNpgsql()) return;
        context.RequireBoundTenantLease();
        enrollment.Validate();
        await using var owned = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(token) : null;
        var names = context.GetService<ISqlGenerationHelper>();
        var runtime = names.DelimitIdentifier(enrollment.RuntimeLogin);
        var role = PostgresGlobalReadPermissionsHelper.Text(enrollment.RuntimeLogin);
        if (!await PostgresGlobalReadPermissionsHelper.IsTrueAsync(context,
            PostgresGlobalReadPermissionsHelper.IdentitySql(enrollment.MigratorLogin) +
            $" AND EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname={role} AND rolcanlogin AND NOT (rolsuper OR rolbypassrls OR rolcreaterole OR rolcreatedb OR rolreplication))", token))
            throw new InvalidOperationException("onboarding_permission_identity_mismatch");

        await Grant(typeof(OrganizerPaymentProviderConnection), insert: true,
            [nameof(OrganizerPaymentProviderConnection.ActiveUniquenessSlot), nameof(OrganizerPaymentProviderConnection.StatusId),
             nameof(OrganizerPaymentProviderConnection.ReplacedAt), nameof(OrganizerPaymentProviderConnection.ReplacedByConnectionId),
             nameof(OrganizerPaymentProviderConnection.ConcurrencyStamp), nameof(OrganizerPaymentProviderConnection.UpdatedAt),
             nameof(OrganizerPaymentProviderConnection.UpdatedBy)]);
        await Grant(typeof(OrganizerPaymentProviderConnectionSupportedCurrency), insert: false, []);
        await Grant(typeof(OrganizerPaymentProviderAccountOperation), insert: true,
            [nameof(OrganizerPaymentProviderAccountOperation.StatusId), nameof(OrganizerPaymentProviderAccountOperation.ActiveUniquenessSlot),
             nameof(OrganizerPaymentProviderAccountOperation.ConnectionId), nameof(OrganizerPaymentProviderAccountOperation.ExternalAccountId),
             nameof(OrganizerPaymentProviderAccountOperation.BoundAt), nameof(OrganizerPaymentProviderAccountOperation.ProviderRejectedAt),
             nameof(OrganizerPaymentProviderAccountOperation.ManualReconciliationRequiredAt), nameof(OrganizerPaymentProviderAccountOperation.FailureCode),
             nameof(OrganizerPaymentProviderAccountOperation.ProviderRequestId), nameof(OrganizerPaymentProviderAccountOperation.ConcurrencyStamp),
             nameof(OrganizerPaymentProviderAccountOperation.UpdatedAt), nameof(OrganizerPaymentProviderAccountOperation.UpdatedBy)]);
        if (owned is not null) await owned.CommitAsync(token);

        async Task Grant(Type type, bool insert, string[] mutable)
        {
            var entity = context.Model.FindEntityType(type) ?? throw new InvalidOperationException("onboarding_entity_not_mapped");
            var table = entity.GetTableName()!;
            var schema = context.GetService<IDbContextOptions>().FindExtension<RelationalNamespaceOptionsExtension>()?.TargetSchema ?? entity.GetSchema()!;
            var relation = names.DelimitIdentifier(table, schema);
            var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
            var tenantColumn = entity.FindProperty("TenantId")!.GetColumnName(store)!;
            var guard = PostgresCategoryReadPermissions.TenantPolicySql(context, schema, table, tenantColumn, enrollment.RuntimeLogin);
            if (!await PostgresGlobalReadPermissionsHelper.IsTrueAsync(context,
                $"EXISTS (SELECT 1 FROM pg_catalog.pg_class t WHERE t.oid=pg_catalog.to_regclass({PostgresGlobalReadPermissionsHelper.Text(relation)}) AND t.relowner=current_user::regrole AND NOT pg_catalog.pg_has_role({role},t.relowner,'MEMBER') AND ({guard}))", token))
                throw new InvalidOperationException($"onboarding_tenant_policy_mismatch:{table}");
            var columns = string.Join(",", entity.GetProperties().Select(p => names.DelimitIdentifier(p.GetColumnName(store)!)));
            var rights = $"SELECT ({columns})";
            if (insert) rights += $", INSERT ({columns})";
            if (mutable.Length != 0) rights += ", UPDATE (" + string.Join(",", mutable.Select(p => names.DelimitIdentifier(entity.FindProperty(p)!.GetColumnName(store)!))) + ")";
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = $"GRANT {rights} ON {relation} TO {runtime}";
            await command.ExecuteNonQueryAsync(token);
        }
    }
}
