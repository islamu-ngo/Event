using Explore.Application.Specifications.Events;
using Explore.Domain;

namespace Explore.Application.Contracts.Persistence;

public interface IEventRepository : IGenericRepository<Event, Guid>
{
    const int MaximumAuthorizationTargetBatchSize = 256;

    /// <summary>Requires caller-owned Serializable. No source count; at most take matching entities and one session each.</summary>
    Task<IReadOnlyList<Event>> SeekPublicDiscoveryAsync(
        EventQuerySpecification specification, EventDiscoverySourceCursor? after, int take,
        CancellationToken cancellationToken);

    /// <summary>Reapplies current criteria to the exact stored session of each bounded membership source.</summary>
    Task<IReadOnlyList<Event>> GetPublicDiscoveryMembersAsync(
        EventQuerySpecification specification, IReadOnlyDictionary<Guid, Guid> matchingSessions,
        CancellationToken cancellationToken);

    Task<Event?> GetEventWithDetails(Guid id, CancellationToken cancellationToken = default);
    Task<Event?> GetPublicEventWithDetailsByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<Event?> GetEventWithDetailsAsync(
        Guid id,
        Guid tenantId,
        CancellationToken cancellationToken);
    Task<Event?> GetPublicEventWithDetailsByCodeAsync(string publicCode, CancellationToken cancellationToken);
    Task<Event?> GetPublicEventForOpenGraphAsync(string publicCode, CancellationToken cancellationToken);
    Task<bool> IsPubliclyEligibleAsync(Guid tenantId, Guid eventId, CancellationToken cancellationToken);
    Task<Event?> GetScheduleGraphForUpdateAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>Holds current update authority through the caller-owned Serializable transaction.</summary>
    Task<Event?> GetAuthorizedForUpdateAsync(Guid tenantId, Guid userId, Guid id, CancellationToken cancellationToken);
    /// <summary>Writes only the image and new stamp on the locked, authorized draft.</summary>
    Task<Guid> AttachDraftImageAsync(Event draft, Guid imageId, CancellationToken cancellationToken);
    /// <summary>Holds current delete authority through the caller-owned Serializable transaction.</summary>
    Task<Event?> GetAuthorizedForDeleteAsync(Guid tenantId, Guid userId, Guid id, CancellationToken cancellationToken);
    Task<Event?> GetAuthorizationTargetByIdAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>Reads a selected-tenant proposal target without private navigation hydration.</summary>
    Task<Event?> GetAiProposalAuthorizationTargetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<Event?> GetRegistrationStatusEventForUpdateAsync(Guid id, Guid tenantId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Event>> GetAuthorizationTargetsByIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);
    Task<AtprotoEventPublicationEntityGraph?> GetAtprotoPublicationGraphAsync(
        Guid tenantId,
        Guid eventId,
        CancellationToken cancellationToken);
    Task<Event?> GetAtprotoLifecycleStateAsync(
        Guid tenantId,
        Guid eventId,
        CancellationToken cancellationToken);
    Task<List<Event>> GetEventsWithDetails();
    Task<List<Event>> GetMyEventsWithDetails(string userId);
    Task<IReadOnlyList<Event>> GetEventsByActorWithDetails(Guid actorId, CancellationToken cancellationToken = default);


    /// <summary>
    /// Gets a paginated list of events with details.
    /// </summary>
    /// <param name="pageNumber">The page number (1-based).</param>
    /// <param name="pageSize">The number of items per page.</param>
    /// <returns>A tuple containing the items and total count.</returns>
    Task<(List<Event> Items, int TotalCount)> GetEventsWithDetailsPaged(int pageNumber, int pageSize);

    /// <summary>
    /// Gets a paginated and filtered list of events with details.
    /// </summary>
    /// <param name="pageNumber">The page number (1-based).</param>
    /// <param name="pageSize">The number of items per page.</param>
    /// <param name="specification">The query specification containing filters and sort criteria.</param>
    /// <param name="cancellationToken">Cancellation for the complete discovery read.</param>
    /// <returns>A tuple containing the items and total count.</returns>
    Task<(List<Event> Items, int TotalCount)> GetEventsWithDetailsPaged(
        int pageNumber, int pageSize, EventQuerySpecification specification,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets public, published events eligible for sitemap generation.
    /// </summary>
    /// <param name="maxCount">The maximum number of events to return. Sitemap protocol cap is 50,000.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Published public events for the current tenant.</returns>
    Task<List<Event>> GetPublishedPublicEventsForSitemap(int maxCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches public event references that are safe to expose as lightweight AI context.
    /// </summary>
    /// <param name="searchTerm">Trimmed search term.</param>
    /// <param name="limit">Maximum number of event entities to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tenant-filtered event entities for application-layer reference mapping.</returns>
    Task<IReadOnlyList<Event>> SearchAiReferenceEventsAsync(
        string searchTerm,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Gets a paginated list of events for the current user.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="pageNumber">The page number (1-based).</param>
    /// <param name="pageSize">The number of items per page.</param>
    /// <returns>A tuple containing the items and total count.</returns>
    Task<(List<Event> Items, int TotalCount)> GetMyEventsWithDetailsPaged(string userId, int pageNumber, int pageSize);
}
