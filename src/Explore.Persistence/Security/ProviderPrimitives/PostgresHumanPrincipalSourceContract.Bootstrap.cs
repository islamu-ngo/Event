using System.Data;
using Explore.Application.Contracts.Identity;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Security;

public static partial class PostgresHumanPrincipalSourceContract
{
    private const string BootstrapLock = "human_principal_source_lock_bootstrap_actor";
    private const string BootstrapSignature = "uuid,uuid,uuid,uuid";
    private const string BootstrapArguments = "p_operation uuid,p_subject uuid,p_actor uuid,p_login uuid";
    private static readonly string[] BootstrapColumns =
    [
        nameof(InstanceBootstrapState.Id), nameof(InstanceBootstrapState.Status), nameof(InstanceBootstrapState.Mode),
        nameof(InstanceBootstrapState.ProviderKind), nameof(InstanceBootstrapState.DeploymentMode)
    ];

    // PostgreSQL requires UPDATE even for SELECT FOR UPDATE. Global can lock this
    // one actor through the principal owner but cannot update any actor column.
    internal static async Task LockBootstrapActorAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        LocalCredentialOperationReceipt receipt, CancellationToken cancellationToken)
    {
        context.RequireBoundTenantLease();
        if (!context.Database.IsNpgsql() || context.TenantFilterTenantId is not null || context.IsTenantFilterBypassed
            || context.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable
            || receipt.Kind != LocalCredentialOperationKind.Create || receipt.Stage != LocalCredentialOperationStage.ProvisioningPending)
            throw new UnauthorizedAccessException("Local bootstrap requires the original pending setup transaction.");

        var admission = AdmissionSql(context, enrollment);
        await context.Database.ExecuteSqlRawAsync(admission, cancellationToken);
        string routine = new HumanPrincipalSourceSql(context).Name(BootstrapLock);
        string statement = $"SELECT {routine}({{0}},{{1}},{{2}},{{3}})";
        await context.Database.ExecuteSqlRawAsync(statement,
            [receipt.OperationId, receipt.LocalSubjectId, receipt.PersonalActorId, receipt.ExternalLoginId], cancellationToken);
        await context.Database.ExecuteSqlRawAsync(admission, cancellationToken);
    }

    private static string BootstrapLockBody(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment)
    {
        var sql = new HumanPrincipalSourceSql(context);
        string Column<TEntity>(string property) => sql.Column(typeof(TEntity), property);
        // Compile the installed topology into the attested body. An absent local row
        // can never select the external path. The credential lease owns that store.
        bool external = enrollment.IdentityTopology == IdentityDatabaseTopology.External;
        string credentialJoin = external ? "" : $"""
            JOIN {sql.Table(typeof(LocalIdentityCredentialOperation))} operation
                ON operation.{Column<LocalIdentityCredentialOperation>("Id")} = setup.{Column<InstanceBootstrapState>("Id")}
                AND operation.{Column<LocalIdentityCredentialOperation>("PersonalActorId")} = p_actor
                AND operation.{Column<LocalIdentityCredentialOperation>("ExternalLoginId")} = p_login
                AND operation.{Column<LocalIdentityCredentialOperation>("LocalSubjectId")} = p_subject
                AND operation.{Column<LocalIdentityCredentialOperation>("Kind")} = {(int)LocalCredentialOperationKind.Create}
                AND operation.{Column<LocalIdentityCredentialOperation>("Stage")} = {(int)LocalCredentialOperationStage.ProvisioningPending}
            """;
        string credentialBinding = external ? "p_login = p_operation" : $"""
            operation.{Column<LocalIdentityCredentialOperation>("InitiatingApplicationUserId")} =
                CASE WHEN setup.{Column<InstanceBootstrapState>("Mode")} = {(int)InstanceBootstrapMode.Interactive}
                    THEN p_operation ELSE p_subject END
            """;
        return $"""
            BEGIN
                {Guard(context, enrollment)}
                {PostgresPrivilegeGuard.RestrictedCallerSql}
                IF current_user <> '{OwnerRole}' OR session_user <> {Text(enrollment.GlobalLogin)}
                    OR pg_catalog.current_setting('role') NOT IN ('none', session_user::text)
                    OR pg_catalog.current_setting('session_replication_role') <> 'origin'
                    OR pg_catalog.current_setting('transaction_isolation') <> 'serializable'
                    OR NULLIF(pg_catalog.current_setting('app.current_tenant_id', true), '') IS NOT NULL
                    OR EXISTS (SELECT 1 FROM pg_catalog.pg_roles role
                        WHERE (pg_catalog.pg_has_role(session_user, role.oid, 'USAGE')
                            OR pg_catalog.pg_has_role(session_user, role.oid, 'SET'))
                            AND (role.rolsuper OR role.rolbypassrls OR role.rolcreatedb OR role.rolcreaterole OR role.rolreplication))
                THEN RAISE EXCEPTION 'local_bootstrap_actor_denied' USING ERRCODE = '42501'; END IF;

                PERFORM 1 FROM {sql.Table(typeof(Actor))} actor
                JOIN {sql.Table(typeof(UserExternalLogin))} login
                    ON login.{Column<UserExternalLogin>("UserId")} = actor.{Column<Actor>("UserId")}
                JOIN {sql.Table(typeof(InstanceBootstrapState))} setup ON setup.{Column<InstanceBootstrapState>("Id")} = p_operation
                {credentialJoin}
                WHERE {credentialBinding}
                    AND setup.{Column<InstanceBootstrapState>("Status")} = {(int)InstanceBootstrapStatus.Pending}
                    AND setup.{Column<InstanceBootstrapState>("DeploymentMode")} = {(int)DeploymentMode.SingleTenant}
                    AND ((setup.{Column<InstanceBootstrapState>("Mode")} = {(int)InstanceBootstrapMode.ConfiguredAdministrator}
                            AND setup.{Column<InstanceBootstrapState>("ProviderKind")} = {(int)AuthenticationProviderKind.Local})
                        OR (setup.{Column<InstanceBootstrapState>("Mode")} = {(int)InstanceBootstrapMode.Interactive}
                            AND setup.{Column<InstanceBootstrapState>("ProviderKind")} IS NULL))
                    AND actor.{Column<Actor>("Id")} = p_actor AND actor.{Column<Actor>("UserId")} = p_subject
                    AND actor.{Column<Actor>("ActorTypeId")} = {(int)ActorTypeEnum.User}
                    AND NOT actor.{Column<Actor>("IsDeleted")} AND NOT actor.{Column<Actor>("IsSuspended")}
                    AND login.{Column<UserExternalLogin>("Id")} = p_login AND login.{Column<UserExternalLogin>("UserId")} = p_subject
                    AND login.{Column<UserExternalLogin>("AuthenticationProviderId")} = {(int)AuthenticationProviderKind.Local}
                    AND login.{Column<UserExternalLogin>("ProviderKey")} = p_subject::text
                FOR UPDATE OF actor FOR SHARE OF setup, login{(external ? "" : ", operation")};
                IF NOT FOUND THEN RAISE EXCEPTION 'local_bootstrap_actor_denied' USING ERRCODE = '42501'; END IF;
            END;
            """;
    }
}
