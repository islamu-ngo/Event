using Explore.Domain;

namespace Explore.Application.Contracts.Persistence;

public sealed record OrganizerReadinessKey(Guid TenantId, Guid Id);
public enum OrganizerRouteKind { Absent, Unique, Ambiguous }
public sealed record OrganizerWebhookRoute
{
    private OrganizerWebhookRoute(OrganizerRouteKind kind, Guid? tenant) { Kind = kind; TenantId = tenant; }
    public OrganizerRouteKind Kind { get; }
    public Guid? TenantId { get; }
    public static OrganizerWebhookRoute Absent { get; } = new(OrganizerRouteKind.Absent, null);
    public static OrganizerWebhookRoute Ambiguous { get; } = new(OrganizerRouteKind.Ambiguous, null);
    public static OrganizerWebhookRoute Unique(Guid tenant) => tenant != Guid.Empty ? new(OrganizerRouteKind.Unique, tenant) : throw new ArgumentException("Missing tenant.");
}
public interface IOrganizerWebhookRouter
{
    Task<OrganizerWebhookRoute> RouteAsync(string provider, string account, CancellationToken token);
}
public interface IOrganizerReadinessQueue
{
    Task<IReadOnlyList<OrganizerReadinessKey>> ListDueAsync(DateTime cutoff, int limit, CancellationToken token);
}
public interface IOrganizerReadinessScope : IAsyncDisposable
{
    IOrganizerPaymentProviderConnectionRepository Connections { get; }
    IUnitOfWork UnitOfWork { get; }
}
public interface IOrganizerReadinessScopes
{
    Task<IOrganizerReadinessScope> OpenAsync(Guid tenant, CancellationToken token);
}

public interface IOrganizerPaymentProviderConnectionRepository
{
    Task<OrganizerPaymentProviderConnection?> GetActiveByScopeAsync(
        Guid tenantId,
        Guid organizerActorId,
        string providerCode,
        string connectPlatformId,
        CancellationToken cancellationToken);

    Task<bool> HasHistoricalConflictAsync(string providerCode, string connectPlatformId, string externalAccountId,
        Guid? permittedActiveConnectionId, CancellationToken cancellationToken);


    Task<OrganizerPaymentProviderConnection?> GetByTenantProviderAndExternalAccountForUpdateAsync(
        Guid tenantId,
        string providerCode,
        string externalAccountId,
        CancellationToken cancellationToken);

    Task<OrganizerPaymentProviderConnection?> GetByTenantAndIdForUpdateAsync(
        Guid tenantId,
        Guid connectionId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizerPaymentProviderConnection>> ListByTenantAndActorAsync(
        Guid tenantId,
        Guid organizerActorId,
        CancellationToken cancellationToken);

    Task CreateAsync(OrganizerPaymentProviderConnection connection, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
