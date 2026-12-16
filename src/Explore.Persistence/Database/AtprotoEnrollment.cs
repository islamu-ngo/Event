using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.Authentication.Atproto.Services;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain.Enums;
using Explore.Persistence.Schema;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Database;

internal sealed class AtprotoEnrollmentFactory(AtprotoSessionFactory factory, AtprotoEnrollmentDatabase database)
    : IAtprotoEnrollmentFactory
{
    public async Task<IAtprotoEnrollment> OpenAsync(ProviderAccountKey account, Guid tenantId, ClaimsPrincipal principal,
        CancellationToken cancellationToken) =>
        await factory.OpenAsync(database, account, tenantId, principal,
            session => new AtprotoEnrollment(session), cancellationToken);
}

internal sealed class AtprotoEnrollment(AtprotoSessionLease lease) : AtprotoSessionOwner(lease), IAtprotoEnrollment
{
    private AtprotoJitAccountIds? _account;

    public void BindNewAccount(AtprotoJitAccountIds ids)
    {
        RequireCurrent();
        if (Context.Database.CurrentTransaction is null || _account is not null || ids.UserId == Guid.Empty
            || ids.ExternalLoginId == Guid.Empty || ids.ActorId == Guid.Empty)
            throw new UnauthorizedAccessException("Expected a single new personal account.");
        _account = ids;
    }

    internal override async Task RequireReadyAsync(CancellationToken token)
    {
        RequireCurrent();
        await PostgresAtprotoEnrollmentPermissions.Permissions.RequireReadyAsync(Context, Enrollment,
            Enrollment.AtprotoEnrollmentLogin!, token);
        if (!await Context.Tenants.AnyAsync(tenant => tenant.Id == TenantId
            && tenant.TenantStatusId == (int)TenantStatusEnum.Active, token))
            throw new UnauthorizedAccessException("The selected tenant is not active.");
        RequireCurrent();
    }

    internal override void RequireSession(Guid tenant, Guid user, string provider, string subjectDid)
    {
        RequireCurrent();
        if (Context.Database.CurrentTransaction is null || tenant != TenantId || user != _account?.UserId
            || provider != RepositoryBackedAtprotoSession.Provider || subjectDid != Did)
            throw new UnauthorizedAccessException("Expected the first session of the verified account.");
    }

    internal override async Task RequirePersistedSessionAsync(AtprotoSessionBootstrapResult result, CancellationToken token)
    {
        RequireCurrent();
        if (_account is not { } account || result.UserId != account.UserId || result.ActorId != account.ActorId
            || result.ParticipationId is not { } memberId || memberId == Guid.Empty
            || !await Context.UserExternalLogins.AnyAsync(login => login.Id == account.ExternalLoginId
                && login.UserId == account.UserId && login.AuthenticationProviderId == (int)AuthenticationProviderKind.Atproto
                && login.ProviderKey == Did, token)
            || !await Context.AtprotoIdentities.AnyAsync(identity => identity.Did == Did
                && identity.ActorId == account.ActorId && identity.IsActive && !identity.IsSuspended, token)
            || !await Context.TenantUsers.AnyAsync(member => member.TenantId == TenantId && member.Id == memberId
                && member.UserId == account.UserId && member.ActorId == account.ActorId
                && member.StatusId == (int)TenantUserStatusEnum.Active, token)
            || !await Context.UserAuthenticationTokens.AnyAsync(session => session.TenantId == TenantId
                && session.UserId == account.UserId && session.SubjectDid == Did
                && session.Provider == RepositoryBackedAtprotoSession.Provider, token))
            throw new UnauthorizedAccessException("The personal enrollment and its first session must commit together.");
        RequireCurrent();
    }
}
