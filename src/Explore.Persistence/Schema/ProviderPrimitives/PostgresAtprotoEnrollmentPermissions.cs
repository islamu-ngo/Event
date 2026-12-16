using Explore.Domain;
using Explore.Persistence.Database;
using Explore.Persistence.Security;

namespace Explore.Persistence.Schema;

internal static class PostgresAtprotoEnrollmentPermissions
{
    internal static readonly string[] IdentityInsert =
    [
        "Id", "Did", "ActorId", "DidCustodyTypeId", "Handle", "PdsHost", "SigningKey", "IsActive",
        "IsSuspended", "SuspendedAt", "SuspendedBy", "ModerationReasonCode", "LastResolvedAt", "LastSeenAt",
        "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy", "IsDeleted", "DeletedAt", "DeletedBy", "ConcurrencyStamp"
    ];

    internal static readonly PostgresScopedLoginPermissions Permissions = CreatePermissions();

    private static PostgresScopedLoginPermissions CreatePermissions()
    {
        Dictionary<Type, HashSet<string>> reads = new()
        {
            [typeof(ModerationRecognitionPending)] = ["SubjectId"],
            [typeof(ModerationHostBinding)] = ["TrustDomainId", "SolutionId", "InstanceId"],
            [typeof(ModerationRecognitionCaptureItem)] = ["Id"],
            [typeof(ModerationRecognitionActionRecovery)] = ["FreshSubjectId", "VerifiedBindingId", "ResolvedAt"],
            [typeof(ActorType)] = ["Id"],
            [typeof(AuthenticationProvider)] = ["Id"],
            [typeof(TenantStatus)] = ["Id", "IsActiveState"],
            [typeof(AtprotoIdentity)] = ["Did", "ActorId", "IsDeleted", "IsActive", "IsSuspended"],
            [typeof(UserAuthenticationToken)] = ["TenantId", "UserId", "Provider", "SubjectDid"],
            [typeof(EventDiscoveryRevision)] = ["TenantId", "DisclosureEpoch"]
        };
        List<ScopedColumnGrant> writes =
        [
            new(typeof(AtprotoIdentity), "INSERT", IdentityInsert),
            new(typeof(UserAuthenticationToken), "INSERT", PostgresAtprotoSignInPermissions.SessionInsert),
            new(typeof(EventDiscoveryRevision), "UPDATE", ["DisclosureEpoch"])
        ];
        Type[] personalSources = [typeof(User), typeof(UserPii), typeof(Actor), typeof(ActorPii),
            typeof(UserExternalLogin), typeof(TenantUser), typeof(Tenant), typeof(PrivacyErasureSaga)];
        foreach (var entity in personalSources)
        {
            var source = ExternalTenantEnrollmentInventory.Sources.Single(candidate => candidate.Entity == entity);
            if (!source.Read.IsEmpty) reads.Add(source.Entity, [.. source.Read]);
            if (!source.Insert.IsEmpty) writes.Add(new(source.Entity, "INSERT", [.. source.Insert]));
        }

        return new("atproto_enrollment", reads, writes, (context, names, enrollment) =>
        {
            foreach (var source in ExternalTenantEnrollmentInventory.Sources)
                ExternalTenantEnrollmentInventory.RequireModel(context, source);
            return PostgresAtprotoSignInPermissions.SessionChecks(context, names, enrollment, "atproto_enrollment")
                + "\n" + PostgresContractAttestationSql.BuildRelationSourceCatalogSql(
                    context, names, typeof(AtprotoIdentity), IdentityInsert, enrollment, isTenantScoped: false,
                    _ => "NOT a.atthasdef",
                    (_, _) => throw new InvalidOperationException("The DID must be unique across all accounts."),
                    "atproto_enrollment_identity_key_drift", "atproto_enrollment_identity_fk_drift",
                    "atproto_enrollment_identity_drift")
                + "\n" + PostgresExternalTenantEnrollmentPermissions.RequirePersonalSources(context, enrollment);
        });
    }
}
