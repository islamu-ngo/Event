namespace Event.Api.IntegrationTests.Fixtures;

internal sealed class NativeEventAspectsFactory : SignedHumanWebApplicationFactory
{
    public NativeEventAspectsFactory()
    {
        AdditionalConfiguration["Authorization:Provider"] = "local";
        AdditionalConfiguration["Testing:DisableDeploymentModeCache"] = "true";
    }

    public HttpClient Client(Guid userId)
    {
        var client = CreateClient();
        Authenticate(client, userId);
        return client;
    }
}
