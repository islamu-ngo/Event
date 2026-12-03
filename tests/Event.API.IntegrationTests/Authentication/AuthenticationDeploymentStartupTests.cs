extern alias bff;

using Explore.API.Extensions;
using Explore.Domain.Enums;
using Explore.Infrastructure.Authentication;
using Explore.ServiceDefaults.Configuration;
using Explore.ServiceDefaults.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using NSubstitute;
using BffAuthentication = bff::Explore.Blazor.Extensions.AuthenticationExtensions;

namespace Event.API.IntegrationTests.Authentication;

public sealed class AuthenticationDeploymentStartupTests
{
    [Test]
    [Arguments(false, "none", "false", null, false)]
    [Arguments(true, "none", "false", null, false)]
    [Arguments(false, "keycloak", "false", null, true)]
    [Arguments(true, "keycloak", "false", null, true)]
    [Arguments(false, "local", "false", "atproto", false)]
    [Arguments(true, "local", "false", "atproto", false)]
    public async Task StartupRefusesIncoherentDeploymentWithoutEchoingValues(
        bool blazor, string authority, string atproto, string? bootstrapProvider, bool sameAudience)
    {
        var (services, identifier) = CreateServices(blazor, authority, atproto, bootstrapProvider, sameAudience);
        await using var provider = services.BuildServiceProvider();
        var validator = provider.GetRequiredService<IStartupValidator>();
        OptionsValidationException? refusal = null;
        try
        {
            validator.Validate();
        }
        catch (OptionsValidationException exception)
        {
            refusal = exception;
        }

        await Assert.That(refusal is not null).IsTrue();
        await Assert.That(refusal?.ToString().Contains(identifier, StringComparison.Ordinal) == true).IsFalse();
    }

    [Test]
    [Arguments("local", "false", AuthenticationProviderKind.Local)]
    [Arguments("local", "true", AuthenticationProviderKind.Local)]
    [Arguments("keycloak", "false", AuthenticationProviderKind.Keycloak)]
    [Arguments("keycloak", "true", AuthenticationProviderKind.Keycloak)]
    [Arguments("none", "true", AuthenticationProviderKind.Atproto)]
    public async Task BothStartupOwnersAdmitValidDeploymentAxes(
        string authority, string atproto, AuthenticationProviderKind expected)
    {
        foreach (bool blazor in new[] { false, true })
        {
            var (services, _) = CreateServices(blazor, authority, atproto);
            await using var provider = services.BuildServiceProvider();
            provider.GetRequiredService<IStartupValidator>().Validate();
            var deployed = provider.GetRequiredService<IOptions<AuthenticationDeploymentOptions>>();
            await Assert.That(deployed.Value.AllowsSignIn("atproto")).IsEqualTo(atproto == "true");
            if (!blazor)
            {
                var dispatcher = new RuntimeAuthenticationProviderDispatcher(deployed);
                await Assert.That(await dispatcher.GetActivePrimaryProviderAsync(CancellationToken.None)).IsEqualTo(expected);
            }
        }
    }

    [Test]
    [Arguments("local")]
    [Arguments("none")]
    public async Task OidcHealthDoesNotUseStagedMetadataWithoutKeycloakAuthority(string authority)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AUTHENTICATION_CREDENTIAL_AUTHORITY"] = authority,
            ["AUTHENTICATION_ATPROTO_ENABLED"] = "true",
            ["Keycloak:MetadataAddress"] = "https://identity.example.test/discovery"
        }).Build();
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => throw new InvalidOperationException("OIDC must not be used."));

        var result = await new OidcDiscoveryHealthCheck(config, factory).CheckHealthAsync(new HealthCheckContext());

        await Assert.That(result.Status).IsEqualTo(HealthStatus.Healthy);
    }

    private static (IServiceCollection Services, string Identifier) CreateServices(
        bool blazor, string authority, string atproto, string? bootstrap = null, bool sameAudience = false)
    {
        var identifier = Guid.NewGuid().ToString("N");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AUTHENTICATION_CREDENTIAL_AUTHORITY"] = authority,
            ["AUTHENTICATION_ATPROTO_ENABLED"] = atproto,
            ["INSTANCE_BOOTSTRAP_ADMIN_PROVIDER"] = bootstrap,
            ["KEYCLOAK_CLIENT_ID"] = identifier,
            ["Keycloak:Audience"] = sameAudience ? identifier : "synthetic-api-audience"
        }).Build();
        var environment = Substitute.For<IWebHostEnvironment>();
        IServiceCollection services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        if (blazor)
            BffAuthentication.AddBffAuthentication(services, configuration, environment);
        else
            services.AddApiAuthentication(configuration, environment, skipAuthorityWarmup: true);
        // API already registers unrelated startup validators; baseline BFF has none.
        // Running through the host's startup validator is required on both surfaces.
        return (services, identifier);
    }
}
