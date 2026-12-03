using System.Net;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Configuration;
using Explore.Application.Contracts.Services;
using Explore.Infrastructure.Services;
using NSubstitute;
using OpenFeature.Constant;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenFeature;
using OpenFeature.Model;

namespace Event.Api.IntegrationTests.Features;

[NotInParallel]
public sealed class FeatureFlagEvaluationTests
{
    [Test]
    [Arguments(ErrorType.TypeMismatch)]
    [Arguments(ErrorType.ProviderNotReady)]
    public async Task ProviderErrorsWithholdEvenAnEnabledValue(ErrorType error)
    {
        const string key = FeatureFlagCatalog.OrganizerOnboarding;
        var client = Substitute.For<IFeatureClient>();
        client.GetBooleanDetailsAsync(key, false, Arg.Any<EvaluationContext>(), null, Arg.Any<CancellationToken>())
            .Returns(new FlagEvaluationDetails<bool>(key, true, error, "ERROR", variant: null, errorMessage: "private provider diagnostic", flagMetadata: null));
        var service = new OpenFeatureFlagService(client, new ConfigurationBuilder().Build());
        await Assert.That(await service.EvaluateAsync(key, Guid.CreateVersion7(), CancellationToken.None))
            .IsEqualTo(new FeatureFlagDecision(false, true));
    }

    [Test]
    public async Task ValidatedFileReplacementAndEnvironmentPrecedenceArePinnedPerReader()
    {
        var scratch = Directory.CreateTempSubdirectory("feature-policy-");
        var path = Path.Combine(scratch.FullName, "policy.json");
        const string off = """{"key":"payments-organizer-connections","revision":"off"}""";
        const string on = """{"key":"payments-organizer-connections","revision":"on","enabled":true,"basisPoints":10000}""";
        const string variable = "FeatureFlags__PilotManifest";
        string? prior = Environment.GetEnvironmentVariable(variable);
        IConfigurationRoot Bind() => new ConfigurationBuilder().SetBasePath(scratch.FullName)
            .AddJsonFile("policy.json").AddEnvironmentVariables().Build();
        void Replace(string policy) => File.WriteAllText(path, JsonSerializer.Serialize(new { FeatureFlags = new { PilotManifest = policy } }));
        var id = Guid.CreateVersion7();
        try
        {
            Environment.SetEnvironmentVariable(variable, null);
            Replace(off);
            var file = Bind();
            using var fileLifetime = (IDisposable)file;
            var snapshot = FeatureFlagPilotManifest.Parse(file[FeatureFlagPilotManifest.ConfigurationKey]);
            Replace(on);
            file.Reload();
            await Assert.That(snapshot.Includes(id)).IsFalse();
            await Assert.That(FeatureFlagPilotManifest.Parse(file[FeatureFlagPilotManifest.ConfigurationKey]).Includes(id)).IsTrue();
            Environment.SetEnvironmentVariable(variable, off);
            var restarted = Bind();
            using var restartedLifetime = (IDisposable)restarted;
            await Assert.That(FeatureFlagPilotManifest.Parse(restarted[FeatureFlagPilotManifest.ConfigurationKey]).Includes(id)).IsFalse();
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, prior);
            scratch.Delete(recursive: true);
        }
    }

    [Test]
    public async Task DiscoveryReadsBoundPolicyWithoutPublishingTargetsAndOldScopeKeepsItsImage()
    {
        await using var factory = new AuthenticatedWebApplicationFactory { SeedActiveDefaultTenant = true };
        using var client = factory.CreateClient();
        using var anonymous = await client.GetAsync("/api/features/my-flags");
        await Assert.That(anonymous.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Add(TestAuthHandler.AuthHeaderName,
            TestAuthHandler.CreateAuthHeaderValue(Guid.CreateVersion7()));
        await CheckPublicFlag(client, false);

        using var oldScope = factory.Services.CreateScope();
        var old = oldScope.ServiceProvider.GetRequiredService<IFeatureFlagService>();
        var config = factory.Services.GetRequiredService<IConfiguration>();
        const string key = FeatureFlagCatalog.OrganizerOnboarding;
        var tenant = Guid.CreateVersion7();
        config[FeatureFlagPilotManifest.ConfigurationKey] =
            """{"key":"payments-organizer-connections","revision":"green","enabled":true,"basisPoints":10000}""";
        using var onScope = factory.Services.CreateScope();
        await Assert.That(FeatureFlagPilotManifest.Parse(onScope.ServiceProvider.GetRequiredService<IConfiguration>()
            [FeatureFlagPilotManifest.ConfigurationKey]).Includes(tenant)).IsTrue();
        var sdkResult = await onScope.ServiceProvider.GetRequiredService<IFeatureClient>()
            .GetBooleanDetailsAsync(key, false, EvaluationContext.Builder().SetTargetingKey(tenant.ToString("D"))
                .Set("included", true).Build());
        await Assert.That($"{sdkResult.Value}:{sdkResult.ErrorType}:{sdkResult.Reason}").StartsWith("True:");
        await Assert.That(await onScope.ServiceProvider.GetRequiredService<IFeatureFlagService>()
            .EvaluateAsync(key, tenant, CancellationToken.None)).IsEqualTo(new FeatureFlagDecision(true, false));
        await CheckPublicFlag(client, true);
        var dark = await old.EvaluateAsync(key, tenant, CancellationToken.None);
        await Assert.That(dark).IsEqualTo(new FeatureFlagDecision(false, false));
        config[FeatureFlagPilotManifest.ConfigurationKey] = "{";
        await CheckPublicFlag(client, false);
        using var invalidScope = factory.Services.CreateScope();
        var invalid = await invalidScope.ServiceProvider.GetRequiredService<IFeatureFlagService>()
            .EvaluateAsync(key, tenant, CancellationToken.None);
        await Assert.That(invalid).IsEqualTo(new FeatureFlagDecision(false, true));
    }

    private static async Task CheckPublicFlag(HttpClient client, bool enabled)
    {
        using var response = await client.GetAsync("/api/features/my-flags");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(response.Headers.CacheControl?.Private).IsTrue();
        await Assert.That(response.Headers.CacheControl?.NoStore).IsTrue();
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var property = body.RootElement.EnumerateObject().Single();
        await Assert.That(property.Name).IsEqualTo(FeatureFlagCatalog.OrganizerOnboarding);
        await Assert.That(property.Value.GetBoolean()).IsEqualTo(enabled);
    }


}
