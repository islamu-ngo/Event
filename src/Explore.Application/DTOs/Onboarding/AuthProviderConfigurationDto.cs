using Explore.Application.DTOs.Secrets;
using Explore.Domain.Constants;

namespace Explore.Application.DTOs.Onboarding;

public sealed record AuthProviderConfigurationDto
{
    // Populated only by public read presentation, never used as mutation authority.
    public Explore.Application.DTOs.PublicExperience.VisitorAccessCapabilityDto? VisitorAccess { get; init; }

    public string CredentialAuthority { get; init; } = AuthenticationCredentialAuthorities.Local;
    public bool LockCredentialAuthority { get; init; }

    // Keycloak
    public string KeycloakAuthority { get; init; } = string.Empty;
    public string KeycloakClientId { get; init; } = string.Empty;
    public bool KeycloakDetectedFromEnvironment { get; init; }
    public SecretOwnershipDto KeycloakClientSecretOwnership { get; init; } = new();

    // ATProto Login
    public bool AtprotoEnabled { get; init; }
    public string AtprotoPublicUrl { get; init; } = string.Empty;

    public string? UnsupportedProviderMessage { get; init; }

    public global::Explore.Domain.Enums.PublicOnboardingPolicy KeycloakPublicOnboardingPolicy { get; init; }
    public string KeycloakPublicSignupUrl { get; init; } = string.Empty;

    // Lock flags (for multi-tenant override control)
    public bool LockAtprotoEnabled { get; init; }
}
