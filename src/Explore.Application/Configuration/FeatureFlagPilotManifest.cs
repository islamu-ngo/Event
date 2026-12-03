using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;

namespace Explore.Application.Configuration;

/// <summary>One immutable deployment decision. Revision identifies the image, never the cohort.</summary>
public sealed class FeatureFlagPilotManifest
{
    public const string ConfigurationKey = "FeatureFlags:PilotManifest";
    public static FeatureFlagPilotManifest Dark { get; } = new("dark", false, 0, [], []);
    private readonly FrozenSet<Guid> allow;
    private readonly FrozenSet<Guid> deny;
    private readonly bool enabled;
    private readonly int basisPoints;
    public string Revision { get; }

    private FeatureFlagPilotManifest(string revision, bool enabled, int basisPoints,
        Guid[] allow, Guid[] deny)
    {
        Revision = revision;
        this.enabled = enabled;
        this.basisPoints = basisPoints;
        this.allow = allow.ToFrozenSet();
        this.deny = deny.ToFrozenSet();
    }

    private sealed record Policy(string Key, string Revision, bool Enabled = false,
        int BasisPoints = 0, Guid[]? Allow = null, Guid[]? Deny = null);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict
    };

    public static FeatureFlagPilotManifest Read(IConfiguration configuration)
    {
        if (configuration is not IConfigurationRoot root)
            throw new JsonException("PilotManifest requires the configuration provider root.");

        // A manifest is a complete image, not a section to merge across providers.
        foreach (var provider in root.Providers.Reverse())
        {
            if (provider.GetChildKeys([], ConfigurationKey).Any())
                throw new JsonException("PilotManifest must be a scalar JSON string, not a configuration subtree.");
            if (provider.TryGet(ConfigurationKey, out var value)) return Parse(value);
        }
        return Dark;
    }

    public static FeatureFlagPilotManifest Parse(string? json)
    {
        if (json is null) return Dark;
        var policy = JsonSerializer.Deserialize<Policy>(json, Options);
        if (policy is null || policy.Key != FeatureFlagCatalog.OrganizerOnboarding
            || string.IsNullOrWhiteSpace(policy.Revision) || policy.Revision.Length > 64
            || policy.BasisPoints is < 0 or > 10000
            || policy.Allow?.Contains(Guid.Empty) == true || policy.Deny?.Contains(Guid.Empty) == true)
            throw new JsonException("Invalid organizer onboarding pilot manifest.");
        return new(policy.Revision, policy.Enabled, policy.BasisPoints, policy.Allow ?? [], policy.Deny ?? []);
    }

    public bool Includes(Guid? tenantId) =>
        enabled && tenantId is Guid id && id != Guid.Empty && !deny.Contains(id)
        && (allow.Contains(id) || Bucket(id) < basisPoints);

    public static int Bucket(Guid tenantId)
    {
        var input = Encoding.UTF8.GetBytes($"v1:{FeatureFlagCatalog.OrganizerOnboarding}:{tenantId:D}");
        return (int)(BinaryPrimitives.ReadUInt32BigEndian(SHA256.HashData(input)) % 10000);
    }
}
