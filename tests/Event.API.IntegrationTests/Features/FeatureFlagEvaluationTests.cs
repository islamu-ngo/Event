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
    [Arguments(true)]
    [Arguments(false)]
    public async Task HighestProviderDeclaringManifestWinsAcrossShapes(bool environmentWins)
    {
        const string prefix = "EVENT6898_SHAPE_";
        const string variable = prefix + "FeatureFlags__PilotManifest";
        const string policy = """{"key":"payments-organizer-connections","revision":"env","enabled":true,"basisPoints":10000}""";
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, policy);
            using var json = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""{"FeatureFlags":{"PilotManifest":{"enabled":true}}}"""));
            var builder = new ConfigurationBuilder();
            if (environmentWins) builder.AddJsonStream(json).AddEnvironmentVariables(prefix);
            else builder.AddEnvironmentVariables(prefix).AddJsonStream(json);
            var root = builder.Build();
            using var lifetime = (IDisposable)root;
            if (environmentWins)
                await Assert.That(FeatureFlagPilotManifest.Read(root).Includes(Guid.CreateVersion7())).IsTrue();
            else
                await Assert.That(() => FeatureFlagPilotManifest.Read(root)).Throws<JsonException>();
        }
        finally { Environment.SetEnvironmentVariable(variable, previous); }
    }

    [Test]
    public async Task ProcessStartupReadsDeploymentPolicyFromItsInheritedEnvironment()
    {
        // This isolated policy-host probe also runs in two successive Release test executables.
        // It intentionally does not start the database, full API or a production listener.
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        using var lifetime = (IDisposable)configuration;
        var startup = new OrganizerPilotProviderStartup(configuration);
        await startup.StartAsync(CancellationToken.None);
        try
        {
            var flags = new OpenFeatureFlagService(global::OpenFeature.Api.Instance.GetClient(FeatureFlagCatalog.OrganizerOnboarding), configuration);
            var decision = await flags.EvaluateAsync(FeatureFlagCatalog.OrganizerOnboarding,
                Guid.Parse("11111111-1111-1111-1111-111111111111"), CancellationToken.None);
            var expected = Environment.GetEnvironmentVariable("EVENT6898_EXPECT_OPT_IN") == "1";
            await Assert.That(decision).IsEqualTo(new FeatureFlagDecision(expected, false));
        }
        finally { await startup.StopAsync(CancellationToken.None); }
    }

    [Test]
    public async Task StructuredManifestIsInvalidRatherThanIntentionallyDark()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [FeatureFlagPilotManifest.ConfigurationKey + ":enabled"] = "true"
        }).Build();
        var client = Substitute.For<IFeatureClient>();
        client.GetBooleanDetailsAsync(Arg.Any<string>(), false, Arg.Any<EvaluationContext>(), null, Arg.Any<CancellationToken>())
            .Returns(new FlagEvaluationDetails<bool>(FeatureFlagCatalog.OrganizerOnboarding, false, ErrorType.None, "STATIC", null, null, null));
        var result = await new OpenFeatureFlagService(client, configuration).EvaluateAsync(
            FeatureFlagCatalog.OrganizerOnboarding, Guid.CreateVersion7(), CancellationToken.None);
        await Assert.That(result).IsEqualTo(new FeatureFlagDecision(false, true));
    }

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

    [Test]
    public async Task HostsRejectInvalidColdPolicyReloadFromFileAndHonorEnvironmentAfterRestart()
    {
        var scratch = Directory.CreateTempSubdirectory("event-pilot-host-");
        string path = Path.Combine(scratch.FullName, "pilot.json");
        const string variable = "FeatureFlags__PilotManifest";
        string? original = Environment.GetEnvironmentVariable(variable);
        const string enabled = """{"key":"payments-organizer-connections","revision":"internal","enabled":true,"basisPoints":10000}""";
        const string disabled = """{"key":"payments-organizer-connections","revision":"dark"}""";
        void WritePolicy(object value)
        {
            var next = path + ".next";
            File.WriteAllText(next, JsonSerializer.Serialize(new { FeatureFlags = new { PilotManifest = value } }));
            File.Move(next, path, overwrite: true);
        }
        try
        {
            Environment.SetEnvironmentVariable(variable, null);
            WritePolicy(new { enabled = true });
            await using (var cold = new FileHost(path))
            {
                await Assert.That(() => cold.CreateClient()).Throws<JsonException>();
            }
            WritePolicy(disabled);
            await using (var host = new FileHost(path))
            using (var client = host.CreateClient())
            {
                client.DefaultRequestHeaders.Add(TestAuthHandler.AuthHeaderName, TestAuthHandler.CreateAuthHeaderValue(Guid.CreateVersion7()));
                await CheckPublicFlag(client, false);
                var config = host.Services.GetRequiredService<IConfiguration>();
                async Task ReplaceAndWait(object value, Func<bool> observed)
                {
                    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var change = Microsoft.Extensions.Primitives.ChangeToken.OnChange(config.GetReloadToken, () => { if (observed()) done.TrySetResult(); });
                    WritePolicy(value);
                    await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
                }
                await ReplaceAndWait(enabled, () => config[FeatureFlagPilotManifest.ConfigurationKey] == enabled);
                await CheckPublicFlag(client, true);
                await ReplaceAndWait(new { enabled = true }, () => config.GetSection(FeatureFlagPilotManifest.ConfigurationKey).GetChildren().Any());
                await CheckPublicFlag(client, false);
                using var scope = host.Services.CreateScope();
                await Assert.That(await scope.ServiceProvider.GetRequiredService<IFeatureFlagService>()
                    .EvaluateAsync(FeatureFlagCatalog.OrganizerOnboarding, Guid.CreateVersion7(), CancellationToken.None)).IsEqualTo(new FeatureFlagDecision(false, true));
            }
            WritePolicy(enabled);
            Environment.SetEnvironmentVariable(variable, disabled);
            await using var restarted = new FileHost(path);
            using var afterRestart = restarted.CreateClient();
            afterRestart.DefaultRequestHeaders.Add(TestAuthHandler.AuthHeaderName, TestAuthHandler.CreateAuthHeaderValue(Guid.CreateVersion7()));
            await CheckPublicFlag(afterRestart, false);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
            scratch.Delete(recursive: true);
        }
    }

    private sealed class FileHost(string path) : AuthenticatedWebApplicationFactory
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            SeedActiveDefaultTenant = true;
            base.ConfigureWebHost(builder);
            builder.ConfigureAppConfiguration((_, sources) => sources.AddJsonFile(path, optional: false, reloadOnChange: true).AddEnvironmentVariables());
        }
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
