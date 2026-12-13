using Explore.Application.Contracts.Persistence;
using Explore.Domain;
using Explore.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Repositories;

public sealed class AtprotoIdentityRepository(ExploreDbContext dbContext)
    : GenericRepository<AtprotoIdentity, Guid>(dbContext), IAtprotoIdentityRepository
{
    public async Task<AtprotoIdentity?> GetByDid(
        AtprotoDid did,
        CancellationToken cancellationToken = default)
    {
        if (dbContext.SetupOwner is not null)
        {
            // A setup claim may create its personal identity, never adopt or reassign another actor.
            if (await dbContext.AtprotoIdentities.AnyAsync(identity => identity.Did == did.Value, cancellationToken))
                throw new UnauthorizedAccessException("The selected DID already has an actor.");
            return null;
        }
        return await dbContext.AtprotoIdentities
            .Include(identity => identity.Actor)
                .ThenInclude(actor => actor.ExternalActorSubject)
            .Include(identity => identity.Actor)
                .ThenInclude(actor => actor.Organization)
            .Include(identity => identity.Actor)
                .ThenInclude(actor => actor.Group)
            .SingleOrDefaultAsync(
                identity => identity.Did == did.Value,
                cancellationToken);
    }
}
