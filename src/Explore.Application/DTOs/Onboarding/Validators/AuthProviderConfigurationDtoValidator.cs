using FluentValidation;
using Explore.Domain.Constants;

namespace Explore.Application.DTOs.Onboarding.Validators;

public class AuthProviderConfigurationDtoValidator : AbstractValidator<AuthProviderConfigurationDto>
{
    public AuthProviderConfigurationDtoValidator(
        AuthProviderConfigurationDto? authoritativeCurrentConfiguration = null)
    {
        RuleFor(x => x.CredentialAuthority)
            .Must(AuthenticationCredentialAuthorities.IsSupported)
            .WithMessage("Credential authority must be local, keycloak, or none.");

        When(x => x.CredentialAuthority == AuthenticationCredentialAuthorities.None, () =>
        {
            RuleFor(x => x.AtprotoEnabled)
                .Equal(true)
                .WithMessage("AT Protocol must be enabled when there is no credential authority.");
        });

        When(x => x.CredentialAuthority == AuthenticationCredentialAuthorities.Keycloak, () =>
        {
            RuleFor(x => x.KeycloakAuthority)
                .NotEmpty()
                .WithMessage("Keycloak authority URL is required when Keycloak is enabled.");

            RuleFor(x => x.KeycloakClientId)
                .NotEmpty()
                .WithMessage("Keycloak client ID is required when Keycloak is enabled.");

            RuleFor(x => x.KeycloakClientSecretOwnership)
                .Must((configuration, _) => CanReuseConfiguredKeycloakSecret(
                    authoritativeCurrentConfiguration, configuration))
                .WithMessage("The selected deployment authority must have a configured Keycloak credential for the requested client.");
        });

        When(x => x.AtprotoEnabled, () =>
        {
            RuleFor(x => x.AtprotoPublicUrl)
                .NotEmpty()
                .WithMessage("A publicly accessible URL is required when ATProto login is enabled.");

            RuleFor(x => x.AtprotoPublicUrl)
                .Must(BeAValidUrl)
                .When(x => !string.IsNullOrWhiteSpace(x.AtprotoPublicUrl))
                .WithMessage("ATProto public URL must be a valid URL.");
        });

    }

    private static bool CanReuseConfiguredKeycloakSecret(
        AuthProviderConfigurationDto? current,
        AuthProviderConfigurationDto requested)
    {
        return current?.KeycloakClientSecretOwnership.Configured == true
               && string.Equals(
                   current.KeycloakAuthority,
                   requested.KeycloakAuthority,
                   StringComparison.Ordinal)
               && string.Equals(
                   current.KeycloakClientId,
                   requested.KeycloakClientId,
                   StringComparison.Ordinal);
    }

    private static bool BeAValidUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
