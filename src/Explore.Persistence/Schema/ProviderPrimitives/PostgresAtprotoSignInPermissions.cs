using Explore.Domain;
using Explore.Persistence.Security;

namespace Explore.Persistence.Schema;

internal static class PostgresAtprotoSignInPermissions
{
    private static readonly string[] SessionKey = ["Id", "TenantId", "UserId", "Provider", "SubjectDid"];
    private static readonly string[] SessionUpdates =
    [
        "SessionCiphertext", "EncryptionKeyId", "OAuthClientKeyId", "EnvelopeVersion", "PdsHost",
        "ExpiresAt", "ConcurrencyStamp", "UpdatedAt", "UpdatedBy"
    ];

    internal static readonly string[] SessionInsert = [.. SessionKey, .. SessionUpdates, "CreatedAt", "CreatedBy"];

    internal static readonly PostgresScopedLoginPermissions Permissions = new("atproto_sign_in",
        new Dictionary<Type, HashSet<string>>
        {
            [typeof(UserExternalLogin)] = ["Id", "UserId", "AuthenticationProviderId", "ProviderKey",
                "ProviderDisplayName", "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy"],
            [typeof(User)] = ["Id", "IsDeleted"],
            [typeof(Actor)] = ["Id", "UserId", "ActorTypeId", "IsDeleted", "IsSuspended"],
            [typeof(Tenant)] = ["Id", "TenantStatusId"],
            [typeof(TenantUser)] = ["Id", "UserId", "TenantId", "ActorId", "IsDeleted", "StatusId"],
            [typeof(ModerationRecognitionPending)] = ["SubjectId"],
            [typeof(AtprotoIdentity)] = ["Id", "Did", "ActorId", "IsActive", "IsDeleted", "IsSuspended", "ConcurrencyStamp"],
            [typeof(UserAuthenticationToken)] = [.. SessionKey, "ConcurrencyStamp"]
        },
        [
            new(typeof(AtprotoIdentity), "UPDATE", ["Handle", "PdsHost", "LastResolvedAt",
                "LastSeenAt", "UpdatedAt", "UpdatedBy", "ConcurrencyStamp"]),
            new(typeof(UserAuthenticationToken), "INSERT", SessionInsert),
            new(typeof(UserAuthenticationToken), "UPDATE", SessionUpdates)
        ], (context, names, enrollment) => SessionChecks(context, names, enrollment, "atproto_sign_in"));

    internal static string SessionChecks(ExploreDbContext context, HumanPrincipalSourceSql names,
        PostgresNativeQueueEnrollment enrollment, string purpose) =>
            EventReadProjectionSql.RuntimeCallerPrivilegeGuard(context, names,
                [typeof(ModerationRecognitionPending), typeof(UserAuthenticationToken), typeof(AtprotoIdentity)],
                enrollment, purpose, allowLookupReferences: false)
            + "\n" + PostgresContractAttestationSql.BuildRelationSourceCatalogSql(
                context, names, typeof(UserAuthenticationToken), [.. SessionKey, .. SessionUpdates, "CreatedAt", "CreatedBy"],
                enrollment, isTenantScoped: true,
                property => property == nameof(UserAuthenticationToken.EnvelopeVersion)
                    ? "a.atthasdef AND EXISTS (SELECT 1 FROM pg_catalog.pg_attrdef d WHERE d.adrelid = a.attrelid AND d.adnum = a.attnum AND pg_catalog.pg_get_expr(d.adbin,d.adrelid) = '1')"
                    : "NOT a.atthasdef",
                (_, filter) => filter ?? throw new InvalidOperationException("The session key requires an explicit filter."),
                purpose + "_key_drift", purpose + "_fk_drift", purpose + "_session_drift");
}
