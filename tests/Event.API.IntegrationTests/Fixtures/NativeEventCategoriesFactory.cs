namespace Event.Api.IntegrationTests.Fixtures;

internal sealed class NativeEventCategoriesFactory : SignedHumanWebApplicationFactory
{
    public NativeEventCategoriesFactory()
    {
        AdditionalConfiguration["Authorization:Provider"] = "local";
        AdditionalConfiguration["Testing:DisableDeploymentModeCache"] = "true";
    }
}
