using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Features.Authentication.Atproto.Handlers.Commands;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain.Enums;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Explore.Persistence.Database;

internal abstract class AtprotoSessionDatabase
{
    internal DbContextOptions<ExploreDbContext> Options { get; }
    internal PostgresNativeQueueEnrollment Enrollment { get; }

    protected AtprotoSessionDatabase(PrimaryDatabaseConnectionOptions runtime, PrimaryDatabaseConnectionOptions global,
        PrimaryDatabaseConnectionOptions selected, PostgresNativeQueueEnrollment enrollment, PrimaryDatabaseRole purpose)
    {
        enrollment.RequireDedicatedDatabase(runtime, global, selected, purpose);
        Enrollment = enrollment;
        var builder = new DbContextOptionsBuilder<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, selected);
        builder.AddInterceptors(PostgresTenantSessionInterceptor.Instance);
        Options = builder.Options;
    }
}

internal sealed class LinkedAtprotoDatabase(PrimaryDatabaseConnectionOptions runtime, PrimaryDatabaseConnectionOptions global,
    PrimaryDatabaseConnectionOptions selected, PostgresNativeQueueEnrollment enrollment)
    : AtprotoSessionDatabase(runtime, global, selected, enrollment, PrimaryDatabaseRole.AtprotoSignIn);

internal sealed class AtprotoEnrollmentDatabase(PrimaryDatabaseConnectionOptions runtime, PrimaryDatabaseConnectionOptions global,
    PrimaryDatabaseConnectionOptions selected, PostgresNativeQueueEnrollment enrollment)
    : AtprotoSessionDatabase(runtime, global, selected, enrollment, PrimaryDatabaseRole.AtprotoEnrollment);

internal sealed class AtprotoSessionFactory(IServiceScopeFactory scopes, ITenantContextAccessor tenant,
    CaptureAtprotoBridge captureBridge)
{
    internal async Task<TOwner> OpenAsync<TOwner>(AtprotoSessionDatabase database, ProviderAccountKey account,
        Guid tenantId, ClaimsPrincipal principal, Func<AtprotoSessionLease, TOwner> createOwner, CancellationToken token)
        where TOwner : AtprotoSessionOwner
    {
        if (tenantId == Guid.Empty || tenant.TenantId != tenantId || account.ProviderKind != AuthenticationProviderKind.Atproto)
            throw new UnauthorizedAccessException("Expected a verified AT Protocol account in the request tenant.");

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
            var owner = createOwner(new AtprotoSessionLease
            {
                Scope = scope,
                Context = context,
                ExecutionLease = lease,
                Enrollment = database.Enrollment,
                RequireBridge = requireBridge,
                TenantId = tenantId,
                Did = account.Value
            });
            context.AtprotoOwner = owner;
            context.BindTenantLease();
            await context.Database.OpenConnectionAsync(token);
            lease.Bind(context, tenantId);
            unowned = null;
            if (!ReferenceEquals(context, services.GetRequiredService<ExploreDbContext>()))
                throw new InvalidOperationException("The selected AT Protocol context changed.");
            owner.RequireCurrent();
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

internal sealed class AtprotoSessionLease
{
    public required AsyncServiceScope Scope { get; init; }
    public required ExploreDbContext Context { get; init; }
    public required ExploreDbContextExecutionLease ExecutionLease { get; init; }
    public required PostgresNativeQueueEnrollment Enrollment { get; init; }
    public required Action RequireBridge { get; init; }
    public required Guid TenantId { get; init; }
    public required string Did { get; init; }
}

internal abstract class AtprotoSessionOwner(AtprotoSessionLease session) : IAtprotoSessionScope
{
    protected ExploreDbContext Context => session.Context;
    protected Guid TenantId => session.TenantId;
    protected string Did => session.Did;
    protected PostgresNativeQueueEnrollment Enrollment => session.Enrollment;
    public BootstrapAtprotoSessionCommandHandler Atproto =>
        session.Scope.ServiceProvider.GetRequiredService<BootstrapAtprotoSessionCommandHandler>();

    public Task<AtprotoSessionBootstrapResult> ExecuteAtprotoAsync(
        Func<CancellationToken, Task<AtprotoSessionBootstrapResult>> enrollmentOperation, CancellationToken cancellationToken) =>
        ((EfCoreUnitOfWork)session.Scope.ServiceProvider.GetRequiredService<IUnitOfWork>())
            .ExecuteAtprotoSessionAsync(enrollmentOperation, cancellationToken);

    public ValueTask DisposeAsync() => session.Scope.DisposeAsync();

    internal void RequireCurrent()
    {
        session.RequireBridge();
        session.ExecutionLease.RequireOriginalOwner(Context);
        if (!ReferenceEquals(Context.AtprotoOwner, this) || Context.SetupOwner is not null
            || Context.TenantFilterTenantId != TenantId || Context.IsTenantFilterBypassed)
            throw new UnauthorizedAccessException("The tenant sign-in owner changed.");
    }

    internal abstract Task RequireReadyAsync(CancellationToken token);
    internal abstract Task RequirePersistedSessionAsync(AtprotoSessionBootstrapResult result, CancellationToken token);
    internal abstract void RequireSession(Guid tenant, Guid user, string provider, string subjectDid);
}
