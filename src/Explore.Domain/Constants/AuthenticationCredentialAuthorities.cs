namespace Explore.Domain.Constants;

public static class AuthenticationCredentialAuthorities
{
    public const string Local = "local";
    public const string Keycloak = "keycloak";
    public const string None = "none";

    public static bool IsSupported(string? authority) => authority is Local or Keycloak or None;
}
