using Microsoft.Extensions.Configuration;

namespace Explore.ServiceDefaults.Configuration;

public sealed class AuthenticationDeploymentOptions
{
    public const string CredentialAuthorityKey = "Authentication:CredentialAuthority";
    public const string AtprotoEnabledKey = "Authentication:Atproto:Enabled";
    public const string DefaultKeycloakAudience = "islamu-event-api";

    public string CredentialAuthority { get; init; } = "local";
    public bool? AtprotoEnabled { get; init; } = false;
    internal string? BootstrapProvider { get; init; }
    internal string? KeycloakClientId { get; init; }
    internal string KeycloakAudience { get; init; } = DefaultKeycloakAudience;

    public bool AllowsSignIn(string provider) => provider switch
    {
        "local" => CredentialAuthority == "local",
        "keycloak" => CredentialAuthority == "keycloak",
        "atproto" => AtprotoEnabled is true,
        _ => false
    };

    public static AuthenticationDeploymentOptions BindFrom(IConfiguration configuration)
    {
        string? enabled = configuration[AtprotoEnabledKey] ?? configuration["AUTHENTICATION_ATPROTO_ENABLED"];
        return new()
        {
            CredentialAuthority = (configuration[CredentialAuthorityKey]
                ?? configuration["AUTHENTICATION_CREDENTIAL_AUTHORITY"] ?? "local").Trim().ToLowerInvariant(),
            AtprotoEnabled = enabled is null ? false : bool.TryParse(enabled, out bool parsed) ? parsed : null,
            BootstrapProvider = (configuration["INSTANCE_BOOTSTRAP_ADMIN_PROVIDER"]
                ?? configuration["Instance:Bootstrap:AdminProvider"])?.Trim(),
            KeycloakClientId = (configuration["Keycloak:ClientId"] ?? configuration["KEYCLOAK_CLIENT_ID"])?.Trim(),
            KeycloakAudience = GetKeycloakAudience(configuration)
        };
    }

    public static string GetKeycloakAudience(IConfiguration configuration) =>
        (configuration["Keycloak:Audience"] ?? configuration["KEYCLOAK__AUDIENCE"] ?? DefaultKeycloakAudience).Trim();

    public static string? GetAtprotoPublicUrl(IConfiguration ordinaryConfiguration) =>
        new[] { "Atproto:PublicUrl", "ATPROTO_PUBLIC_URL", "PUBLIC_BASE_URL", "PublicBaseUrl" }
            .Select(key => ordinaryConfiguration[key])
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
}
