using Explore.Domain;
using Explore.Persistence.Security;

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

    private static readonly PostgresScopedLoginPermissions Permissions = new("event_tag", ReadColumns,
    [
        new(typeof(EventTags), "INSERT", ReadColumns[typeof(EventTags)].Order(StringComparer.Ordinal).ToArray()),
        new(typeof(EventTags), "UPDATE", ["EventId", "TagId", "ConcurrencyStamp", "UpdatedAt", "UpdatedBy"]),
        new(typeof(EventTags), "DELETE", []),
        new(typeof(EventDiscoveryRevision), "UPDATE", ["DisclosureEpoch"])
    ], (context, names, enrollment) =>
        EventReadProjectionSql.RuntimeCallerPrivilegeGuard(context, names, [typeof(EventTags)], enrollment, "event_tag")
        + "\n" + AssignmentRelationships(names));

    internal static Task ApplyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        CancellationToken cancellationToken) =>
        Permissions.ApplyAsync(context, enrollment, enrollment.EventTagMutationLogin
            ?? throw new InvalidOperationException("event_tag_login_required"), cancellationToken);

    internal static Task RequireReadyAsync(ExploreDbContext context, PostgresNativeQueueEnrollment enrollment,
        CancellationToken cancellationToken) =>
        context.IsEventTagMutationOwner && enrollment.EventTagMutationLogin is { } login
            ? Permissions.RequireReadyAsync(context, enrollment, login, cancellationToken)
            : throw new UnauthorizedAccessException("event_tag_original_owner_required");
}
