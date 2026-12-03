using Explore.Application.Contracts.Infrastructure;
using Explore.Domain.Enums;
using Explore.ServiceDefaults.Configuration;
using Microsoft.Extensions.Options;

namespace Explore.Infrastructure.Authentication;

internal sealed class RuntimeAuthenticationProviderDispatcher(IOptions<AuthenticationDeploymentOptions> deployment)
    : IAuthenticationProviderDispatcher, IAuthenticationProviderModeCacheInvalidator
{
    public Task<AuthenticationProviderKind> GetActivePrimaryProviderAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(deployment.Value.CredentialAuthority switch
        {
            "local" => AuthenticationProviderKind.Local,
            "keycloak" => AuthenticationProviderKind.Keycloak,
            // The Phase 4A dispatcher still exposes a provider enum, not the two deployment axes.
            "none" when deployment.Value.AtprotoEnabled is true => AuthenticationProviderKind.Atproto,
            _ => throw new InvalidOperationException("The deployment credential authority is invalid.")
        });
    }

    // The existing runtime write contract still invalidates provider mode; deployment has no cache.
    public void InvalidateInstanceMode() { }
}
