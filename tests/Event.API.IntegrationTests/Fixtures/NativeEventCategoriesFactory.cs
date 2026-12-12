namespace Event.Api.IntegrationTests.Fixtures;

public sealed class NativeEventCategoriesFactory : AuthenticatedWebApplicationFactory
{
    protected override bool UsesPostgreSqlContainer => false;

    public NativeEventCategoriesFactory()
    {
        AdditionalConfiguration["Authorization:Provider"] = "local";
        AdditionalConfiguration["Testing:DisableDeploymentModeCache"] = "true";
        AdditionalConfiguration["Keycloak:Authority"] = "";
        AdditionalConfiguration["Keycloak:AuthorizationUrl"] = "";
    }
}
