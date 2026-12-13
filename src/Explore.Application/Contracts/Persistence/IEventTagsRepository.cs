using System;
using System.Collections.Generic;
using Explore.Domain;

namespace Explore.Application.Contracts.Persistence;

public interface IEventTagsRepository
{
    Task<T> ExecuteMutationAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken);
    Task<bool> MatchesParentAsync(Guid eventId, Guid actorId, CancellationToken cancellationToken);
    Task AddToNewEventAsync(EventTags assignment, CancellationToken cancellationToken);
    Task<EventTags> CreateAsync(EventTags assignment, CancellationToken cancellationToken);
    Task DeleteAsync(EventTags assignment, CancellationToken cancellationToken);
    Task UpdateAssignmentAsync(EventTags assignment, Guid originalEventId, CancellationToken cancellationToken);
    Task<EventTags?> FindForMutationAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<EventTags>> ListPublicAssignmentsAsync(CancellationToken cancellationToken);
    Task<EventTags?> GetPublicAssignmentAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Event>> GetPublicEventsByTagAsync(Guid tagId, CancellationToken cancellationToken);
    Task<List<Tag>> GetPublicTagsByEventAsync(Guid eventId, CancellationToken cancellationToken);
    Task<bool> EventExistsAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> TagExistsAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Tag>> GetTagsByEvent(Guid eventId);
    Task<bool> ExistsAsync(Guid eventId, Guid tagId, Guid? excludingAssignmentId, CancellationToken cancellationToken);
}
