using Explore.Application.Contracts.Persistence;
using Explore.Domain;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Repositories;

public class UserAuthenticationTokenRepository : GenericRepository<UserAuthenticationToken, Guid>, IUserAuthenticationTokenRepository
{
    private readonly ExploreDbContext _dbContext;

    public UserAuthenticationTokenRepository(ExploreDbContext dbContext) : base(dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<UserAuthenticationToken?> GetAtprotoSessionForReadAsync(
        Guid tenantId,
        Guid userId,
        string provider,
        string subjectDid,
        CancellationToken cancellationToken = default) =>
        QueryAtprotoSession(tenantId, userId, provider, subjectDid)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<UserAuthenticationToken?> GetAtprotoSessionForUpdateAsync(
        Guid tenantId,
        Guid userId,
        string provider,
        string subjectDid,
        CancellationToken cancellationToken = default)
    {
        var query = QueryAtprotoSession(tenantId, userId, provider, subjectDid);
        if (_dbContext.LinkedSignIn is { } linked)
        {
            linked.RequireSession(tenantId, userId, provider, subjectDid);
            // Renewal replaces the entire envelope. Load only its row key and concurrency witness.
            var existing = await query.Select(row => new { row.Id, row.ConcurrencyStamp })
                .SingleOrDefaultAsync(cancellationToken);
            if (existing is null) return null;
            var replacement = new UserAuthenticationToken
            {
                Id = existing.Id,
                ConcurrencyStamp = existing.ConcurrencyStamp,
                TenantId = tenantId,
                Tenant = null!,
                UserId = userId,
                User = null!,
                Provider = provider,
                SubjectDid = subjectDid,
                SessionCiphertext = [],
                EncryptionKeyId = string.Empty,
                OAuthClientKeyId = string.Empty
            };
            _dbContext.Attach(replacement);
            return replacement;
        }
        if (_dbContext.AtprotoEnrollment is { } enrollment)
        {
            enrollment.RequireSession(tenantId, userId, provider, subjectDid);
            if (await query.AnyAsync(cancellationToken))
                throw new UnauthorizedAccessException("A new enrollment cannot replace an existing session.");
            return null;
        }
        if (_dbContext.SetupOwner is not { } owner)
            return await query.SingleOrDefaultAsync(cancellationToken);

        owner.RequireFirstSession(_dbContext, tenantId, userId, provider, subjectDid);
        if (await query.AnyAsync(cancellationToken))
            throw new UnauthorizedAccessException("Configured first sign-in cannot replace an existing session.");
        return null;
    }

    public Task DeleteAtprotoSessionAsync(
        Guid tenantId,
        Guid userId,
        string provider,
        string subjectDid,
        CancellationToken cancellationToken = default) =>
        QueryAtprotoSession(tenantId, userId, provider, subjectDid)
            .ExecuteDeleteAsync(cancellationToken);

    public async Task<UserAuthenticationToken> CreateAtprotoSessionAsync(
        UserAuthenticationToken session,
        CancellationToken cancellationToken = default)
    {
        _dbContext.SetupOwner?.RequireFirstSession(
            _dbContext, session.TenantId, session.UserId, session.Provider, session.SubjectDid);
        _dbContext.AtprotoOwner?.RequireSession(session.TenantId, session.UserId, session.Provider, session.SubjectDid);
        await _dbContext.UserAuthenticationTokens.AddAsync(session, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return session;
    }

    public async Task UpdateAtprotoSessionAsync(
        UserAuthenticationToken session,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext.Entry(session).State == EntityState.Detached)
        {
            throw new InvalidOperationException("ATProto OAuth session update requires a tracked entity.");
        }

        if (_dbContext.LinkedSignIn is { } linked)
        {
            linked.RequireSession(session.TenantId, session.UserId, session.Provider, session.SubjectDid);
            _dbContext.Entry(session).Property(row => row.ExpiresAt).IsModified = true;
        }
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<UserAuthenticationToken?> GetByUserAndProvider(
        Guid userId,
        string provider,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserAuthenticationTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.UserId == userId && t.Provider == provider, cancellationToken);
    }

    public async Task<List<UserAuthenticationToken>> GetByUser(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserAuthenticationTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .ToListAsync(cancellationToken);
    }

    public async Task<UserAuthenticationToken?> GetByIdForUser(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserAuthenticationTokens
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, cancellationToken);
    }

    public async Task<UserAuthenticationToken?> GetUserAuthenticationTokenWithDetailsForUser(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserAuthenticationTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, cancellationToken);
    }

    public async Task<List<UserAuthenticationToken>> GetUserAuthenticationTokensWithDetailsForUser(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserAuthenticationTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UserAuthenticationToken>> GetAtprotoSessionsForReadAsync(
        Guid tenantId,
        Guid userId,
        string provider,
        CancellationToken cancellationToken = default) =>
        await _dbContext.UserAuthenticationTokens
            .AsNoTracking()
            .Where(token =>
                token.TenantId == tenantId
                && token.UserId == userId
                && token.Provider == provider)
            .OrderBy(token => token.SubjectDid)
            .Take(2)
            .ToListAsync(cancellationToken);

    private IQueryable<UserAuthenticationToken> QueryAtprotoSession(
        Guid tenantId,
        Guid userId,
        string provider,
        string subjectDid) =>
        _dbContext.UserAuthenticationTokens.Where(token =>
            token.TenantId == tenantId
            && token.UserId == userId
            && token.Provider == provider
            && token.SubjectDid == subjectDid);
}
