using Microsoft.Extensions.Options;

namespace Explore.ServiceDefaults.Configuration;

public sealed class AuthenticationDeploymentOptionsValidator : IValidateOptions<AuthenticationDeploymentOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthenticationDeploymentOptions options)
    {
        List<string> failures = [];
        if (options.CredentialAuthority is not ("local" or "keycloak" or "none"))
            failures.Add("Authentication:CredentialAuthority must be local, keycloak, or none.");
        if (options.AtprotoEnabled is null)
            failures.Add("Authentication:Atproto:Enabled must be true or false.");
        if (options.CredentialAuthority == "none" && options.AtprotoEnabled is false)
            failures.Add("AT Protocol sign-in must be enabled when there is no credential authority.");
        if (options.CredentialAuthority == "keycloak" &&
            string.Equals(options.KeycloakClientId, options.KeycloakAudience, StringComparison.OrdinalIgnoreCase))
            failures.Add("The Keycloak client ID and resource audience must be distinct.");
        if (!string.IsNullOrEmpty(options.BootstrapProvider) && !options.AllowsSignIn(options.BootstrapProvider))
            failures.Add("The configured bootstrap administrator must use an enabled authentication provider.");
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
