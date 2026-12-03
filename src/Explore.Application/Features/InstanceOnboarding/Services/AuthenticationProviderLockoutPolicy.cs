using Explore.Application.DTOs.Onboarding;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;

namespace Explore.Application.Features.InstanceOnboarding.Services;

public static class AuthenticationProviderLockoutPolicy
{
    public static bool PreservesCurrentAdministratorAccess(
        IReadOnlyCollection<UserExternalLogin> userExternalLogins,
        AuthProviderConfigurationDto configuration)
    {
        if (!AuthenticationCredentialAuthorities.IsSupported(configuration.CredentialAuthority))
            return false;

        return userExternalLogins.Any(login => (AuthenticationProviderKind)login.AuthenticationProviderId switch
        {
            AuthenticationProviderKind.Local => configuration.CredentialAuthority == AuthenticationCredentialAuthorities.Local,
            AuthenticationProviderKind.Keycloak => configuration.CredentialAuthority == AuthenticationCredentialAuthorities.Keycloak,
            AuthenticationProviderKind.Atproto => configuration.AtprotoEnabled,
            _ => false
        });
    }
}
