using System.Text.Json;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Services;
using Explore.Application.Contracts.Secrets;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.DTOs.Instance;
using Explore.Application.Models;
using Explore.Domain.Settings;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Explore.Application.Services;

public class AuthProviderConfigurationService : IAuthProviderConfigurationService
{
    private readonly ISystemSettingRepository _systemSettingRepository;
    private readonly IConfiguration _configuration;
    private readonly IPolicyMutationExecutionScopeFactory _scopeFactory;
    private readonly KeycloakConnectionResolver _keycloakConnectionResolver;

    public AuthProviderConfigurationService(
        ISystemSettingRepository systemSettingRepository,
        IConfiguration configuration,
        IPolicyMutationExecutionScopeFactory scopeFactory,
        KeycloakConnectionResolver keycloakConnectionResolver)
    {
        _systemSettingRepository = systemSettingRepository;
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _keycloakConnectionResolver = keycloakConnectionResolver;
    }

    // This single projection is shared by authoritative reads and detached proposed-state validation.
    public static IReadOnlyList<VisitorAccessProviderState> ProjectVisitorProviders(
        IReadOnlyDictionary<string, SystemSetting> settings, IConfiguration configuration)
    {
        string Stored(string key) => settings.GetValueOrDefault(key)?.Value
            ?? SettingRegistry.Get(key)?.DefaultValue ?? "null";
        string Text(string key) => DeserializeString(Stored(key), string.Empty);
        PublicOnboardingPolicy Onboarding(string key) =>
            Enum.TryParse(Text(key), out PublicOnboardingPolicy policy) && Enum.IsDefined(policy)
                ? policy : PublicOnboardingPolicy.Unknown;

        string authority = ResolveCredentialAuthority(
            settings.GetValueOrDefault(GovernanceSettingKeys.Authentication.PrimaryProviderId), configuration);
        bool atprotoEnabled = ResolveAtprotoEnabled(configuration,
            Stored(GovernanceSettingKeys.Authentication.AtprotoLoginEnabled));
        var keycloak = ProjectKeycloakConfiguration(authority,
            settings.GetValueOrDefault(GovernanceSettingKeys.Authentication.KeycloakAuthority),
            settings.GetValueOrDefault(GovernanceSettingKeys.Authentication.KeycloakClientId), configuration);
        bool atprotoUsable = Uri.TryCreate(ResolveAtprotoPublicUrl(configuration, Text(GovernanceSettingKeys.Authentication.AtprotoPublicUrl)), UriKind.Absolute, out var atprotoUrl)
            && atprotoUrl.Scheme == Uri.UriSchemeHttps;
        return [
            new(AuthenticationProviderKind.Local, authority == AuthenticationCredentialAuthorities.Local, true, PublicOnboardingPolicy.Denied),
            new(AuthenticationProviderKind.Keycloak, authority == AuthenticationCredentialAuthorities.Keycloak, keycloak.Enabled,
                Onboarding(GovernanceSettingKeys.Authentication.KeycloakPublicOnboardingPolicy),
                Text(GovernanceSettingKeys.Authentication.KeycloakPublicSignupUrl)),
            new(AuthenticationProviderKind.Atproto, atprotoEnabled, atprotoUsable, PublicOnboardingPolicy.Allowed)
        ];
    }

    public async Task<AuthProviderConfigurationDto> ReadConfigurationAsync()
    {
        KeycloakConnectionResolution connection =
            await _keycloakConnectionResolver.ResolveRuntimeAsync();
        return await ReadConfigurationCoreAsync(new(connection.Status, connection.Authority, connection.BlazorClientId));
    }

    /// <summary>Projects public JWT authority without acquiring confidential-client material.</summary>
    public static string? ProjectKeycloakJwtAuthority(
        IReadOnlyDictionary<string, SystemSetting> settings, IConfiguration configuration)
    {
        var authority = ResolveCredentialAuthority(
            settings.GetValueOrDefault(GovernanceSettingKeys.Authentication.PrimaryProviderId), configuration);
        var keycloak = ProjectKeycloakConfiguration(authority,
            settings.GetValueOrDefault(GovernanceSettingKeys.Authentication.KeycloakAuthority),
            settings.GetValueOrDefault(GovernanceSettingKeys.Authentication.KeycloakClientId), configuration);
        return keycloak.Enabled ? keycloak.Authority : null;
    }

    private async Task<AuthProviderConfigurationDto> ReadConfigurationCoreAsync(
        ProviderKeycloakMaterial connection, ProviderConfigurationState? original = null,
        IConfiguration? deployment = null,
        ProviderAuthenticationMaterialRequirements? requirements = null)
    {
        Task<SystemSetting?> Read(string key) => original is null
            ? _systemSettingRepository.GetByKey(key) : Task.FromResult(original.System[key]?.ToEntity());
        var configuration = deployment ?? _configuration;
        var authoritySetting = await Read(
            GovernanceSettingKeys.Authentication.PrimaryProviderId);
        string authority = requirements?.OriginalCredentialAuthority
            ?? ResolveCredentialAuthority(authoritySetting, configuration);
        var keycloak = ProjectKeycloakConfiguration(authority,
            await Read(GovernanceSettingKeys.Authentication.KeycloakAuthority),
            await Read(GovernanceSettingKeys.Authentication.KeycloakClientId), configuration);
        if (connection.Status == KeycloakConnectionStatus.Resolved)
        {
            keycloak = (
                authority == AuthenticationCredentialAuthorities.Keycloak,
                connection.Authority!.AbsoluteUri.TrimEnd('/'),
                connection.ClientId!,
                true);
        }
        var atprotoLoginEnabled = await Read(GovernanceSettingKeys.Authentication.AtprotoLoginEnabled);
        var atprotoPublicUrl = await Read(GovernanceSettingKeys.Authentication.AtprotoPublicUrl);
        var googleSsoEnabled = await Read(GovernanceSettingKeys.Authentication.GoogleSsoEnabled);
        return new AuthProviderConfigurationDto
        {
            CredentialAuthority = authority,
            LockCredentialAuthority = IsCredentialAuthorityDeploymentManaged(configuration)
                                      || authoritySetting?.IsLocked == true,
            KeycloakAuthority = keycloak.Authority,
            KeycloakClientId = keycloak.ClientId,
            KeycloakDetectedFromEnvironment = keycloak.DetectedFromEnvironment,
            KeycloakClientSecretOwnership = CreateOwnershipMetadata(
                deploymentManaged: true,
                configured: connection.Status == KeycloakConnectionStatus.Resolved,
                bootstrapAvailable: false,
                applicationManagedDescription: "Keycloak runtime credentials must be bound through the selected deployment secret authority.",
                deploymentManagedDescription: "Keycloak client credentials are deployment-owned. Event never stores or rotates an existing client secret.")
                with
            { ResolutionStatus = connection.Status.ToString() },
            AtprotoEnabled = ResolveAtprotoEnabled(configuration, atprotoLoginEnabled?.Value),
            AtprotoPublicUrl = ResolveAtprotoPublicUrl(configuration, DeserializeString(atprotoPublicUrl?.Value, string.Empty)),
            UnsupportedProviderMessage = DeserializeBoolean(googleSsoEnabled?.Value, false)
                ? "Direct Google authentication is unsupported. Configure Google through Keycloak. Existing Google bindings are retained and are not linked by email."
                : null,
            LockAtprotoEnabled = IsAtprotoEnabledDeploymentManaged(configuration)
                                 || atprotoLoginEnabled?.IsLocked == true,
            KeycloakPublicOnboardingPolicy = ReadOnboardingPolicy((await Read(GovernanceSettingKeys.Authentication.KeycloakPublicOnboardingPolicy))?.Value),
            KeycloakPublicSignupUrl = DeserializeString((await Read(GovernanceSettingKeys.Authentication.KeycloakPublicSignupUrl))?.Value, string.Empty),
        };
    }

    public async Task ApplyConfigurationAsync(UpdateAuthProviderConfigurationCommand command,
        CancellationToken cancellationToken = default)
    {
        await using var observation = await ObserveConfigurationAsync(command, cancellationToken);
        await ApplyConfigurationAsync(observation, cancellationToken);
    }

    public async Task ApplySetupConfigurationAsync(UpdateAuthProviderConfigurationDuringSetupCommand command,
        CancellationToken cancellationToken = default)
    {
        await using var observation = await ObserveConfigurationAsync(command, cancellationToken);
        await ApplyConfigurationAsync(observation, cancellationToken);
    }

    public Task<ProviderConfigurationMutation> ObserveConfigurationAsync(UpdateAuthProviderConfigurationCommand command, CancellationToken token) =>
        ObserveConfigurationCoreAsync(command, token);

    public Task<ProviderConfigurationMutation> ObserveConfigurationAsync(UpdateAuthProviderConfigurationDuringSetupCommand command, CancellationToken token) =>
        ObserveConfigurationCoreAsync(command, token);

    public Task ApplyConfigurationAsync(ProviderConfigurationMutation observation, CancellationToken token) =>
        observation.ExecuteAsync(this, token);

    private async Task<ProviderConfigurationMutation> ObserveConfigurationCoreAsync(object command, CancellationToken token)
    {
        var observation = await ProviderConfigurationMutation.ObserveAsync(command, this, _scopeFactory, token);
        try
        {
            var core = observation.Services.GetRequiredService<AuthProviderConfigurationService>();
            var materials = await observation.Source.ObserveMaterialsAsync(observation.Before, token);
            var original = await core.ReadConfigurationCoreAsync(materials.Keycloak, observation.Before,
                observation.Source.Deployment, materials.Authentication);
            var rows = await core.CompileConfigurationAsync(observation.AuthenticationPatch,
                observation.Source.Deployment, observation.OccurredAt, token);
            observation.CompileAuthentication(original, rows);
            await observation.Services.GetRequiredService<IProviderConfigurationSettingsWriter>()
                .RequireUnchangedAsync(observation.Before, token);
            return observation;
        }
        catch { await observation.DisposeAsync(); throw; }
    }

    /// <summary>Uses the original complete state and requested group once to select credential relevance.</summary>
    public ProviderAuthenticationMaterialRequirements DescribeMaterialRequirements(ProviderConfigurationState original,
        AuthProviderConfigurationWriteDto requested, IConfiguration deployment)
    {
        var authority = ResolveCredentialAuthority(original.System[GovernanceSettingKeys.Authentication.PrimaryProviderId]?.ToEntity(), deployment);
        return new(authority, authority == AuthenticationCredentialAuthorities.Keycloak
                              || requested.CredentialAuthority == AuthenticationCredentialAuthorities.Keycloak);
    }

    private async Task<IReadOnlyList<SystemSetting>> CompileConfigurationAsync(
        AuthProviderConfigurationWriteDto configuration, IConfiguration deployment, DateTime occurred,
        CancellationToken cancellationToken)
    {
        var writes = new List<SystemSetting>();
        Task UpsertSettingAsync(string key, string value, SettingValueType valueType, bool isLocked,
            string category, int displayOrder, string description, CancellationToken token)
        {
            writes.Add(new SystemSetting
            {
                SettingKey = key,
                Value = value,
                ValueType = valueType,
                IsLocked = isLocked,
                Category = category,
                DisplayOrder = displayOrder,
                Description = description,
                CreatedAt = occurred,
                UpdatedAt = occurred
            });
            return Task.CompletedTask;
        }
        await UpsertSettingAsync(
            GovernanceSettingKeys.Authentication.PrimaryProviderId,
            JsonSerializer.Serialize(configuration.CredentialAuthority),
            SettingValueType.String,
            configuration.LockCredentialAuthority,
            "Authentication",
            1,
            "Credential authority for Local or Keycloak sign-in",
            cancellationToken);

        if (!IsKeycloakAuthorityDeploymentManaged(deployment))
        {
            await UpsertSettingAsync(
                GovernanceSettingKeys.Authentication.KeycloakAuthority,
                JsonSerializer.Serialize(configuration.KeycloakAuthority),
                SettingValueType.String,
                true,
                "Authentication",
                2,
                "Keycloak realm authority URL",
                cancellationToken);
        }

        if (!IsKeycloakClientIdDeploymentManaged(deployment))
        {
            await UpsertSettingAsync(
                GovernanceSettingKeys.Authentication.KeycloakClientId,
                JsonSerializer.Serialize(configuration.KeycloakClientId),
                SettingValueType.String,
                true,
                "Authentication",
                3,
                "Keycloak OIDC client ID",
                cancellationToken);
        }

        await UpsertSettingAsync(
            GovernanceSettingKeys.Authentication.AtprotoLoginEnabled,
            JsonSerializer.Serialize(configuration.AtprotoEnabled),
            SettingValueType.Boolean,
            configuration.LockAtprotoEnabled,
            "Authentication",
            5,
            "Whether ATProto DID-based authentication is enabled",
            cancellationToken);

        await UpsertSettingAsync(
            GovernanceSettingKeys.Authentication.AtprotoPublicUrl,
            JsonSerializer.Serialize(configuration.AtprotoPublicUrl),
            SettingValueType.String,
            true,
            "Authentication",
            6,
            "Publicly accessible URL for ATProto OAuth client metadata",
            cancellationToken);

        foreach (var (key, value) in new[] {
            (GovernanceSettingKeys.Authentication.KeycloakPublicOnboardingPolicy, configuration.KeycloakPublicOnboardingPolicy.ToString()),
            (GovernanceSettingKeys.Authentication.KeycloakPublicSignupUrl, configuration.KeycloakPublicSignupUrl) })
            await UpsertSettingAsync(key, JsonSerializer.Serialize(value), SettingValueType.String, true,
                "Authentication", 0, "Public provider onboarding policy", cancellationToken);

        return writes;
    }

    public async Task<bool> IsConfiguredAsync()
    {
        var authoritySetting = await _systemSettingRepository.GetByKey(
            GovernanceSettingKeys.Authentication.PrimaryProviderId);
        string authority = ResolveCredentialAuthority(authoritySetting, _configuration);
        var keycloak = await ResolveKeycloakConfigurationAsync(authority);
        var atprotoEnabled = await _systemSettingRepository.GetByKey(GovernanceSettingKeys.Authentication.AtprotoLoginEnabled);

        return authority == AuthenticationCredentialAuthorities.Local || keycloak.Enabled
               || ResolveAtprotoEnabled(_configuration, atprotoEnabled?.Value);
    }

    private async Task<(bool Enabled, string Authority, string ClientId, bool DetectedFromEnvironment)>
        ResolveKeycloakConfigurationAsync(string authority)
    {
        var authoritySetting = await _systemSettingRepository.GetByKey(GovernanceSettingKeys.Authentication.KeycloakAuthority);
        var clientIdSetting = await _systemSettingRepository.GetByKey(GovernanceSettingKeys.Authentication.KeycloakClientId);
        return ProjectKeycloakConfiguration(authority, authoritySetting, clientIdSetting, _configuration);
    }

    private static (bool Enabled, string Authority, string ClientId, bool DetectedFromEnvironment)
        ProjectKeycloakConfiguration(string authority, SystemSetting? authoritySetting,
            SystemSetting? clientIdSetting, IConfiguration configuration)
    {
        var storedAuthority = DeserializeString(authoritySetting?.Value, string.Empty);
        var storedClientId = DeserializeString(clientIdSetting?.Value, string.Empty);
        var storedUsable = !string.IsNullOrWhiteSpace(storedAuthority)
                           && !string.IsNullOrWhiteSpace(storedClientId);
        var deploymentAuthority = configuration["Keycloak:Authority"]?.Trim() ?? string.Empty;
        var deploymentClientId = configuration["Keycloak:ClientId"]?.Trim() ?? string.Empty;
        var deploymentUsable = !string.IsNullOrWhiteSpace(deploymentAuthority)
                               && !string.IsNullOrWhiteSpace(deploymentClientId);
        var authorityDeploymentManaged = IsDeploymentManaged(configuration, GovernanceSettingKeys.Authentication.KeycloakAuthority)
            || IsDeploymentManaged(configuration, SecretDefinitionRegistry.Keys.Keycloak.Endpoint)
            || IsDeploymentManaged(configuration, "Keycloak:Authority");
        var clientIdDeploymentManaged = IsDeploymentManaged(configuration, GovernanceSettingKeys.Authentication.KeycloakClientId)
            || IsDeploymentManaged(configuration, SecretDefinitionRegistry.Keys.Keycloak.ClientId)
            || IsDeploymentManaged(configuration, "Keycloak:ClientId");

        if (authorityDeploymentManaged || clientIdDeploymentManaged)
        {
            var effectiveAuthority = authorityDeploymentManaged
                ? deploymentAuthority
                : string.IsNullOrWhiteSpace(storedAuthority)
                    ? deploymentAuthority
                    : storedAuthority;
            var effectiveClientId = clientIdDeploymentManaged
                ? deploymentClientId
                : string.IsNullOrWhiteSpace(storedClientId)
                    ? deploymentClientId
                    : storedClientId;
            var effectiveUsable = !string.IsNullOrWhiteSpace(effectiveAuthority)
                                  && !string.IsNullOrWhiteSpace(effectiveClientId);
            var enabled = authority == AuthenticationCredentialAuthorities.Keycloak
                          && effectiveUsable;
            var usesDeploymentMetadata = authorityDeploymentManaged
                                         || clientIdDeploymentManaged
                                         || string.IsNullOrWhiteSpace(storedAuthority)
                                         || string.IsNullOrWhiteSpace(storedClientId);

            return (enabled, effectiveAuthority, effectiveClientId, enabled && usesDeploymentMetadata);
        }

        if (storedUsable)
        {
            return (
                authority == AuthenticationCredentialAuthorities.Keycloak,
                storedAuthority,
                storedClientId,
                false);
        }

        return deploymentUsable
            ? (
                authority == AuthenticationCredentialAuthorities.Keycloak,
                deploymentAuthority,
                deploymentClientId,
                true)
            : (false, storedAuthority, storedClientId, false);
    }

    private static string ResolveCredentialAuthority(SystemSetting? storedSetting, IConfiguration configuration)
    {
        if (ReadDeploymentAuthority(configuration) is { } authority)
        {
            return AuthenticationCredentialAuthorities.IsSupported(authority)
                ? authority : throw new InvalidOperationException("The deployment credential authority is invalid.");
        }

        if (storedSetting is null)
        {
            return AuthenticationCredentialAuthorities.Local;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<string>(storedSetting.Value);
            return AuthenticationCredentialAuthorities.IsSupported(stored)
                ? stored! : throw new InvalidOperationException("The stored credential authority is invalid.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                "The stored credential authority is invalid.",
                exception);
        }
    }

    internal static bool IsCredentialAuthorityDeploymentManaged(IConfiguration configuration) =>
        ReadDeploymentAuthority(configuration) is not null
        || IsDeploymentManaged(configuration, GovernanceSettingKeys.Authentication.PrimaryProviderId)
        || IsDeploymentManaged(configuration, "Authentication:CredentialAuthority");

    internal static bool IsAtprotoEnabledDeploymentManaged(IConfiguration configuration) =>
        ReadDeploymentAtprotoEnabled(configuration) is not null
        || IsDeploymentManaged(configuration, GovernanceSettingKeys.Authentication.AtprotoLoginEnabled)
        || IsDeploymentManaged(configuration, "Authentication:Atproto:Enabled");

    private static string? ReadDeploymentAuthority(IConfiguration configuration) =>
        (configuration["Authentication:CredentialAuthority"] ?? configuration["AUTHENTICATION_CREDENTIAL_AUTHORITY"])
        ?.Trim().ToLowerInvariant();

    private static string? ReadDeploymentAtprotoEnabled(IConfiguration configuration) =>
        configuration["Authentication:Atproto:Enabled"] ?? configuration["AUTHENTICATION_ATPROTO_ENABLED"];

    private static string ResolveAtprotoPublicUrl(IConfiguration configuration, string storedUrl)
    {
        var hostUrl = new[] { "Atproto:PublicUrl", "ATPROTO_PUBLIC_URL", "PUBLIC_BASE_URL", "PublicBaseUrl" }
            .Select(key => configuration[key])
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
        return !string.IsNullOrWhiteSpace(storedUrl) && ReadDeploymentAtprotoEnabled(configuration) is null
            ? storedUrl
            : hostUrl ?? storedUrl;
    }

    internal static bool ResolveAtprotoEnabled(IConfiguration configuration, string? storedEnabled)
    {
        string? declared = ReadDeploymentAtprotoEnabled(configuration);
        if (declared is not null)
            return bool.TryParse(declared, out bool enabled)
                ? enabled : throw new InvalidOperationException("The deployment AT Protocol setting is invalid.");

        return DeserializeBoolean(storedEnabled, false);
    }

    private bool IsKeycloakAuthorityDeploymentManaged(IConfiguration? deployment = null)
    {
        var configuration = deployment ?? _configuration;
        return IsDeploymentManaged(configuration, GovernanceSettingKeys.Authentication.KeycloakAuthority)
               || IsDeploymentManaged(configuration, SecretDefinitionRegistry.Keys.Keycloak.Endpoint)
               || IsDeploymentManaged(configuration, "Keycloak:Authority");
    }

    private bool IsKeycloakClientIdDeploymentManaged(IConfiguration? deployment = null)
    {
        var configuration = deployment ?? _configuration;
        return IsDeploymentManaged(configuration, GovernanceSettingKeys.Authentication.KeycloakClientId)
               || IsDeploymentManaged(configuration, SecretDefinitionRegistry.Keys.Keycloak.ClientId)
               || IsDeploymentManaged(configuration, "Keycloak:ClientId");
    }

    private bool IsKeycloakClientSecretDeploymentManaged()
    {
        return IsDeploymentManaged(InfrastructureSecretSettingKeys.Authentication.KeycloakClientSecret)
               || IsDeploymentManaged(SecretDefinitionRegistry.Keys.Keycloak.BlazorClientSecret)
               || IsDeploymentManaged("Keycloak:ClientSecret")
               || IsDeploymentManaged("Keycloak:BlazorClientSecret")
               || IsDeploymentManaged("Authentication:Keycloak:ClientSecret");
    }

    private string ReadConfiguredKeycloakClientSecret()
    {
        return ReadFirstConfigured(
            "Keycloak:ClientSecret",
            "Keycloak:BlazorClientSecret",
            "Authentication:Keycloak:ClientSecret",
            "KEYCLOAK_BLAZOR_CLIENT_SECRET");
    }

    private string ReadFirstConfigured(params string[] keys)
    {
        return keys
            .Select(key => _configuration[key])
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
            ?.Trim() ?? string.Empty;
    }

    private bool IsDeploymentManaged(string key) => IsDeploymentManaged(_configuration, key);

    private static bool IsDeploymentManaged(IConfiguration configuration, string key)
    {
        var configuredKeys = configuration.GetSection("Secrets:Ownership:DeploymentManagedKeys")
            .GetChildren()
            .Select(section => section.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();

        return configuredKeys.Any(candidate =>
            candidate.Equals("*", StringComparison.OrdinalIgnoreCase)
            || candidate.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    private static DTOs.Secrets.SecretOwnershipDto CreateOwnershipMetadata(
        bool deploymentManaged,
        bool configured,
        bool bootstrapAvailable,
        string applicationManagedDescription,
        string deploymentManagedDescription)
    {
        if (deploymentManaged)
        {
            return new DTOs.Secrets.SecretOwnershipDto
            {
                Mode = "deployment-managed",
                Source = "deployment",
                Badge = "Managed by Deployment",
                Description = deploymentManagedDescription,
                Editable = false,
                Configured = configured,
                BootstrapAvailable = false
            };
        }

        return new DTOs.Secrets.SecretOwnershipDto
        {
            Mode = "application-managed",
            Source = bootstrapAvailable ? "deployment-bootstrap" : "application",
            Badge = bootstrapAvailable ? "Bootstrap from Deployment" : "Managed by Application",
            Description = bootstrapAvailable
                ? "This secret was detected from deployment configuration. If you rotate it from the Admin UI, saved application settings will be used from then on."
                : applicationManagedDescription,
            Editable = true,
            Configured = configured,
            BootstrapAvailable = bootstrapAvailable
        };
    }

    private static PublicOnboardingPolicy ReadOnboardingPolicy(string? rawValue) =>
        Enum.TryParse(DeserializeString(rawValue, string.Empty), out PublicOnboardingPolicy policy) && Enum.IsDefined(policy)
            ? policy : PublicOnboardingPolicy.Unknown;

    private static bool DeserializeBoolean(string? rawValue, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return defaultValue;

        try
        {
            return JsonSerializer.Deserialize<bool>(rawValue);
        }
        catch
        {
            return bool.TryParse(rawValue, out var parsed) ? parsed : defaultValue;
        }
    }

    private static string DeserializeString(string? rawValue, string defaultValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return defaultValue;

        try
        {
            var deserialized = JsonSerializer.Deserialize<string>(rawValue);
            return string.IsNullOrWhiteSpace(deserialized) ? defaultValue : deserialized;
        }
        catch
        {
            return rawValue.Trim('"');
        }
    }
}
