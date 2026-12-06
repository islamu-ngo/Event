using System.Diagnostics.Metrics;
using System.Text.Json;
using Explore.Application.Configuration;
using Explore.Application.Contracts.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using OpenFeature;
using OpenFeature.Constant;
using OpenFeature.Model;

namespace Explore.Infrastructure.Services;

/// <summary>Bind the local OpenFeature provider and await its initialization before serving requests.</summary>
public sealed class OrganizerPilotProviderStartup(IConfiguration configuration) : IHostedService
{
    private readonly OpenFeature.Providers.Memory.InMemoryProvider provider = new(
        new Dictionary<string, OpenFeature.Providers.Memory.Flag>
        {
            [FeatureFlagCatalog.OrganizerOnboarding] = new OpenFeature.Providers.Memory.Flag<bool>(
                new() { ["on"] = true, ["off"] = false }, "off",
                context => context.GetValue("included")?.AsBoolean == true ? "on" : "off")
        });

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Validate the completed host configuration, including sources added after service registration.
        _ = FeatureFlagPilotManifest.Read(configuration);
        return Api.Instance.SetProviderAsync(FeatureFlagCatalog.OrganizerOnboarding, provider, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => provider.ShutdownAsync(cancellationToken);
}

public sealed class OpenFeatureFlagService : IFeatureFlagService
{
    private static readonly Meter Meter = new("Explore.FeatureFlags");
    private static readonly Counter<long> Errors = Meter.CreateCounter<long>("feature_flag.evaluation.errors");
    private readonly FeatureFlagPilotManifest? manifest;
    private readonly IFeatureClient client;

    public OpenFeatureFlagService(IFeatureClient client, IConfiguration configuration)
    {
        this.client = client;
        // The service is scoped. A later request reads fresh policy; a running operation cannot switch cohorts.
        try { manifest = FeatureFlagPilotManifest.Read(configuration); }
        catch (JsonException) { manifest = null; }
    }

    public async Task<FeatureFlagDecision> EvaluateAsync(string key, Guid? tenantId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (key != FeatureFlagCatalog.OrganizerOnboarding || manifest is null || tenantId is null || tenantId == Guid.Empty)
            return Failure();
        var context = EvaluationContext.Builder().SetTargetingKey(tenantId.Value.ToString("D"))
            .Set("included", manifest.Includes(tenantId)).Build();
        var result = await client.GetBooleanDetailsAsync(key, false, context, cancellationToken: ct).ConfigureAwait(false);
        return result.ErrorType == ErrorType.None ? new(result.Value, false) : Failure();
    }

    private static FeatureFlagDecision Failure()
    {
        Errors.Add(1);
        return new(false, true);
    }
}
