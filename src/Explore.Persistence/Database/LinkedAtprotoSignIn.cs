using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Features.Authentication.Atproto.Handlers.Commands;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Explore.Persistence.Database;

internal sealed class LinkedAtprotoSignInFactory(
    IServiceScopeFactory scopes, ITenantContextAccessor tenant, CaptureAtprotoBridge captureBridge,
    LinkedAtprotoDatabase database) : ILinkedAtprotoSignInFactory
{
    public async Task<ILinkedAtprotoSignIn> OpenAsync(ProviderAccountKey account, TenantUser membership,
        UserExternalLogin login, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        Guid tenantId = membership.TenantId;
        if (membership.ActorId is not { } actorId || actorId == Guid.Empty || membership.Id == Guid.Empty
            || membership.UserId != login.UserId)
            throw new UnauthorizedAccessException("Expected an existing personal tenant membership.");
        if (tenantId == Guid.Empty || tenant.TenantId != tenantId || account.ProviderKind != AuthenticationProviderKind.Atproto
            || login.UserId == Guid.Empty || login.Id == Guid.Empty || login.ProviderKey != account.Value
            || login.AuthenticationProviderId != (int)account.ProviderKind)
            throw new UnauthorizedAccessException("Expected a linked AT Protocol account in the request tenant.");

        var requireBridge = captureBridge(principal, tenantId, account);
        var scope = scopes.CreateAsyncScope();
        ExploreDbContext? unowned = null;
        try
        {
            var services = scope.ServiceProvider;
            services.GetRequiredService<ITenantContextAccessor>().BindExecutionTenant(tenantId);
            var lease = services.GetRequiredService<ExploreDbContextExecutionLease>();
            var context = unowned = new ExploreDbContext(database.Options)
            {
                TenantContext = services.GetRequiredService<ITenantContext>()
            };
            var owner = new LinkedAtprotoSignIn(scope, context, lease, database.Enrollment, requireBridge,
                tenantId, login.Id, login.UserId, account.Value, membership.Id, actorId);
            context.LinkedSignIn = owner;
            context.BindTenantLease();
            await context.Database.OpenConnectionAsync(cancellationToken);
            lease.Bind(context, tenantId);
            if (!ReferenceEquals(context, services.GetRequiredService<ExploreDbContext>()))
                throw new InvalidOperationException("The selected sign-in context changed.");
            unowned = null;
            owner.RequireOriginalLogin(login);
            return owner;
        }
        catch
        {
            try { if (unowned is not null) await unowned.DisposeAsync(); }
            finally { await scope.DisposeAsync(); }
            throw;
        }
    }
}

internal sealed class LinkedAtprotoSignIn(
    AsyncServiceScope scope, ExploreDbContext context, ExploreDbContextExecutionLease lease,
    PostgresNativeQueueEnrollment enrollment, Action requireBridge,
    Guid tenantId, Guid loginId, Guid userId, string did, Guid membershipId, Guid actorId) : ILinkedAtprotoSignIn
{
    private Guid? _originalSessionStamp;
    private bool _refreshed;

    public BootstrapAtprotoSessionCommandHandler Atproto =>
        scope.ServiceProvider.GetRequiredService<BootstrapAtprotoSessionCommandHandler>();

    public Task<AtprotoSessionBootstrapResult> ExecuteAtprotoAsync(
        Func<CancellationToken, Task<AtprotoSessionBootstrapResult>> enrollmentOperation, CancellationToken cancellationToken) =>
        ((EfCoreUnitOfWork)scope.ServiceProvider.GetRequiredService<IUnitOfWork>())
            .ExecuteAtprotoSessionAsync(enrollmentOperation, cancellationToken);

    public ValueTask DisposeAsync() => scope.DisposeAsync();

    public void RequireOriginalLogin(UserExternalLogin? login)
    {
        RequireCurrent();
        if (login is null || login.Id != loginId || login.UserId != userId || login.ProviderKey != did
            || login.AuthenticationProviderId != (int)AuthenticationProviderKind.Atproto)
            throw new UnauthorizedAccessException("The original AT Protocol login changed.");
    }

    internal void RequireCurrent()
    {
        requireBridge();
        lease.RequireOriginalOwner(context);
        if (!ReferenceEquals(context.LinkedSignIn, this) || context.SetupOwner is not null
            || context.TenantFilterTenantId != tenantId || context.IsTenantFilterBypassed)
            throw new UnauthorizedAccessException("The tenant sign-in owner changed.");
    }

    internal void RequireSession(Guid tenant, Guid user, string provider, string subjectDid)
    {
        RequireCurrent();
        if (!_refreshed || context.Database.CurrentTransaction is null
            || tenant != tenantId || user != userId || provider != RepositoryBackedAtprotoSession.Provider || subjectDid != did)
            throw new UnauthorizedAccessException("Expected the original linked AT Protocol session.");
    }

    internal async Task RequireReadyAsync(CancellationToken token)
    {
        RequireCurrent();
        await PostgresAtprotoSignInPermissions.Permissions.RequireReadyAsync(context, enrollment,
            enrollment.AtprotoSignInLogin!, token);
        RequireCurrent();
    }

    private IQueryable<UserAuthenticationToken> Sessions =>
        context.UserAuthenticationTokens.Where(session => session.TenantId == tenantId && session.UserId == userId
            && session.SubjectDid == did && session.Provider == RepositoryBackedAtprotoSession.Provider);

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
        if (session.Did.Value != did || context.Database.CurrentTransaction is null || _refreshed)
            throw new UnauthorizedAccessException("Expected one verified sign-in for the original DID.");

        var active = await (
            from member in context.TenantUsers
            join identity in context.AtprotoIdentities on member.ActorId equals identity.ActorId
            where member.Id == membershipId && identity.ActorId == actorId
                && member.TenantId == tenantId && member.UserId == userId && !member.IsDeleted
                && member.StatusId == (int)TenantUserStatusEnum.Active && !member.User.IsDeleted
                && member.Tenant.TenantStatusId == (int)TenantStatusEnum.Active
                && identity.Did == did && !identity.IsDeleted && identity.IsActive && !identity.IsSuspended
                && identity.Actor.UserId == userId && identity.Actor.ActorTypeId == (int)ActorTypeEnum.User
                && !identity.Actor.IsDeleted && !identity.Actor.IsSuspended
            select new { identity.Id, identity.ActorId, identity.ConcurrencyStamp, ParticipationId = member.Id })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new UnauthorizedAccessException("The linked personal identity or membership is unavailable.");

        _originalSessionStamp = await Sessions.Select(row => (Guid?)row.ConcurrencyStamp)
            .SingleOrDefaultAsync(cancellationToken);
        var metadata = new AtprotoIdentity(session.Did);
        metadata.RefreshVerifiedMetadata(session.Did, session.Handle, session.PdsUri.AbsoluteUri, null, indexedAt);
        int updated = await context.AtprotoIdentities
            .Where(identity => identity.Id == active.Id && identity.ActorId == active.ActorId
                && identity.Did == did && identity.ConcurrencyStamp == active.ConcurrencyStamp)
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

    internal async Task RequirePersistedSessionAsync(AtprotoSessionBootstrapResult result, CancellationToken token)
    {
        RequireCurrent();
        var stamp = await Sessions.Select(row => (Guid?)row.ConcurrencyStamp).SingleOrDefaultAsync(token);
        if (!_refreshed || result.ActorId != actorId || result.ParticipationId != membershipId
            || result.UserId != userId || stamp is null || stamp == Guid.Empty || stamp == _originalSessionStamp)
            throw new UnauthorizedAccessException("The verified session was not renewed for the linked account.");
        RequireCurrent();
    }
}

internal sealed class LinkedAtprotoDatabase
{
    internal DbContextOptions<ExploreDbContext> Options { get; }
    internal PostgresNativeQueueEnrollment Enrollment { get; }

    internal LinkedAtprotoDatabase(PrimaryDatabaseConnectionOptions runtime, PrimaryDatabaseConnectionOptions global,
        PrimaryDatabaseConnectionOptions selected, PostgresNativeQueueEnrollment enrollment)
    {
        enrollment.RequireDedicatedDatabase(runtime, global, selected, PrimaryDatabaseRole.AtprotoSignIn);
        Enrollment = enrollment;
        var builder = new DbContextOptionsBuilder<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, selected);
        builder.AddInterceptors(PostgresTenantSessionInterceptor.Instance);
        Options = builder.Options;
    }
}
