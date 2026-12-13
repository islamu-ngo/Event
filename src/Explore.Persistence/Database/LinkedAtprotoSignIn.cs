using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Schema;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Database;

internal sealed class LinkedAtprotoSignInFactory(
    AtprotoSessionFactory factory,
    LinkedAtprotoDatabase database) : ILinkedAtprotoSignInFactory
{
    public async Task<ILinkedAtprotoSignIn> OpenAsync(ProviderAccountKey account, TenantUser membership,
        UserExternalLogin login, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        Guid tenantId = membership.TenantId;
        if (membership.ActorId is not { } actorId || actorId == Guid.Empty || membership.Id == Guid.Empty
            || membership.UserId != login.UserId)
            throw new UnauthorizedAccessException("Expected an existing personal tenant membership.");
        if (account.ProviderKind != AuthenticationProviderKind.Atproto
            || login.UserId == Guid.Empty || login.Id == Guid.Empty || login.ProviderKey != account.Value
            || login.AuthenticationProviderId != (int)account.ProviderKind)
            throw new UnauthorizedAccessException("Expected a linked AT Protocol account in the request tenant.");

        return await factory.OpenAsync(database, account, tenantId, principal,
            session => new LinkedAtprotoSignIn(session, login.Id, login.UserId, membership.Id, actorId), cancellationToken);
    }
}

internal sealed class LinkedAtprotoSignIn(AtprotoSessionLease lease, Guid loginId, Guid userId, Guid membershipId, Guid actorId)
    : AtprotoSessionOwner(lease), ILinkedAtprotoSignIn
{
    private Guid? _originalSessionStamp;
    private bool _refreshed;

    public void RequireOriginalLogin(UserExternalLogin? login)
    {
        RequireCurrent();
        if (login is null || login.Id != loginId || login.UserId != userId || login.ProviderKey != Did
            || login.AuthenticationProviderId != (int)AuthenticationProviderKind.Atproto)
            throw new UnauthorizedAccessException("The original AT Protocol login changed.");
    }

    internal override void RequireSession(Guid tenant, Guid user, string provider, string subjectDid)
    {
        RequireCurrent();
        if (!_refreshed || Context.Database.CurrentTransaction is null
            || tenant != TenantId || user != userId || provider != RepositoryBackedAtprotoSession.Provider || subjectDid != Did)
            throw new UnauthorizedAccessException("Expected the original linked AT Protocol session.");
    }

    internal override async Task RequireReadyAsync(CancellationToken token)
    {
        RequireCurrent();
        await PostgresAtprotoSignInPermissions.Permissions.RequireReadyAsync(Context, Enrollment,
            Enrollment.AtprotoSignInLogin!, token);
        RequireCurrent();
    }

    private IQueryable<UserAuthenticationToken> Sessions =>
        Context.UserAuthenticationTokens.Where(session => session.TenantId == TenantId && session.UserId == userId
            && session.SubjectDid == Did && session.Provider == RepositoryBackedAtprotoSession.Provider);

    internal async Task RequirePersistedKeyAsync(UserAuthenticationToken session, CancellationToken token)
    {
        RequireSession(session.TenantId, session.UserId, session.Provider, session.SubjectDid);
        if (_originalSessionStamp is not { } originalStamp
            || !await Sessions.AnyAsync(row => row.Id == session.Id && row.ConcurrencyStamp == originalStamp, token))
            throw new UnauthorizedAccessException("The selected session no longer belongs to the original login.");
        RequireCurrent();
    }

    public async Task<(Guid ActorId, Guid ParticipationId)> RefreshAsync(AtprotoVerifiedOAuthSession session,
        DateTime indexedAt, CancellationToken cancellationToken)
    {
        RequireCurrent();
        if (session.Did.Value != Did || Context.Database.CurrentTransaction is null || _refreshed)
            throw new UnauthorizedAccessException("Expected one verified sign-in for the original DID.");

        var active = await (
            from member in Context.TenantUsers
            join identity in Context.AtprotoIdentities on member.ActorId equals identity.ActorId
            where member.Id == membershipId && identity.ActorId == actorId
                && member.TenantId == TenantId && member.UserId == userId && !member.IsDeleted
                && member.StatusId == (int)TenantUserStatusEnum.Active && !member.User.IsDeleted
                && member.Tenant.TenantStatusId == (int)TenantStatusEnum.Active
                && identity.Did == Did && !identity.IsDeleted && identity.IsActive && !identity.IsSuspended
                && identity.Actor.UserId == userId && identity.Actor.ActorTypeId == (int)ActorTypeEnum.User
                && !identity.Actor.IsDeleted && !identity.Actor.IsSuspended
            select new { identity.Id, identity.ActorId, identity.ConcurrencyStamp, ParticipationId = member.Id })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new UnauthorizedAccessException("The linked personal identity or membership is unavailable.");

        _originalSessionStamp = await Sessions.Select(row => (Guid?)row.ConcurrencyStamp)
            .SingleOrDefaultAsync(cancellationToken);
        var metadata = new AtprotoIdentity(session.Did);
        metadata.RefreshVerifiedMetadata(session.Did, session.Handle, session.PdsUri.AbsoluteUri, null, indexedAt);
        int updated = await Context.AtprotoIdentities
            .Where(identity => identity.Id == active.Id && identity.ActorId == active.ActorId
                && identity.Did == Did && identity.ConcurrencyStamp == active.ConcurrencyStamp)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(identity => identity.Handle, metadata.Handle)
                .SetProperty(identity => identity.PdsHost, metadata.PdsHost)
                .SetProperty(identity => identity.LastResolvedAt, indexedAt)
                .SetProperty(identity => identity.LastSeenAt, indexedAt)
                .SetProperty(identity => identity.UpdatedAt, indexedAt)
                .SetProperty(identity => identity.UpdatedBy, userId)
                .SetProperty(identity => identity.ConcurrencyStamp, Guid.CreateVersion7()), cancellationToken);
        if (updated != 1) throw new DbUpdateConcurrencyException("The linked DID changed during sign-in.");
        RequireCurrent();
        _refreshed = true;
        return (active.ActorId, active.ParticipationId);
    }

    internal override async Task RequirePersistedSessionAsync(AtprotoSessionBootstrapResult result, CancellationToken token)
    {
        RequireCurrent();
        var stamp = await Sessions.Select(row => (Guid?)row.ConcurrencyStamp).SingleOrDefaultAsync(token);
        if (!_refreshed || result.ActorId != actorId || result.ParticipationId != membershipId
            || result.UserId != userId || stamp is null || stamp == Guid.Empty || stamp == _originalSessionStamp)
            throw new UnauthorizedAccessException("The verified session was not renewed for the linked account.");
        RequireCurrent();
    }
}
