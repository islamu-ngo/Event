using System.Net;
using System.Reflection;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;
using Explore.API.Hosting;
using Explore.ServiceDefaults.Configuration;
using Explore.ServiceDefaults.HealthChecks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TUnit.Assertions;
using TUnit.Core;

namespace Event.Api.IntegrationTests.Hosting;

public sealed class ApiHostCompositionTests
{
    [Test]
    public async Task HostComposition_DiscoversOnlyApiOwnedControllers()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ApplicationName = typeof(ApiHostCompositionTests).Assembly.GetName().Name
        });
        builder.AddApiHostServices(static () => false);
        await using var services = builder.Services.BuildServiceProvider();
        var parts = services.GetRequiredService<ApplicationPartManager>();
        var apiAssembly = typeof(ApiHostServiceCollectionExtensions).Assembly;

        await Assert.That(parts.ApplicationParts.OfType<AssemblyPart>()
                .Select(part => part.Assembly))
            .IsEquivalentTo(new[] { apiAssembly });
        var controllers = new ControllerFeature();
        parts.PopulateFeature(controllers);
        await Assert.That(controllers.Controllers).IsNotEmpty();
        await Assert.That(controllers.Controllers.All(controller => controller.Assembly == apiAssembly)).IsTrue();
    }

    [Test]
    public async Task ApiHostModules_ExposeReusablePublicCompositionSeams()
    {
        var apiAssembly = typeof(Program).Assembly;
        var serviceModule = apiAssembly.GetType(
            "Explore.API.Hosting.ApiHostServiceCollectionExtensions",
            throwOnError: false);
        var startupModule = apiAssembly.GetType(
            "Explore.API.Hosting.ApiHostStartupExtensions",
            throwOnError: false);
        var applicationModule = apiAssembly.GetType(
            "Explore.API.Hosting.ApiHostApplicationExtensions",
            throwOnError: false);

        await Assert.That(serviceModule).IsNotNull();
        await Assert.That(startupModule).IsNotNull();
        await Assert.That(applicationModule).IsNotNull();
        await Assert.That(serviceModule!.IsPublic).IsTrue();
        await Assert.That(startupModule!.IsPublic).IsTrue();
        await Assert.That(applicationModule!.IsPublic).IsTrue();
        await Assert.That(HasPublicStaticMethod(serviceModule, "AddApiHostServices")).IsTrue();
        await Assert.That(HasPublicStaticMethod(startupModule, "RunApiHostStartupAsync")).IsTrue();
        await Assert.That(HasPublicStaticMethod(applicationModule, "UseApiHostMiddleware")).IsTrue();
        await Assert.That(HasPublicStaticMethod(applicationModule, "MapApiHostEndpoints")).IsTrue();
        await Assert.That(
            startupModule.GetField("GracefulShutdownSeconds", BindingFlags.Public | BindingFlags.Static)?
                .GetRawConstantValue()).IsEqualTo(25);
    }

    [Test]
    public async Task ProgramFactory_MapsBoundedAliveHealthResponse()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/alive");
        var content = await response.Content.ReadAsByteArrayAsync();

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(content).IsEmpty();
    }

    [Test]
    public async Task ProgramFactory_PublishesHealthyDisabledGeocodingReadiness()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var client = Event.Testing.Hosting.OperationalEndpointTestTransport.CreateClient(factory.Server);

        using var response = await client.GetAsync("/health");
        byte[] content = await response.Content.ReadAsByteArrayAsync();
        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement geocoding = document.RootElement
            .GetProperty("checks")
            .EnumerateArray()
            .Single(check =>
                check.GetProperty("name").GetString() == "geocoding");
        JsonElement data = geocoding.GetProperty("data");

        await Assert.That(geocoding.GetProperty("status").GetString())
            .IsEqualTo("Healthy");
        await Assert.That(data.GetProperty("state").GetString())
            .IsEqualTo("disabled");
        await Assert.That(data.TryGetProperty("endpoint", out _)).IsFalse();
        await Assert.That(data.TryGetProperty("query", out _)).IsFalse();
        await Assert.That(data.TryGetProperty("address", out _)).IsFalse();
        await Assert.That(data.TryGetProperty("token", out _)).IsFalse();
    }

    [Test]
    [Arguments("local", HealthStatus.Healthy)]
    [Arguments("keycloak", HealthStatus.Unhealthy)]
    public async Task OidcReadiness_DependsOnTheSelectedAuthenticationProvider(
        string provider, HealthStatus expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AuthenticationDeploymentOptions.CredentialAuthorityKey] = provider,
                ["Keycloak:Authority"] = "http://127.0.0.1:51099"
            })
            .Build();
        using var client = new HttpClient(new UnreachableDiscoveryHandler());
        var check = new OidcDiscoveryHealthCheck(configuration, new FixedClientFactory(client));

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext());

        await Assert.That(result.Status).IsEqualTo(expected);
    }

    private static bool HasPublicStaticMethod(Type type, string methodName) =>
        type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static) is not null;

    private sealed class FixedClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class UnreachableDiscoveryHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("OIDC discovery unavailable"));
    }
}
