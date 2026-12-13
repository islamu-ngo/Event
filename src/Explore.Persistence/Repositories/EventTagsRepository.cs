using Explore.Application.Contracts.Persistence;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Database;
using Explore.Persistence.Extensions;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Explore.Persistence.Database.ProviderPrimitives;

namespace Explore.Persistence.Repositories;

public sealed class EventTagsRepository(ExploreDbContext dbContext,
    PublicEventDiscoveryReadBindingFactory? publicBindings = null, PostgresNativeQueueEnrollment? enrollment = null)
    : GenericRepository<EventTags, Guid>(dbContext), IEventTagsRepository
{
    private readonly ExploreDbContext _dbContext = dbContext;
    private PublicEventDiscoveryReadBinding? _binding;

    private PublicEventTagQuery PublishedTags()
    {
        _binding ??= publicBindings?.Create(_dbContext)
            ?? throw new UnauthorizedAccessException("event_tag_public_binding_required");
        if (enrollment is null || enrollment != _binding.Enrollment)
            throw new UnauthorizedAccessException("event_tag_original_enrollment_required");
        return new PublicEventTagQuery(_dbContext, _binding);
    }

    private IQueryable<EventTags> PublicAssignments()
    {
        var events = _dbContext.Events.WherePubliclyEligible(_dbContext);
        return _dbContext.EventTags.AsNoTracking().Where(item => events.Any(parent => parent.Id == item.EventId));
    }

    public async Task<IReadOnlyList<EventTags>> ListPublicAssignmentsAsync(CancellationToken cancellationToken) =>
        _dbContext.Database.IsNpgsql()
            ? await PublishedTags().ListAsync(cancellationToken)
            : await PublicAssignments().ToListAsync(cancellationToken);

    public async Task<EventTags?> GetPublicAssignmentAsync(Guid id, CancellationToken cancellationToken) =>
        _dbContext.Database.IsNpgsql()
            ? await PublishedTags().FindAsync(id, cancellationToken)
            : await PublicAssignments().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<List<Event>> GetPublicEventsByTagAsync(Guid tagId, CancellationToken cancellationToken)
    {
        if (_dbContext.Database.IsNpgsql()) return await PublishedTags().EventsForTagAsync(tagId, cancellationToken);
        var eventIds = _dbContext.EventTags
            .AsNoTracking()
            .Where(assignment => assignment.TagId == tagId)
            .Select(assignment => assignment.EventId);

        return await _dbContext.Events
            .WherePubliclyEligible(_dbContext)
            .AsNoTrackingWithIdentityResolution()
            .AsSplitQuery()
            .Include(parent => parent.EventType)
            .Include(parent => parent.AudienceGender)
            .Include(parent => parent.AudienceAge)
            .Include(parent => parent.Actor)
                .ThenInclude(actor => actor.ActorType)
            .Include(parent => parent.Actor)
                .ThenInclude(actor => actor!.Pii)
            .Include(parent => parent.FeaturedImage)
            .Include(parent => parent.EventStatus)
            .Include(parent => parent.VisibilityType)
            .Include(parent => parent.EventFormat)
            .Include(parent => parent.Madhab)
            .Include(parent => parent.ParticipationConfiguration)
            .Include(parent => parent.TicketCatalogVersions.Where(catalog =>
                !catalog.IsDeleted && catalog.TicketCatalogStatusId == (int)TicketCatalogStatusEnum.Published))
                .ThenInclude(catalog => catalog.TicketTypes.Where(ticketType => !ticketType.IsDeleted))
            .Where(parent => eventIds.Contains(parent.Id))
            .ToListAsync(cancellationToken);
    }

    public Task<List<Tag>> GetPublicTagsByEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        _dbContext.Database.IsNpgsql()
            ? PublishedTags().TagsForEventAsync(eventId, cancellationToken)
            : PublicAssignments().Where(item => item.EventId == eventId)
                .Select(item => item.Tag).ToListAsync(cancellationToken);

    public async Task<List<Tag>> GetTagsByEvent(Guid eventId)
    {
        return await _dbContext.EventTags
            .AsNoTracking()
            .Include(assignment => assignment.Tag)
            .Where(assignment => assignment.EventId == eventId)
            .Select(assignment => assignment.Tag)
            .ToListAsync();
    }

    public async Task<bool> Exists(Guid eventId, Guid tagId)
    {
        return await _dbContext.EventTags
            .AsNoTracking()
            .AnyAsync(assignment => assignment.EventId == eventId && assignment.TagId == tagId);
    }

    public async Task<EventTags?> GetByEventAndTag(Guid eventId, Guid tagId, Guid? excludeId = null)
    {
        var query = _dbContext.EventTags
            .AsNoTracking()
            .Where(assignment => assignment.EventId == eventId && assignment.TagId == tagId);

        if (excludeId.HasValue)
        {
            query = query.Where(assignment => assignment.Id != excludeId.Value);
        }

        return await query.FirstOrDefaultAsync();
    }
}
