using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.Authentication.Atproto.Handlers.Commands;
using Explore.Application.Features.Users.Handlers.Commands;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.Authentication.Atproto.Services;
using Explore.Application.Contracts.Services;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Explore.Persistence.Database;

/// <summary>One verified claimant, one pending generation and one tenant on the same connection.</summary>
internal sealed class ConfiguredSetupOwner(
    ExploreDbContextExecutionLease lease, TrustedSetupSettingsSource source,
    ITrustedSetupSettingsAuthorityLease proof, InstanceBootstrapState pending)
{
    private readonly Guid _generationId = pending.Id;
    private readonly DeploymentMode _deployment = pending.DeploymentMode;
    private readonly string? _configuration = pending.ConfigurationFingerprint;

    internal void RequirePending(InstanceBootstrapState? current)
    {
        if (current is not { Status: InstanceBootstrapStatus.Pending, Mode: InstanceBootstrapMode.ConfiguredAdministrator }
            || current.Id != _generationId || current.Generation != source.ConfiguredGeneration
            || current.ProviderKind != source.Account?.ProviderKind || current.DeploymentMode != _deployment
            || current.SelectorFingerprint != source.ConfiguredFingerprint
            || current.ConfigurationFingerprint != _configuration)
            throw new UnauthorizedAccessException("The selected administrator generation changed.");
        proof.RequireCurrentTime();
    }

    internal void RequireSource(TrustedSetupSettingsSource actual)
    {
        if (actual.EnrollmentTenantId != source.EnrollmentTenantId || actual.Account != source.Account
            || actual.ConfiguredAccount != source.ConfiguredAccount || actual.ConfiguredGeneration != source.ConfiguredGeneration
            || actual.ConfiguredFingerprint != source.ConfiguredFingerprint || actual.ConfiguredSettings != source.ConfiguredSettings
            || actual.ConfiguredProfile != source.ConfiguredProfile || actual.Local is not null)
            throw new UnauthorizedAccessException("The configured administrator binding changed.");
    }

    internal async Task RequireCurrentAsync(ExploreDbContext context, CancellationToken token)
    {
        lease.RequireOriginalOwner(context);
        if (!ReferenceEquals(context.SetupOwner, this) || context.TenantFilterTenantId != source.EnrollmentTenantId
            || context.IsTenantFilterBypassed || context.IsTenantRetirementOwner || context.IsConfigurationInstanceImportOwner)
            throw new UnauthorizedAccessException("The configured setup owner changed.");
        await proof.RequireCurrentAsync(token);
        lease.RequireOriginalOwner(context);
    }

    internal void RequireCurrentTime() => proof.RequireCurrentTime();
    internal AuthenticationProviderKind Provider => source.Account!.ProviderKind;

    internal async Task RequirePersistedSessionAsync(ExploreDbContext context,
        AtprotoSessionBootstrapResult result, CancellationToken token)
    {
        if (result.UserId is not { } userId || userId == Guid.Empty
            || result.ParticipationId is not { } memberId || memberId == Guid.Empty)
            throw new UnauthorizedAccessException("Expected a complete first session.");
        var tenantId = source.EnrollmentTenantId!.Value;
        var did = source.Account!.Value;
        const string provider = RepositoryBackedAtprotoSession.Provider;
        RequireFirstSession(context, tenantId, userId, provider, did);
        if (!await context.TenantUsers.AnyAsync(member =>
                member.TenantId == tenantId && member.Id == memberId && member.UserId == userId, token)
            || !await context.UserAuthenticationTokens.AnyAsync(session =>
                session.TenantId == tenantId && session.UserId == userId
                && session.Provider == provider && session.SubjectDid == did, token))
            throw new UnauthorizedAccessException("The enrolled administrator has no persisted first session.");
        RequireFirstSession(context, tenantId, userId, provider, did);
    }

    internal void RequireFirstSession(ExploreDbContext context, Guid tenantId, Guid userId, string provider, string did)
    {
        lease.RequireOriginalOwner(context);
        if (Provider != AuthenticationProviderKind.Atproto || provider != RepositoryBackedAtprotoSession.Provider
            || did != source.Account!.Value
            || tenantId != source.EnrollmentTenantId || context.Database.CurrentTransaction is null
            || !context.UserExternalLogins.Local.Any(login => login.UserId == userId && login.ProviderKey == did
                && login.AuthenticationProviderId == (int)Provider))
            throw new UnauthorizedAccessException("Expected the original configured session binding.");
        proof.RequireCurrentTime();
    }

    internal AtprotoPlatformAccount RequireEnrolledAccount(ExploreDbContext context, UserExternalLogin login)
    {
        lease.RequireOriginalOwner(context);
        if (Provider != AuthenticationProviderKind.Atproto || context.Database.CurrentTransaction is null
            || login.AuthenticationProviderId != (int)Provider || login.ProviderKey != source.Account!.Value)
            throw new UnauthorizedAccessException("Expected the verified AT claimant in its original transaction.");
        // The claim just inserted this graph. Reuse it without granting reads of unrelated PII.
        var stored = context.UserExternalLogins.Local.Single(row => row.Id == login.Id && row.UserId == login.UserId
            && row.ProviderKey == login.ProviderKey && row.AuthenticationProviderId == login.AuthenticationProviderId);
        var user = context.Users.Local.Single(row => row.Id == stored.UserId && !row.IsDeleted);
        var actor = context.Actors.Local.Single(row => row.UserId == user.Id && !row.IsDeleted && !row.IsSuspended
            && row.ActorTypeId == (int)ActorTypeEnum.User);
        return new(user, actor, stored);
    }
}

internal sealed class ConfiguredSetupScopeFactory(
    IServiceScopeFactory scopes, ITenantContextAccessor tenant, ITrustedSetupSettingsAuthority authority,
    ConfiguredSetupDatabase database) : IConfiguredSetupScopeFactory
{
    public async Task<IConfiguredSetupScope> OpenAsync(TrustedSetupSettingsSource source,
        InstanceBootstrapState pending, CancellationToken cancellationToken)
    {
        if (source.EnrollmentTenantId is not { } id || id == Guid.Empty || tenant.TenantId != id
            || source.Account is null || source.Account != source.ConfiguredAccount || source.Local is not null
            || source.Account.ProviderKind is not (AuthenticationProviderKind.Keycloak or AuthenticationProviderKind.Atproto))
            throw new UnauthorizedAccessException("Only a verified external claimant can open configured setup.");

        var proof = await authority.CaptureAsync(source, cancellationToken);
        await proof.RequireCurrentAsync(cancellationToken);
        var scope = scopes.CreateAsyncScope();
        ExploreDbContext? unowned = null;
        try
        {
            var services = scope.ServiceProvider;
            services.GetRequiredService<ITenantContextAccessor>().BindExecutionTenant(id);
            var lease = services.GetRequiredService<ExploreDbContextExecutionLease>();
            var owner = new ConfiguredSetupOwner(lease, source, proof, pending);
            owner.RequirePending(pending);
            var context = unowned = new ExploreDbContext(database.Options)
            {
                TenantContext = services.GetRequiredService<ITenantContext>(),
                SetupOwner = owner
            };
            context.BindTenantLease();
            await context.Database.OpenConnectionAsync(cancellationToken);
            lease.Bind(context, id);
            if (!ReferenceEquals(context, services.GetRequiredService<ExploreDbContext>()))
                throw new InvalidOperationException("The child scope did not retain the setup owner.");
            unowned = null;
            await owner.RequireCurrentAsync(context, cancellationToken);
            return new SelectedScope(scope, context, owner);
        }
        catch
        {
            try { if (unowned is not null) await unowned.DisposeAsync(); }
            finally { await scope.DisposeAsync(); }
            throw;
        }
    }

    private sealed class SelectedScope(AsyncServiceScope scope, ExploreDbContext context, ConfiguredSetupOwner owner)
        : IConfiguredSetupScope
    {
        public BootstrapAtprotoSessionCommandHandler Atproto => owner.Provider == AuthenticationProviderKind.Atproto
            ? scope.ServiceProvider.GetRequiredService<BootstrapAtprotoSessionCommandHandler>()
            : throw new UnauthorizedAccessException("Expected an AT Protocol setup scope.");
        public SyncUserCommandHandler Keycloak => owner.Provider == AuthenticationProviderKind.Keycloak
            ? scope.ServiceProvider.GetRequiredService<SyncUserCommandHandler>()
            : throw new UnauthorizedAccessException("Expected a Keycloak setup scope.");

        public AtprotoPlatformAccount RequireEnrolledAccount(UserExternalLogin login) =>
            owner.RequireEnrolledAccount(context, login);
        public Task<AtprotoSessionBootstrapResult> ExecuteAtprotoAsync(
            Func<CancellationToken, Task<AtprotoSessionBootstrapResult>> enrollment, CancellationToken cancellationToken) =>
            ((EfCoreUnitOfWork)scope.ServiceProvider.GetRequiredService<IUnitOfWork>())
                .ExecuteConfiguredAtprotoAsync(enrollment, cancellationToken);

        public ValueTask DisposeAsync() => scope.DisposeAsync();
    }
}

internal sealed class ConfiguredSetupDatabase
{
    internal DbContextOptions<ExploreDbContext> Options { get; }

    internal ConfiguredSetupDatabase(PrimaryDatabaseConnectionOptions runtime, PrimaryDatabaseConnectionOptions global,
        PrimaryDatabaseConnectionOptions selected, PostgresNativeQueueEnrollment enrollment)
    {
        enrollment.Validate();
        if (runtime.Provider != PrimaryDatabaseProvider.PostgreSql || selected.Role != PrimaryDatabaseRole.ConfiguredSetup
            || selected.Username != enrollment.ConfiguredSetupLogin || selected.Password == runtime.Password
            || selected.Password == global.Password
            || (selected with { Role = runtime.Role, Username = runtime.Username, Password = runtime.Password }) != runtime)
            throw new InvalidOperationException("configured_setup_database_mismatch");
        var builder = new DbContextOptionsBuilder<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, selected);
        builder.AddInterceptors(PostgresTenantSessionInterceptor.ForConfiguredSetup(enrollment));
        Options = builder.Options;
    }
}
