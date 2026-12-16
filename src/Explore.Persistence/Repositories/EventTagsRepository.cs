using Explore.Application.Authentication;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Exceptions;
using Explore.Domain.Enums;
using Explore.Domain;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Persistence.Database;
using Explore.Persistence.Extensions;
using Explore.Persistence.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Repositories;

public sealed class EventTagsRepository(
    ExploreDbContext dbContext,
    ICurrentUserService currentUser,
    PublicEventDiscoveryReadBindingFactory? publicBindings = null,
    PostgresNativeQueueEnrollment? enrollment = null,
    EventTagMutationDatabase? mutationDatabase = null,
    IHttpContextAccessor? requestAccessor = null,
    IHumanAuthenticationLifetimeObserver? lifetimeObserver = null) : IEventTagsRepository
{
    private readonly ExploreDbContext _dbContext = dbContext;
    private EventTagMutationSession? _mutationSession;
    private PublicEventDiscoveryReadBinding? _binding;

    private EventTagMutationSession MutationSession
    {
        get
        {
            if (mutationDatabase is null || mutationDatabase.Enrollment != enrollment)
                throw new UnauthorizedAccessException("event_tag_enrollment_required");
            if (requestAccessor is null || lifetimeObserver is null)
                throw new UnauthorizedAccessException("event_tag_credential_required");
            return _mutationSession ??= new(_dbContext, mutationDatabase, currentUser, requestAccessor, lifetimeObserver);
        }
    }

    public Task<T> ExecuteMutationAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken) =>
        _dbContext.Database.IsNpgsql() ? MutationSession.ExecuteMutationAsync(operation, cancellationToken) : operation(cancellationToken);

    private ExploreDbContext MutationContext => _dbContext.Database.IsNpgsql() ? MutationSession.Writer : _dbContext;

    private Task<TResult> ReadForMutationAsync<TResult>(
        Func<ExploreDbContext, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken) =>
        _dbContext.Database.IsNpgsql()
            ? MutationSession.ReadAsync(read, cancellationToken)
            : read(_dbContext, cancellationToken);

    public Task<bool> MatchesParentAsync(Guid eventId, Guid actorId, CancellationToken cancellationToken) =>
        ReadForMutationAsync((context, token) => context.Events.AsNoTracking()
            .AnyAsync(parent => parent.Id == eventId && parent.ActorId == actorId, token), cancellationToken);

    public Task<EventTags?> FindForMutationAsync(Guid id, CancellationToken cancellationToken) =>
        ReadForMutationAsync((context, token) => context.EventTags.AsNoTracking()
            .SingleOrDefaultAsync(assignment => assignment.Id == id, token), cancellationToken);

    public Task<bool> EventExistsAsync(Guid id, CancellationToken cancellationToken) =>
        ReadForMutationAsync((context, token) => context.Events.AsNoTracking()
            .AnyAsync(parent => parent.Id == id, token), cancellationToken);

    public Task<bool> TagExistsAsync(Guid id, CancellationToken cancellationToken) =>
        ReadForMutationAsync((context, token) => context.Tags.AsNoTracking()
            .AnyAsync(tag => tag.Id == id, token), cancellationToken);

    public Task<bool> ExistsAsync(
        Guid eventId, Guid tagId, Guid? excludingAssignmentId, CancellationToken cancellationToken) =>
        ReadForMutationAsync((context, token) => context.EventTags.AnyAsync(assignment =>
            assignment.EventId == eventId && assignment.TagId == tagId && assignment.Id != excludingAssignmentId,
            token), cancellationToken);

    // Event creation owns the uncommitted parent and every initial assignment.
    public async Task AddToNewEventAsync(EventTags assignment, CancellationToken cancellationToken)
    {
        RequireTenant(assignment);
        if (_dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction is null)
            throw new InvalidOperationException("event_creation_transaction_required");
        await _dbContext.EventTags.AddAsync(assignment, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<EventTags> CreateAsync(EventTags assignment, CancellationToken cancellationToken)
    {
        RequireTenant(assignment);
        var context = MutationContext;
        await context.EventTags.AddAsync(assignment, cancellationToken);
        await SaveAssignmentAsync(context, cancellationToken);
        return assignment;
    }

    public async Task UpdateAssignmentAsync(EventTags assignment, Guid originalEventId, CancellationToken cancellationToken)
    {
        RequireTenant(assignment);
        var context = MutationContext;
        var stored = await LoadOriginalAsync(context, assignment, originalEventId, cancellationToken);
        stored.EventId = assignment.EventId;
        stored.TagId = assignment.TagId;
        // A successful update consumes the supplied stamp even when both relationships stay the same.
        context.Entry(stored).Property(item => item.ConcurrencyStamp).IsModified = true;
        await SaveAssignmentAsync(context, cancellationToken);
    }

    public async Task DeleteAsync(EventTags assignment, CancellationToken cancellationToken)
    {
        RequireTenant(assignment);
        var context = MutationContext;
        var stored = await LoadOriginalAsync(context, assignment, assignment.EventId, cancellationToken);
        context.EventTags.Remove(stored);
        await SaveAssignmentAsync(context, cancellationToken);
    }

    private static async Task<EventTags> LoadOriginalAsync(
        ExploreDbContext context, EventTags assignment, Guid originalEventId, CancellationToken cancellationToken) =>
        await context.EventTags.SingleOrDefaultAsync(stored =>
            stored.Id == assignment.Id && stored.TenantId == assignment.TenantId
            && stored.EventId == originalEventId && stored.ConcurrencyStamp == assignment.ConcurrencyStamp,
            cancellationToken) ?? throw AssignmentChanged();

    private static async Task SaveAssignmentAsync(ExploreDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AssignmentChanged();
        }
    }

    private static ConcurrencyConflictException AssignmentChanged() =>
        new(ConcurrencyConflictException.ConcurrentUpdate, "The original event tag assignment is no longer current.");

    private void RequireTenant(EventTags assignment)
    {
        if (assignment.TenantId == Guid.Empty || assignment.TenantId != _dbContext.TenantFilterTenantId)
            throw new UnauthorizedAccessException("event_tag_tenant_mismatch");
    }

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

}
