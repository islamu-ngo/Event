using Explore.Application.Contracts.Persistence;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Repositories;

public class InstanceBootstrapStateRepository : GenericRepository<InstanceBootstrapState, Guid>, IInstanceBootstrapStateRepository
{
    private readonly ExploreDbContext _dbContext;

    public InstanceBootstrapStateRepository(ExploreDbContext dbContext) : base(dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<InstanceBootstrapState?> GetCurrent(CancellationToken cancellationToken = default)
    {
        return await _dbContext.InstanceBootstrapStates
            .AsNoTracking()
            .OrderByDescending(x => x.Generation)
            .ThenByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<InstanceBootstrapState?> GetCurrentForUpdate(
        CancellationToken cancellationToken = default)
    {
        // Fence empty-state reads before acquiring provider row and gap locks.
        await using var lease = await RelationalNamedLock.AcquireTransactionAsync(
            _dbContext, "explore:instance-onboarding", cancellationToken);
        var current = await RelationalInstanceBootstrapStateLock.LoadCurrentAsync(
            _dbContext, cancellationToken);
        _dbContext.SetupOwner?.RequirePending(current);
        return current;
    }

    public override Task Update(InstanceBootstrapState entity)
    {
        if (_dbContext.SetupOwner is not { } owner)
            return base.Update(entity);

        var entry = _dbContext.Entry(entity);
        if (entry.State != EntityState.Modified || entity.Status != InstanceBootstrapStatus.Completed
            || entry.Properties.Any(property => property.IsModified && property.Metadata.Name is not (
                nameof(InstanceBootstrapState.Status) or nameof(InstanceBootstrapState.CompletedAt)
                or nameof(InstanceBootstrapState.CompletedByUserId) or nameof(InstanceBootstrapState.CompletedIdentityFingerprint))))
            throw new UnauthorizedAccessException("Only a tracked pending generation may complete configured setup.");
        owner.RequirePending((InstanceBootstrapState)entry.OriginalValues.ToObject());
        return _dbContext.SaveChangesAsync();
    }
}
