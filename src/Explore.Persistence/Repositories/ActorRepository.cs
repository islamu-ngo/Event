using Explore.Application.Contracts.Persistence;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Repositories;

public class ActorRepository : GenericRepository<Actor, Guid>, IActorRepository
{
    private readonly ExploreDbContext _dbContext;

    public ActorRepository(ExploreDbContext dbContext) : base(dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Actor?> GetForIdentityEnrollmentAsync(Guid userId, CancellationToken cancellationToken) =>
        _dbContext.Actors.IgnoreAutoIncludes().AsNoTracking()
            .Where(actor => actor.UserId == userId)
            .Select(actor => new Actor
            {
                Id = actor.Id,
                UserId = actor.UserId,
                ActorTypeId = actor.ActorTypeId,
                ActorType = null!,
                IsDeleted = actor.IsDeleted,
                IsSuspended = actor.IsSuspended,
                Pii = null!
            })
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Actor?> GetForModerationAsync(Guid id, CancellationToken cancellationToken = default) =>
        _dbContext.Actors
            .IgnoreAutoIncludes()
            .FirstOrDefaultAsync(actor => actor.Id == id, cancellationToken);

    public new async Task<Actor?> GetById(Guid id)
    {
        return await _dbContext.Actors
            .Include(a => a.Pii)
            .Include(a => a.ExternalActorSubject)
            .Include(a => a.Organization)
            .Include(a => a.Group)
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<Actor?> GetActorWithDetails(Guid id, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Actors
            .AsNoTracking()
            .AsSplitQuery()
            .Include(a => a.Pii)
            .Include(a => a.ActorType)
            .Include(a => a.AtprotoIdentities)
            .Include(a => a.User)
                .ThenInclude(u => u!.Pii)
            .Include(a => a.Organization)
                .ThenInclude(o => o!.Pii)
            .Include(a => a.Group)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
    }

    public Task<Actor?> GetPublicActorProfileAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        PublicActorProfiles()
            .FirstOrDefaultAsync(actor => actor.Id == id, cancellationToken);

    public Task<Actor?> GetPublicActorProfileByTenantAsync(
        Guid tenantId,
        Guid actorId,
        CancellationToken cancellationToken = default) =>
        LocallyDiscoverableActorProfiles(tenantId)
            .FirstOrDefaultAsync(actor => actor.Id == actorId, cancellationToken);

    public Task<Actor?> GetLocallyDiscoverableSubscriptionTargetAsync(
        Guid tenantId,
        Guid actorId,
        CancellationToken cancellationToken = default) =>
        PublicActorProfiles()
            .Where(actor => actor.ActorTypeId == (int)ActorTypeEnum.Organization
                || actor.ActorTypeId == (int)ActorTypeEnum.Group)
            .WhereLocallyDiscoverable(_dbContext, tenantId)
            .FirstOrDefaultAsync(actor => actor.Id == actorId, cancellationToken);

    public Task<Actor?> GetActorByDid(string did, CancellationToken cancellationToken = default)
    {
        return PublicActorProfiles()
            .FirstOrDefaultAsync(actor => actor.AtprotoIdentities.Any(identity =>
                identity.Did == did
                && identity.IsActive
                && !identity.IsSuspended
                && !identity.IsDeleted), cancellationToken);
    }

    public Task<Actor?> GetActorByHandle(string handle, CancellationToken cancellationToken = default)
    {
        return PublicActorProfiles()
            .FirstOrDefaultAsync(actor => actor.AtprotoIdentities.Any(identity =>
                identity.Handle == handle
                && identity.IsActive
                && !identity.IsSuspended
                && !identity.IsDeleted), cancellationToken);
    }

    public async Task<List<Actor>> GetActorsByTenant(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        return await LocallyDiscoverableActorProfiles(tenantId)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<Actor> LocallyDiscoverableActorProfiles(Guid tenantId) =>
        PublicActorProfiles()
            .Include(actor => actor.Organization)
                .ThenInclude(organization => organization!.TenantParticipations.Where(participation =>
                    participation.TenantId == tenantId
                    && participation.ApprovalStatusId == (int)ApprovalStatusEnum.Approved
                    && participation.IsVisible
                    && !participation.IsSuspended
                    && !participation.IsDeleted))
                .ThenInclude(participation => participation.ProfilePicture)
            .Include(actor => actor.Organization)
                .ThenInclude(organization => organization!.TenantParticipations.Where(participation =>
                    participation.TenantId == tenantId
                    && participation.ApprovalStatusId == (int)ApprovalStatusEnum.Approved
                    && participation.IsVisible
                    && !participation.IsSuspended
                    && !participation.IsDeleted))
                .ThenInclude(participation => participation.BannerPicture)
            .Include(actor => actor.Organization)
                .ThenInclude(organization => organization!.TenantParticipations.Where(participation =>
                    participation.TenantId == tenantId
                    && participation.ApprovalStatusId == (int)ApprovalStatusEnum.Approved
                    && participation.IsVisible
                    && !participation.IsSuspended
                    && !participation.IsDeleted))
                .ThenInclude(participation => participation.BackgroundImage)
            .Include(actor => actor.Group)
                .ThenInclude(group => group!.TenantParticipations.Where(participation =>
                    participation.TenantId == tenantId
                    && participation.ApprovalStatusId == (int)ApprovalStatusEnum.Approved
                    && participation.IsVisible
                    && !participation.IsSuspended
                    && !participation.IsDeleted))
                .ThenInclude(participation => participation.ProfilePicture)
            .Include(actor => actor.Group)
                .ThenInclude(group => group!.TenantParticipations.Where(participation =>
                    participation.TenantId == tenantId
                    && participation.ApprovalStatusId == (int)ApprovalStatusEnum.Approved
                    && participation.IsVisible
                    && !participation.IsSuspended
                    && !participation.IsDeleted))
                .ThenInclude(participation => participation.BannerPicture)
            .Include(actor => actor.Group)
                .ThenInclude(group => group!.TenantParticipations.Where(participation =>
                    participation.TenantId == tenantId
                    && participation.ApprovalStatusId == (int)ApprovalStatusEnum.Approved
                    && participation.IsVisible
                    && !participation.IsSuspended
                    && !participation.IsDeleted))
                .ThenInclude(participation => participation.BackgroundImage)
            .WhereLocallyDiscoverable(_dbContext, tenantId)
            .AsQueryable();

    public async Task<bool> DidExists(string did)
    {
        return await _dbContext.AtprotoIdentities
            .AsNoTracking()
            .AnyAsync(identity => identity.Did == did);
    }

    // Eligibility checks distinguish all three ownership keys without reading private profiles.
    private IQueryable<Actor> PublishingActors() =>
        _dbContext.Actors.IgnoreAutoIncludes().AsNoTracking()
            .Select(actor => new Actor
            {
                Id = actor.Id,
                UserId = actor.UserId,
                OrganizationId = actor.OrganizationId,
                GroupId = actor.GroupId,
                ActorTypeId = actor.ActorTypeId,
                IsDeleted = actor.IsDeleted,
                IsSuspended = actor.IsSuspended,
                ActorType = null!,
                Pii = null!
            });

    public Task<Actor?> GetActorByUserId(Guid userId) =>
        PublishingActors().FirstOrDefaultAsync(actor => actor.UserId == userId);

    public async Task<Actor?> GetTrackedActorByUserId(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Actors
            .Include(a => a.Pii)
            .Include(a => a.ActorType)
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);
    }

    public Task<Actor?> GetActorByOrganizationId(Guid organizationId) =>
        PublishingActors().FirstOrDefaultAsync(actor => actor.OrganizationId == organizationId);

    public Task<Actor?> GetActorByGroupId(Guid groupId) =>
        PublishingActors().FirstOrDefaultAsync(actor => actor.GroupId == groupId);

    public async Task<(List<Actor> Items, int TotalCount)> GetActorsWithDetailsPaged(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = PublicActorProfiles()
            .OrderByDescending(a => a.UpdatedAt ?? a.CreatedAt);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<IReadOnlyList<Actor>> SearchAiReferenceActorsAsync(
        string searchTerm,
        int limit,
        CancellationToken cancellationToken)
    {
        string trimmedTerm = searchTerm.Trim();

        if (string.IsNullOrWhiteSpace(trimmedTerm) || limit <= 0)
        {
            return [];
        }

        string pattern = $"%{trimmedTerm.ToLowerInvariant()}%";

        return await _dbContext.Actors
            .AsNoTracking()
            .Include(a => a.Pii)
            .Include(a => a.ActorType)
            .Include(a => a.AtprotoIdentities)
            .Where(actor => actor.ActorTypeId == (int)ActorTypeEnum.User
                || actor.ActorTypeId == (int)ActorTypeEnum.Organization)
            .Where(actor => actor.Pii != null
                && (EF.Functions.Like(actor.Pii.DisplayName.ToLower(), pattern)
                    || actor.AtprotoIdentities.Any(identity =>
                        identity.Handle != null && EF.Functions.Like(identity.Handle.ToLower(), pattern))
                    || (actor.Description != null && EF.Functions.Like(actor.Description.ToLower(), pattern))))
            .OrderBy(actor => actor.Pii.DisplayName)
            .ThenBy(actor => actor.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> ForgetPiiAsync(Guid actorId)
    {
        return await _dbContext.ExecuteDisclosureMutationAsync(async token =>
        {
            await _dbContext.DisclosureMutations.EnlistActorsAsync([actorId], token);
            await _dbContext.DisclosureMutations.CaptureAsync(token);
            Guid[] pictureIds = await _dbContext.ActorPii.AsNoTracking()
                .Where(p => p.ActorId == actorId && p.ProfilePictureStorageObjectId.HasValue)
                .Select(p => p.ProfilePictureStorageObjectId!.Value)
                .ToArrayAsync(token);
            await new StorageObjectReferenceRepository(_dbContext).FenceAsync(pictureIds, token);
            return await _dbContext.ActorPii
                .Where(p => p.ActorId == actorId)
                .ExecuteDeleteAsync(token);
        }, CancellationToken.None);
    }

    private IQueryable<Actor> PublicActorProfiles() =>
        _dbContext.Actors
            .AsNoTracking()
            .AsSplitQuery()
            .Include(actor => actor.Pii)
            .Include(actor => actor.ActorType)
            .Include(actor => actor.AtprotoIdentities.Where(identity =>
                identity.IsActive
                && !identity.IsSuspended
                && !identity.IsDeleted))
            .Where(actor => !actor.IsDeleted && !actor.IsSuspended);
}
