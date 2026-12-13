using System;
using System.Collections.Generic;
using System.Text;
using Explore.Domain;

namespace Explore.Application.Contracts.Persistence;

public interface IEventTagsRepository : IGenericRepository<EventTags, Guid>
{
    Task<IReadOnlyList<EventTags>> ListPublicAssignmentsAsync(CancellationToken cancellationToken);
    Task<EventTags?> GetPublicAssignmentAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Event>> GetPublicEventsByTagAsync(Guid tagId, CancellationToken cancellationToken);
    Task<List<Tag>> GetPublicTagsByEventAsync(Guid eventId, CancellationToken cancellationToken);
    Task<List<Tag>> GetTagsByEvent(Guid eventId);
    Task<bool> Exists(Guid eventId, Guid tagId);
    Task<EventTags?> GetByEventAndTag(Guid eventId, Guid tagId, Guid? excludeId = null);
}
