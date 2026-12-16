using Event.Persistence.IntegrationTests.Fixtures;

namespace Event.Api.IntegrationTests.Fixtures;

public sealed class NativeEventTagsFactory : AuthenticatedWebApplicationFactory
{
    protected override bool UsesPostgreSqlContainer { get; }

    public NativeEventTagsFactory(PostgreSqlContainerFixture? postgres = null) : base(postgres)
    {
        UsesPostgreSqlContainer = postgres is not null;
        AdditionalConfiguration["Authorization:Provider"] = "local";
        AdditionalConfiguration["Testing:DisableDeploymentModeCache"] = "true";
        AdditionalConfiguration["Keycloak:Authority"] = "";
        AdditionalConfiguration["Keycloak:AuthorizationUrl"] = "";
    }
}
