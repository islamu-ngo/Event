using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Features.Authentication.Atproto.Handlers.Commands;
using Explore.Application.Features.Users.Handlers.Commands;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.Authentication.Atproto.Services;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Domain;
using Explore.Domain.Enums;

namespace Explore.Application.Features.InstanceOnboarding.Services;

/// <summary>Only a pending, independently verified external claimant can request a dedicated owner.</summary>
public sealed class ConfiguredSetupSelection(
    IInstanceBootstrapStateReader states,
    IConfiguredAdministratorBootstrapProvider provider,
    IConfiguredSetupScopeFactory scopes)
{
    internal async Task<IConfiguredSetupScope?> SelectAsync(ProviderAccountKey account, Guid tenantId,
        ClaimsPrincipal? principal, CancellationToken token)
    {
        if (account.ProviderKind is not (AuthenticationProviderKind.Atproto or AuthenticationProviderKind.Keycloak))
            return null;
        var binding = await provider.GetVerifiedBindingAsync(account, token);
        if (binding is null) return null;
        var state = await states.GetCurrent(token);
        if (state?.Status == InstanceBootstrapStatus.Completed) return null;
        if (principal is null || tenantId == Guid.Empty || binding.AccountKey != account
            || state is not { Mode: InstanceBootstrapMode.ConfiguredAdministrator, Status: InstanceBootstrapStatus.Pending }
            || state.ProviderKind != account.ProviderKind || state.Generation != binding.Generation
            || state.SelectorFingerprint != binding.IdentityFingerprint)
            throw new UnauthorizedAccessException("Configured first sign-in requires the original pending selector.");

        var source = new TrustedSetupSettingsSource(account, binding, null)
        {
            EnrollmentPrincipal = principal,
            EnrollmentTenantId = tenantId
        };
        return await scopes.OpenAsync(source, state, token);
    }
}

public interface IConfiguredSetupScopeFactory
{
    Task<IConfiguredSetupScope> OpenAsync(TrustedSetupSettingsSource source,
        InstanceBootstrapState pending, CancellationToken cancellationToken);
}

public interface IConfiguredSetupScope : IAsyncDisposable
{
    BootstrapAtprotoSessionCommandHandler Atproto { get; }
    SyncUserCommandHandler Keycloak { get; }
    AtprotoPlatformAccount RequireEnrolledAccount(UserExternalLogin login);
    Task<AtprotoSessionBootstrapResult> ExecuteAtprotoAsync(
        Func<CancellationToken, Task<AtprotoSessionBootstrapResult>> enrollment, CancellationToken cancellationToken);
}
