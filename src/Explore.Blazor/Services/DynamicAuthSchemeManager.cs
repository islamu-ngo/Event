using Event.Web.BffHosting.Authentication;
using Explore.Blazor.Client.Clients;
using Explore.Blazor.Client.Helpers;
using Explore.Blazor.Constants;
using Explore.Blazor.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Explore.Blazor.Services;

public class DynamicAuthSchemeManager : IDynamicAuthSchemeManager, IDisposable
{
    private readonly IAuthenticationSchemeProvider _schemeProvider;
    private readonly IOptionsMonitorCache<OpenIdConnectOptions> _oidcOptionsCache;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly IDataProtectionProvider _dataProtection;
    private readonly IEventBffOidcOptionsFactory _oidcOptionsFactory;
    private readonly ILogger<DynamicAuthSchemeManager> _logger;
    private readonly AuthenticationCredentialAcquisitionReceipts? _acquisitionReceipts;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly object _registeredSchemesSync = new();

    /// <summary>
    /// Tracks which dynamic provider schemes are currently registered.
    /// </summary>
    private readonly HashSet<string> _registeredSchemes = [];

    private readonly Explore.ServiceDefaults.Configuration.AuthenticationDeploymentOptions _deployment;

    public DynamicAuthSchemeManager(
        IAuthenticationSchemeProvider schemeProvider,
        IOptionsMonitorCache<OpenIdConnectOptions> oidcOptionsCache,
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        IDataProtectionProvider dataProtection,
        IEventBffOidcOptionsFactory oidcOptionsFactory,
        ILogger<DynamicAuthSchemeManager> logger,
        AuthenticationCredentialAcquisitionReceipts? acquisitionReceipts = null)
    {
        _schemeProvider = schemeProvider;
        _oidcOptionsCache = oidcOptionsCache;
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _dataProtection = dataProtection;
        _oidcOptionsFactory = oidcOptionsFactory;
        _logger = logger;
        _acquisitionReceipts = acquisitionReceipts;
        _deployment = Explore.ServiceDefaults.Configuration.AuthenticationDeploymentOptions.BindFrom(configuration);
    }

    public async Task InitializeAsync()
    {
        await _lock.WaitAsync();
        try
        {
            _logger.LogInformation("Initializing dynamic auth schemes...");

            // Confidential schemes require credentials acquired by this process.
            var envAuthority = _configuration["Keycloak:Authority"];
            var envClientId = _configuration["Keycloak:ClientId"];
            var envClientSecret = _configuration["Keycloak:ClientSecret"];
            var envMetadataAddress = _configuration["Keycloak:MetadataAddress"];

            if (!string.IsNullOrEmpty(envAuthority)
                && !string.IsNullOrEmpty(envClientId))
            {
                if (!string.IsNullOrWhiteSpace(envClientSecret))
                {
                    _logger.LogInformation(
                        "Keycloak config detected in environment variables — registering Keycloak scheme from env " +
                        "(hasSecret={HasSecret})",
                        true);

                    RegisterKeycloakScheme(envAuthority, envClientId, envClientSecret, envMetadataAddress);
                }
            }

            if (_deployment.AllowsSignIn("atproto"))
            {
                RegisterAtprotoScheme();
            }

            // API configuration carries provider metadata only. Credentials belong to this
            // process's selected deployment authority at cold start and refresh.
            AuthProviderConfigurationDto? dbConfig = null;
            try
            {
                dbConfig = await FetchConfigFromApiAsync();
            }
            catch (Exception)
            {
                _logger.LogWarning(
                    "Could not read auth provider configuration from API at startup — " +
                    "this is expected on first run before setup is completed. FailureCategory={FailureCategory}",
                    "auth_configuration_unavailable");
            }

            if (dbConfig is not null)
            {
                ApplyConfiguration(dbConfig);
            }

            _logger.LogInformation(
                "Dynamic auth scheme initialization complete. Registered providers: [{Providers}]",
                string.Join(", ", SnapshotRegisteredSchemes()));
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RefreshSchemesAsync()
    {
        await _lock.WaitAsync();
        try
        {
            _logger.LogInformation("Refreshing dynamic auth schemes from API...");

            var config = await FetchConfigFromApiAsync();

            if (config is not null)
            {
                ApplyConfiguration(config);
            }

            _logger.LogInformation(
                "Dynamic auth scheme refresh complete. Registered providers: [{Providers}]",
                string.Join(", ", SnapshotRegisteredSchemes()));
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task<IReadOnlyList<string>> GetRegisteredProviderSchemesAsync()
    {
        return Task.FromResult<IReadOnlyList<string>>(SnapshotRegisteredSchemes().AsReadOnly());
    }

    public string GetActivePrimaryProvider() =>
        _deployment.CredentialAuthority == "none" ? "atproto" : _deployment.CredentialAuthority;

    private List<string> SnapshotRegisteredSchemes()
    {
        lock (_registeredSchemesSync)
        {
            return [.. _registeredSchemes];
        }
    }

    private async Task<AuthProviderConfigurationDto?> FetchConfigFromApiAsync()
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var apiClient = scope.ServiceProvider.GetRequiredService<IInstanceOnboardingClient>();
        try
        {
            return (await apiClient.GetInstanceOnboardingAuthProviderConfigurationAsync()).ToDto();
        }
        catch (ApiException ex)
        {
            _logger.LogDebug(
                "Auth config API returned {StatusCode}; keeping the current provider configuration.",
                ex.StatusCode);
            return null;
        }
    }

    private void ApplyConfiguration(AuthProviderConfigurationDto config)
    {
        // Keep configured Keycloak validation/refresh metadata registered even when Local
        // becomes the primary provider. Provider discovery gates new login challenges.
        if (!string.IsNullOrEmpty(config.KeycloakAuthority)
            && !string.IsNullOrEmpty(config.KeycloakClientId)
            && !string.IsNullOrWhiteSpace(_configuration["Keycloak:ClientSecret"]))
        {
            if (!_registeredSchemes.Contains(AuthSchemeNames.Keycloak))
            {
                RegisterKeycloakScheme(
                    config.KeycloakAuthority,
                    config.KeycloakClientId,
                    _configuration["Keycloak:ClientSecret"],
                    metadataAddress: null);
            }
            else
            {
                UpdateKeycloakSchemeOptions(
                    config.KeycloakAuthority,
                    config.KeycloakClientId,
                    _configuration["Keycloak:ClientSecret"]);
            }
        }
        else if (_registeredSchemes.Contains(AuthSchemeNames.Keycloak))
        {
            RemoveScheme(AuthSchemeNames.Keycloak);
        }
    }

    private void RegisterKeycloakScheme(
        string authority,
        string clientId,
        string? clientSecret,
        string? metadataAddress)
    {
        var options = CreateKeycloakOptions(authority, clientId, clientSecret, metadataAddress);
        new OpenIdConnectPostConfigureOptions(_dataProtection)
            .PostConfigure(AuthSchemeNames.Keycloak, options);
        bool optionsAdded = _oidcOptionsCache.TryAdd(AuthSchemeNames.Keycloak, options);

        var scheme = new AuthenticationScheme(
            AuthSchemeNames.Keycloak,
            displayName: "Keycloak",
            typeof(OpenIdConnectHandler));

        bool schemeAdded = _schemeProvider.TryAddScheme(scheme);
        _acquisitionReceipts?.SetInstalled(AuthenticationCredentialAcquisitionReceipts.Consumer.KeycloakOidc,
            optionsAdded && schemeAdded);
        lock (_registeredSchemesSync)
        {
            _registeredSchemes.Add(AuthSchemeNames.Keycloak);
        }

        _logger.LogInformation(
            "[OIDC-DIAG] Registered Keycloak OIDC scheme (" +
            "hasClientSecret={HasClientSecret})",
            !string.IsNullOrWhiteSpace(clientSecret));
    }

    private void UpdateKeycloakSchemeOptions(string authority, string clientId, string? clientSecret)
    {
        _oidcOptionsCache.TryRemove(AuthSchemeNames.Keycloak);
        var options = CreateKeycloakOptions(authority, clientId, clientSecret, metadataAddress: null);
        new OpenIdConnectPostConfigureOptions(_dataProtection)
            .PostConfigure(AuthSchemeNames.Keycloak, options);
        bool optionsAdded = _oidcOptionsCache.TryAdd(AuthSchemeNames.Keycloak, options);
        _acquisitionReceipts?.SetInstalled(AuthenticationCredentialAcquisitionReceipts.Consumer.KeycloakOidc,
            optionsAdded);

        _logger.LogInformation(
            "Updated Keycloak OIDC scheme options (hasClientSecret: {HasClientSecret})",
            !string.IsNullOrWhiteSpace(clientSecret));
    }

    private OpenIdConnectOptions CreateKeycloakOptions(
        string authority,
        string clientId,
        string? clientSecret,
        string? metadataAddress)
    {
        return _oidcOptionsFactory.CreateKeycloakOptions(new EventBffOidcProviderOptions(
            authority,
            clientId,
            clientSecret,
            metadataAddress,
            _configuration.GetValue<bool?>("Keycloak:RequireHttpsMetadata")));
    }

    private void RegisterAtprotoScheme()
    {
        var scheme = new AuthenticationScheme(
            AuthSchemeNames.Atproto,
            displayName: "AT Protocol",
            typeof(Authentication.AtprotoAuthenticationHandler));

        _schemeProvider.TryAddScheme(scheme);
        lock (_registeredSchemesSync)
        {
            _registeredSchemes.Add(AuthSchemeNames.Atproto);
        }

        _logger.LogInformation("Registered ATProto authentication scheme");
    }

    private void RemoveScheme(string schemeName)
    {
        if (schemeName == AuthSchemeNames.Keycloak)
            _acquisitionReceipts?.SetInstalled(AuthenticationCredentialAcquisitionReceipts.Consumer.KeycloakOidc, false);
        _schemeProvider.RemoveScheme(schemeName);

        // Clean up cached options for OIDC-based schemes
        if (schemeName == AuthSchemeNames.Keycloak)
        {
            _oidcOptionsCache.TryRemove(schemeName);
        }

        lock (_registeredSchemesSync)
        {
            _registeredSchemes.Remove(schemeName);
        }
        _logger.LogInformation("Removed auth scheme: {SchemeName}", schemeName);
    }

    public void Dispose()
    {
        _lock.Dispose();
    }
}
