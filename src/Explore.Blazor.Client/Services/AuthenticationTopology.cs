using Explore.Blazor.Client.Clients;

namespace Explore.Blazor.Client.Services;

internal static class AuthenticationTopology
{
    public const string Local = "local";
    public const string Keycloak = "keycloak";
    public const string None = "none";
    public const string SignInRequired = "Choose Local Identity or Keycloak, or enable AT Protocol sign-in.";

    public static bool AllowsSignIn(AuthProviderConfigurationDto model) => model.CredentialAuthority switch
    {
        Local or Keycloak => true,
        None => model.AtprotoEnabled == true,
        _ => false
    };
}
