
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CarpaNet.OAuth;
using CarpaNet.OAuth.Crypto;
using CarpaNet.OAuth.Storage;
using Explore.Infrastructure.Services.Federation;
using Event.Testing.DataProtection;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.API.Authentication;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Secrets;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.Authentication.Local.Models;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.Secrets;
using Explore.Domain.ValueObjects;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Identity;
using Explore.Persistence.Privacy.ErasureAuthority;
using Explore.Persistence.Seed;
using Explore.ServiceDefaults.Configuration;
using Explore.ServiceDefaults.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;

namespace Event.Api.IntegrationTests.Fixtures;

internal sealed class LocalAdmissionWebApplicationFactory : CustomWebApplicationFactory
{
    private const string SigningKeyVariable = "AUTHENTICATION_LOCAL_JWT_KEY";
    private readonly string _localJwtKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
    private readonly AuthenticationProviderKind _primaryProvider;
    private readonly TimeProvider? _timeProvider;
    internal TimeProvider Clock => _timeProvider ?? TimeProvider.System;
    private readonly TestOidcAuthority? _externalAuthority;
    private readonly ECDsa? _atprotoOAuthKey;
    private readonly ECDsa? _atprotoSessionKey;
    private readonly string _atprotoOAuthKeyId = Guid.CreateVersion7().ToString("N");
    private readonly string _atprotoSessionKeyId = Guid.CreateVersion7().ToString("N");
    private readonly string _externalIssuer = $"https://issuer-{Guid.CreateVersion7():N}.example.test/realms/native";
    private string _databasePath = Path.Combine(
        Path.GetTempPath(), $"local-admission-{Guid.CreateVersion7():N}.db");
    private readonly string _identityDatabasePath = Path.Combine(
        Path.GetTempPath(), $"local-admission-identity-{Guid.CreateVersion7():N}.db");
    private readonly string _passwordBlocklistPath = Path.Combine(
        Path.GetTempPath(), $"local-admission-passwords-{Guid.CreateVersion7():N}.json");
    private string? _passwordBlocklistHash;
    private readonly Dictionary<string, string?> _previousEnvironment = [];
    private readonly ExternalDataProtectionTestAuthority _dataProtectionAuthority;
    private IInterceptor? _persistenceInterceptor;
    private bool _poolContexts;
    internal event Action<ExploreDbContext, DbContextId>? ContextReturned;
    private ILoggerProvider? _logCapture;
    private IExceptionHandler? _exceptionObserver;
    private IdentityDatabaseTopology _identityTopology = IdentityDatabaseTopology.Colocated;
    private string? _identityConnectionString;
    private bool _incompleteSetup;
    private bool _enableRateLimiting;
    private DeploymentMode _deploymentMode = DeploymentMode.SingleTenant;
    private string? _postgreSqlConnectionString;
    private PostgreSqlContainerFixture? _postgres;
    private readonly PrimaryDatabaseConnectionOptions? _measurementDatabase;
    private readonly Dictionary<string, string?>? _measurementDatabaseSettings;

    public string SetupSecret { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private LocalAdmissionWebApplicationFactory(AuthenticationProviderKind primaryProvider, bool enableAtproto,
        TimeProvider? timeProvider)
    {
        if (primaryProvider is not (AuthenticationProviderKind.Local or AuthenticationProviderKind.Keycloak
            or AuthenticationProviderKind.Atproto))
        {
            throw new ArgumentOutOfRangeException(nameof(primaryProvider));
        }

        _primaryProvider = primaryProvider;
        if (Environment.GetEnvironmentVariable("ISLAMU_MODERATION_MEASUREMENT_JOURNAL") == "1")
        {
            if (Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") != "Testing"
                || Environment.GetEnvironmentVariable("SECRET_PROVIDER") != "Environment")
                throw new InvalidOperationException("Resource measurement requires the launcher-selected testing authority.");
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            using var configurationOwner = (IDisposable)configuration;
            _measurementDatabase = PrimaryDatabaseConfiguration.BindRuntime(configuration);
            _measurementDatabaseSettings = configuration.GetSection("Database").AsEnumerable()
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            foreach (var key in new[]
                {
                    "Database:Provider", "Database:Host", "Database:Port", "Database:Database",
                    "Database:Runtime:TlsMode", "Database:Runtime:TrustServerCertificate"
                })
                _measurementDatabaseSettings.TryAdd(key, null);
        }
        _timeProvider = timeProvider;
        _dataProtectionAuthority = new("api", timeProvider);
        _externalAuthority = primaryProvider == AuthenticationProviderKind.Keycloak ? new TestOidcAuthority(_externalIssuer) : null;
        if (primaryProvider == AuthenticationProviderKind.Atproto || enableAtproto)
        {
            _atprotoOAuthKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            _atprotoSessionKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        }
        SetEnvironment("SECRET_PROVIDER", "Environment");
        SetEnvironment("SecretProvider__Provider", "Environment");
        SetEnvironment("PrivacyErasure__Authority__Topology", "CoLocated");
        SetEnvironment("Authentication__Local__JwtKey", null);
        SetEnvironment(SigningKeyVariable, _localJwtKey);
        SetEnvironment("PRIVACY_ERASURE_IDENTITY_FENCE_KEY_ID", Guid.CreateVersion7().ToString("N"));
        SetEnvironment("PRIVACY_ERASURE_IDENTITY_FENCE_KEY", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    public static async Task<LocalAdmissionWebApplicationFactory> CreateAsync(
        AuthenticationProviderKind primaryProvider = AuthenticationProviderKind.Local,
        IInterceptor? persistenceInterceptor = null,
        ILoggerProvider? logCapture = null,
        IdentityDatabaseTopology identityTopology = IdentityDatabaseTopology.Colocated,
        bool incompleteSetup = false,
        bool enableRateLimiting = false,
        bool enableAtproto = false,
        string? postgreSqlConnectionString = null,
        TimeProvider? timeProvider = null,
        bool poolContexts = false,
        IExceptionHandler? exceptionObserver = null,
        DeploymentMode deploymentMode = DeploymentMode.SingleTenant,
        PostgreSqlContainerFixture? postgres = null)
    {
        var factory = new LocalAdmissionWebApplicationFactory(primaryProvider, enableAtproto, timeProvider)
        {
            _persistenceInterceptor = persistenceInterceptor,
            _poolContexts = poolContexts,
            _logCapture = logCapture,
            _exceptionObserver = exceptionObserver,
            _identityTopology = identityTopology,
            _incompleteSetup = incompleteSetup,
            _enableRateLimiting = enableRateLimiting,
            _postgreSqlConnectionString = postgreSqlConnectionString,
            _postgres = postgres,
            _deploymentMode = deploymentMode
        };
        try
        {
            if (postgres is not null && (factory._measurementDatabase is not null || postgreSqlConnectionString is not null
                || identityTopology != IdentityDatabaseTopology.Colocated || persistenceInterceptor is not null || poolContexts))
                throw new InvalidOperationException("The migrated PostgreSQL host must retain its production context owners.");
            if (factory._measurementDatabase is not null
                && (postgreSqlConnectionString is not null || identityTopology != IdentityDatabaseTopology.Colocated
                    || incompleteSetup || primaryProvider != AuthenticationProviderKind.Local || enableAtproto))
                throw new InvalidOperationException("Measurement primary composition cannot be replaced by fixture overrides.");
            byte[] passwordPolicy = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 1,
                Revision = Guid.CreateVersion7().ToString("N"),
                Source = "Runtime-generated Local admission fixture authority",
                License = "Project-owned test data",
                Passwords = new[] { Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) }
            });
            await File.WriteAllBytesAsync(factory._passwordBlocklistPath, passwordPolicy);
            if (postgres is not null)
            {
                await postgres.PrepareLocalIdentityWriterAsync();
                var settings = new Dictionary<string, string?>();
                TestDatabaseConfiguration.AddPostgreSql(settings, postgres);
                foreach (var pair in settings)
                    factory.SetEnvironment(pair.Key.Replace(":", "__", StringComparison.Ordinal), pair.Value);
                factory.SetEnvironment("SECRET_PROVIDER", "Environment");
                factory.SetEnvironment("SecretProvider__Provider", "Environment");
            }
            else if (factory._measurementDatabase is null && postgreSqlConnectionString is null)
            {
                await factory.InitializeDatabaseAsync();
                factory._databasePath = factory.Database.DatabasePath;
                factory.SetEnvironment("Database__Provider", "Sqlite");
                factory.SetEnvironment("Database__Database", factory._databasePath);
                factory.SetEnvironment("Database__Runtime__Database", factory._databasePath);
            }
            factory._passwordBlocklistHash = Convert.ToHexString(SHA256.HashData(passwordPolicy));
            factory.SetEnvironment("Authentication__Local__PasswordBlocklistPath", factory._passwordBlocklistPath);
            factory.SetEnvironment("Authentication__Local__PasswordBlocklistSha256", factory._passwordBlocklistHash);
            if (postgreSqlConnectionString is not null)
            {
                var databaseSettings = new Dictionary<string, string?>();
                TestDatabaseConfiguration.AddPostgreSql(databaseSettings, postgreSqlConnectionString);
                foreach (var setting in databaseSettings)
                    factory.SetEnvironment(setting.Key.Replace(":", "__", StringComparison.Ordinal), setting.Value);
            }
            if (incompleteSetup)
                factory.SetEnvironment("SETUP_SECRET", factory.SetupSecret);
            if (postgres is null)
                await factory.SeedDatabaseAsync();
            if (identityTopology == IdentityDatabaseTopology.External)
            {
                await using DbContext identity = factory.CreateIdentityDatabase();
                await identity.Database.EnsureCreatedAsync();
            }
            return factory;
        }
        catch
        {
            await factory.DisposeAsync();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ConfigureHostDefaults(builder);
        if (_logCapture is not null)
            builder.ConfigureLogging(logging => logging.AddProvider(_logCapture));
        string credentialAuthority = _primaryProvider == AuthenticationProviderKind.Atproto
            ? "none" : _primaryProvider.ToString().ToLowerInvariant();
        builder.UseSetting(AuthenticationDeploymentOptions.CredentialAuthorityKey, credentialAuthority);
        builder.UseSetting("Authentication:Local:JwtKey", _localJwtKey);
        builder.UseSetting("SecretProvider:Provider", "Environment");
        builder.UseSetting("IdentityDatabase:Topology", _identityTopology.ToString().ToLowerInvariant());
        builder.UseSetting("IdentityDatabase:Provider", "Sqlite");
        builder.UseSetting("IdentityDatabase:Name", _identityDatabasePath);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                [AuthenticationDeploymentOptions.CredentialAuthorityKey] = credentialAuthority,
                [AuthenticationDeploymentOptions.AtprotoEnabledKey] = (_atprotoOAuthKey is not null).ToString(),
                ["Authentication:Local:JwtKey"] = _localJwtKey,
                ["Authentication:Local:PasswordBlocklistPath"] = _passwordBlocklistPath,
                ["Authentication:Local:PasswordBlocklistSha256"] = _passwordBlocklistHash,
                ["IdentityDatabase:Topology"] = _identityTopology.ToString().ToLowerInvariant(),
                ["IdentityDatabase:Provider"] = "Sqlite",
                ["IdentityDatabase:Name"] = _identityDatabasePath,
                ["SecretProvider:Provider"] = "Environment",
                ["PrivacyErasure:Authority:Topology"] = "CoLocated",
                ["Database:Provider"] = "Sqlite",
                ["Database:Host"] = null,
                ["Database:Port"] = null,
                ["Database:Database"] = _databasePath,
                ["Database:Runtime:Database"] = _databasePath,
                ["SETUP_SECRET_FILE"] = _databasePath + ".setup",
                ["OutboxProcessor:Enabled"] = "false",
                ["EmailDispatchProcessor:Enabled"] = "false",
                ["Testing:SkipJwtAuthorityWarmup"] = "true",
                ["RateLimiting:DisableInTesting"] = _enableRateLimiting ? "false" : "true"
            };
            if (_primaryProvider == AuthenticationProviderKind.Keycloak)
            {
                settings["Keycloak:Authority"] = _externalIssuer;
                settings["Keycloak:MetadataAddress"] = _externalIssuer + "/.well-known/openid-configuration";
                settings["Keycloak:Audience"] = AuthenticationDeploymentOptions.DefaultKeycloakAudience;
                settings["Keycloak:ClientId"] = "native-browser-client";
            }
            else if (_incompleteSetup)
            {
                settings["Keycloak:Authority"] = null;
                settings["Keycloak:MetadataAddress"] = null;
                // Effective-host admission derives the canonical origin from PublicBaseUrl when
                // no explicit override exists. It must match the TestServer base address or the
                // request is rejected with an empty 400 before request logging runs.
                settings["PublicBaseUrl"] = "https://localhost";
            }

            if (_postgres is not null)
                TestDatabaseConfiguration.AddPostgreSql(settings, _postgres);
            else if (_measurementDatabaseSettings is null && _postgreSqlConnectionString is null)
            {
                foreach (var role in Enum.GetValues<PrimaryDatabaseRole>())
                {
                    string prefix = $"Database:{role}:";
                    settings[prefix + "Provider"] = "Sqlite";
                    settings[prefix + "Name"] = _databasePath;
                    settings[prefix + "Database"] = _databasePath;
                    settings[prefix + "Host"] = null;
                    settings[prefix + "Port"] = null;
                    settings[prefix + "TlsMode"] = "Prefer";
                    settings[prefix + "TrustServerCertificate"] = "false";
                    settings[$"DATABASE_{role.ToString().ToUpperInvariant()}_HOST"] = null;
                    settings[$"DATABASE_{role.ToString().ToUpperInvariant()}_PORT"] = null;
                }
                settings["DATABASE_HOST"] = null;
                settings["DATABASE_PORT"] = null;
            }
            if (_measurementDatabaseSettings is not null)
                foreach (var setting in _measurementDatabaseSettings)
                    settings[setting.Key] = setting.Value;
            if (_postgreSqlConnectionString is not null)
                TestDatabaseConfiguration.AddPostgreSql(settings, _postgreSqlConnectionString);
            configuration.AddInMemoryCollection(settings);
        });
        builder.ConfigureTestServices(services =>
        {
            if (_exceptionObserver is not null)
                services.Insert(0, ServiceDescriptor.Singleton(_exceptionObserver));
            if (_timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(_timeProvider);
            }
            services.RemoveAll<IExternalDataProtectionSource>();
            services.AddSingleton<IExternalDataProtectionSource>(_dataProtectionAuthority);
            if (_poolContexts || _persistenceInterceptor is not null
                || _postgreSqlConnectionString is not null || _measurementDatabase is not null)
            {
                services.RemoveExploreDbContextRegistrations();
                if (_poolContexts)
                {
                    services.AddPooledDbContextFactory<ExploreDbContext>(ConfigureDatabase, poolSize: 1);
                    services.AddScoped(_ => new PooledContextReturn(
                        (context, lease) => ContextReturned?.Invoke(context, lease)));
                }
                else
                    services.AddDbContextFactory<ExploreDbContext>(ConfigureDatabase);
                if ((_postgreSqlConnectionString is null && _measurementDatabase is null)
                    || _measurementDatabase?.Provider == PrimaryDatabaseProvider.Sqlite)
                {
                    services.RemoveAll<IDbContextFactory<EmbeddedPrivacyErasureAuthorityDbContext>>();
                    services.AddDbContextFactory<EmbeddedPrivacyErasureAuthorityDbContext>(options =>
                        EmbeddedPrivacyErasureAuthorityDbContextFactory.ConfigureCoLocated(options,
                            _measurementDatabase ?? new PrimaryDatabaseConnectionOptions
                            {
                                Role = PrimaryDatabaseRole.Runtime,
                                Provider = PrimaryDatabaseProvider.Sqlite,
                                Database = _databasePath
                            }));
                }
                else if (_measurementDatabase is not null)
                {
                    services.RemoveAll<IDbContextFactory<CoLocatedPrivacyErasureAuthorityDbContext>>();
                    services.AddDbContextFactory<CoLocatedPrivacyErasureAuthorityDbContext>(options =>
                        PrimaryDatabaseProviderComposition.ConfigureCoLocatedPrivacyErasureAuthority(options, _measurementDatabase));
                }
                services.AddScoped(provider =>
                {
                    var returned = _poolContexts ? provider.GetRequiredService<PooledContextReturn>() : null;
                    if (provider.GetRequiredService<ExploreDbContextExecutionLease>().Context is { } selected)
                    {
                        returned?.Observe(selected);
                        return selected;
                    }
                    var context = provider.GetRequiredService<IDbContextFactory<ExploreDbContext>>()
                        .CreateDbContext();
                    context.TenantContext = provider.GetService<ITenantContext>();
                    context.CurrentUserService = provider.GetService<ICurrentUserService>();
                    context.ClearTenantFilterBypass();
                    context.BindTenantLease();
                    returned?.Observe(context);
                    return context;
                });
            }
            _externalAuthority?.Register(services);
            if (_atprotoOAuthKey is not null)
            {
                ConfigureAtprotoAuthorities(services);
            }
        });
    }

    /// <summary>Resolved before the scoped context so reverse disposal signals its completed pool return.</summary>
    private sealed class PooledContextReturn(Action<ExploreDbContext, DbContextId> returned) : IDisposable
    {
        private ExploreDbContext? _context;
        private DbContextId _lease;

        public void Observe(ExploreDbContext context) => (_context, _lease) = (context, context.ContextId);

        public void Dispose()
        {
            if (_context is not null)
                returned(_context, _lease);
        }
    }

    public string ExternalIssuer => _externalIssuer;
    public string AtprotoOAuthKeyId => _atprotoOAuthKeyId;
    internal Action? SkipSessionPersistence { get; set; }
    internal Func<CancellationToken, Task>? OnAtprotoVerification { get; set; }

    public string CreateAtprotoBootstrapAssertion(AtprotoDid did, AtprotoSubjectClassification classification,
        Guid? tenantId = null, string? issuer = null)
    {
        if (_atprotoOAuthKey is null)
        {
            throw new InvalidOperationException("The ATProto authority was not selected for this host.");
        }

        DateTime now = Clock.GetUtcNow().UtcDateTime;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? AtprotoJwtOptions.BootstrapIssuer,
            Audience = AtprotoJwtOptions.BootstrapAudience,
            Subject = new ClaimsIdentity([
                new Claim(JwtRegisteredClaimNames.Sub, "event-blazor-bff"),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.CreateVersion7().ToString("D")),
                new Claim(AtprotoJwtOptions.TenantClaim, (tenantId ?? PlatformDefaults.DefaultTenantId).ToString("D")),
                new Claim(AtprotoJwtOptions.DidClaim, did.Value),
                new Claim(AtprotoJwtOptions.ClassificationClaim, classification.ToString().ToLowerInvariant()),
                new Claim(AtprotoJwtOptions.MethodClaim, "POST"),
                new Claim(AtprotoJwtOptions.PathClaim, AtprotoJwtOptions.BridgePath)
            ]),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(1),
            SigningCredentials = new SigningCredentials(
                new ECDsaSecurityKey(_atprotoOAuthKey) { KeyId = _atprotoOAuthKeyId },
                SecurityAlgorithms.EcdsaSha256)
        };
        return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
    }

    private void ConfigureAtprotoAuthorities(IServiceCollection services)
    {
        var rings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SecretDefinitionRegistry.Keys.Atproto.OAuthClientPrivateJwks] =
                CreatePrivateKeyRing(_atprotoOAuthKey!, _atprotoOAuthKeyId),
            [SecretDefinitionRegistry.Keys.Atproto.SessionJwtPrivateJwks] =
                CreatePrivateKeyRing(_atprotoSessionKey!, _atprotoSessionKeyId),
            [SecretDefinitionRegistry.Keys.Atproto.SessionEncryptionKeyRing] = JsonSerializer.Serialize(new
            {
                keys = new[] { new { kid = Guid.CreateVersion7().ToString("N"), status = "active",
                    k = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32)) } }
            })
        };
        var secrets = Substitute.For<ISecretResolver>();
        secrets.ResolveAsync(Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Guid?>(1) is null
                && rings.TryGetValue(call.ArgAt<string>(0), out string? value)
                    ? SecretResolutionResult.Resolved(new ResolvedSecret(
                        SettingKey: call.ArgAt<string>(0),
                        Value: value,
                        Source: SecretSourceType.EnvironmentVariable,
                        Scope: SecretScope.Instance,
                        ScopeId: null,
                        ResolvedAt: Clock.GetUtcNow()))
                    : SecretResolutionResult.Unconfigured);
        services.RemoveAll<ISecretResolver>();
        services.AddSingleton(secrets);

        services.RemoveAll<IAtprotoOAuthSecurityGateway>();
        if (_postgres is not null)
        {
            services.AddScoped<AtprotoOAuthSecurityGateway>();
            services.AddScoped<IAtprotoOAuthSecurityGateway>(provider =>
                CreateVerifiedGateway(provider.GetRequiredService<AtprotoOAuthSecurityGateway>()));
            return;
        }

        var gateway = Substitute.For<IAtprotoOAuthSecurityGateway>();
        gateway.VerifyAsync(Arg.Any<AtprotoOAuthVerificationInput>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var input = call.ArgAt<AtprotoOAuthVerificationInput>(0);
                return AtprotoOAuthVerificationResult.Verified(new AtprotoVerifiedOAuthSession(
                    Did: input.ExpectedDid,
                    Handle: "verified.example.test",
                    PdsUri: input.ExpectedPdsUri,
                    OAuthClientKeyId: input.OAuthClientKeyId,
                    OAuthSessionPayload: input.OAuthSessionPayload));
            });
        gateway.PreparePersistenceAsync(Arg.Any<AtprotoVerifiedOAuthSession>(), Arg.Any<Guid>(),
                Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var verified = call.ArgAt<AtprotoVerifiedOAuthSession>(0);
                return new AtprotoPreparedOAuthSession(
                    SessionCiphertext: RandomNumberGenerator.GetBytes(64),
                    EncryptionKeyId: Guid.CreateVersion7().ToString("N"),
                    EnvelopeVersion: 1,
                    TenantId: call.ArgAt<Guid>(1),
                    UserId: call.ArgAt<Guid>(2),
                    SubjectDid: verified.Did,
                    PdsHost: verified.PdsUri.AbsoluteUri,
                    OAuthClientKeyId: verified.OAuthClientKeyId,
                    ExpiresAt: Clock.GetUtcNow().UtcDateTime.AddMinutes(15));
            });
        gateway.PersistPreparedAsync(Arg.Any<AtprotoPreparedOAuthSession>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        services.AddSingleton(gateway);
    }

    private IAtprotoOAuthSecurityGateway CreateVerifiedGateway(AtprotoOAuthSecurityGateway persistence)
    {
        var gateway = Substitute.For<IAtprotoOAuthSecurityGateway>();
        gateway.VerifyAsync(Arg.Any<AtprotoOAuthVerificationInput>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var input = call.ArgAt<AtprotoOAuthVerificationInput>(0);
            if (OnAtprotoVerification is { } observe)
                await observe(call.ArgAt<CancellationToken>(1));
            using var key = DPoPKeyPair.Generate();
            const string scope = "atproto transition:generic";
            var session = new OAuthSessionData
            {
                DPoPKey = key.ExportKeyPair(),
                AuthMethod = "private_key_jwt",
                ClientId = "https://localhost/oauth/client-metadata.json",
                RedirectUri = "https://localhost/signin-atproto",
                Scope = scope,
                TokenSet = new TokenSet
                {
                    Issuer = input.ExpectedPdsUri.AbsoluteUri,
                    Audience = input.ExpectedPdsUri.AbsoluteUri,
                    Sub = input.ExpectedDid.Value,
                    Scope = scope,
                    AccessToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                    RefreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                    ExpiresAt = Clock.GetUtcNow().AddMinutes(15)
                }
            };
            return AtprotoOAuthVerificationResult.Verified(new AtprotoVerifiedOAuthSession(
                input.ExpectedDid, "verified.example.test", input.ExpectedPdsUri, input.OAuthClientKeyId,
                JsonSerializer.SerializeToUtf8Bytes(session)));
        });
        gateway.PreparePersistenceAsync(Arg.Any<AtprotoVerifiedOAuthSession>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
            Arg.Any<CancellationToken>()).Returns(call => persistence.PreparePersistenceAsync(
                call.ArgAt<AtprotoVerifiedOAuthSession>(0), call.ArgAt<Guid>(1), call.ArgAt<Guid>(2),
                call.ArgAt<CancellationToken>(3)));
        gateway.PersistPreparedAsync(Arg.Any<AtprotoPreparedOAuthSession>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (SkipSessionPersistence is not { } skip)
                    return persistence.PersistPreparedAsync(
                        call.ArgAt<AtprotoPreparedOAuthSession>(0), call.ArgAt<CancellationToken>(1));
                skip();
                return Task.CompletedTask;
            });
        return gateway;
    }

    private static string CreatePrivateKeyRing(ECDsa key, string keyId)
    {
        ECParameters parameters = key.ExportParameters(includePrivateParameters: true);
        return JsonSerializer.Serialize(new
        {
            keys = new[]
            {
                new
                {
                    kty = "EC", crv = "P-256", kid = keyId, use = "sig", alg = "ES256", status = "active",
                    x = Base64UrlEncoder.Encode(parameters.Q.X!),
                    y = Base64UrlEncoder.Encode(parameters.Q.Y!),
                    d = Base64UrlEncoder.Encode(parameters.D!)
                }
            }
        });
    }

    public string CreateExternalProviderToken(Guid subject, string email, bool? emailVerified)
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Sub, subject.ToString("D")),
            new("email", email),
            new("given_name", "External"),
            new("family_name", "Member"),
            new("preferred_username", "external-member"),
            new("auth_provider", "keycloak")
        ];
        if (emailVerified.HasValue)
        {
            claims.Add(new Claim("email_verified", emailVerified.Value ? "true" : "false", ClaimValueTypes.Boolean));
        }

        return CreateExternalProviderToken(claims, _externalIssuer);
    }

    public string CreateExternalProviderToken(IEnumerable<Claim> claims, string? issuer) =>
        _externalAuthority?.Issue(Clock, claims, issuer)
        ?? throw new InvalidOperationException("The external OIDC authority was not selected for this host.");

    internal Task<ExploreDbContext> CreateTenantContextAsync(Guid tenantId) =>
        Services.GetRequiredService<ITenantExploreDbContextFactory>()
            .CreateDbContextAsync(tenantId, TestContext.Current!.Execution.CancellationToken);

    internal Task<ExploreDbContext> CreateGlobalContextAsync() =>
        Services.GetRequiredService<IGlobalExploreDbContextFactory>()
            .CreateDbContextAsync(TestContext.Current!.Execution.CancellationToken);

    public ExploreDbContext CreateDatabase()
    {
        if (_postgres is not null)
            throw new InvalidOperationException("Use an explicit owner on the migrated PostgreSQL host.");
        var options = new DbContextOptionsBuilder<ExploreDbContext>();
        ConfigureDatabase(options);
        return new ExploreDbContext(options.Options);
    }

    public DbContext CreateIdentityDatabase()
    {
        if (_identityTopology == IdentityDatabaseTopology.Colocated)
            return CreateDatabase();
        using IServiceScope scope = Services.CreateScope();
        DbContextOptions<ExternalIdentityDbContext> options = scope.ServiceProvider
            .GetRequiredService<DbContextOptions<ExternalIdentityDbContext>>();
        var context = new ExternalIdentityDbContext(options);
        _identityConnectionString = context.Database.GetConnectionString();
        return context;
    }

    public async Task<LocalAuthRequestDto> SeedLocalUserAsync(bool emailConfirmed)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<LocalIdentityUser>>();
        var credentials = scope.ServiceProvider.GetRequiredService<ILocalCredentialAdministration>();
        var database = scope.ServiceProvider.GetRequiredService<ExploreDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        Guid initiatorId = (await database.InstanceBootstrapStates.SingleAsync()).CompletedByUserId!.Value;
        string email = $"local-{Guid.CreateVersion7():N}@example.test";
        string password = $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}";
        LocalCredentialCreateResult created = await credentials.CreatePendingAsync(new LocalCredentialCreateRequest(
            operationId: Guid.CreateVersion7(), initiatingApplicationUserId: initiatorId,
            email: email, firstName: "Local", lastName: "Member"), CancellationToken.None);
        if (created.Outcome != LocalCredentialCreateOutcome.Created)
        {
            throw new InvalidOperationException($"The native Identity fixture could not create its account: {created.Outcome}.");
        }
        LocalCredentialOperationReceipt receipt = created.Receipt!;
        DateTime createdAt = clock.GetUtcNow().UtcDateTime;
        var applicationUser = new User
        {
            Id = receipt.LocalSubjectId,
            Pii = new UserPii { Email = email, FirstName = "Local", LastName = "Member" },
            EmailVerified = true,
            CreatedAt = createdAt
        };
        database.AddRange(applicationUser, new Actor
        {
            Id = receipt.PersonalActorId,
            UserId = applicationUser.Id,
            User = applicationUser,
            ActorTypeId = (int)ActorTypeEnum.User,
            ActorType = null!,
            Pii = new ActorPii { DisplayName = "Local Member" },
            CreatedAt = createdAt
        }, new UserExternalLogin
        {
            Id = receipt.ExternalLoginId,
            UserId = applicationUser.Id,
            User = applicationUser,
            AuthenticationProviderId = (int)AuthenticationProviderKind.Local,
            AuthenticationProvider = null!,
            ProviderKey = applicationUser.Id.ToString("D"),
            CreatedAt = createdAt
        });
        await database.SaveChangesAsync();

        LocalCredentialProvisioningSnapshot pending = (await credentials.ReadProvisioningAsync(
            receipt.OperationId, CancellationToken.None))!;
        LocalCredentialActivationOutcome activated = await credentials.ActivateChangeRequiredAsync(
            new LocalCredentialActivationRequest(operationId: receipt.OperationId,
                expectedOperationConcurrencyStamp: pending.OperationConcurrencyStamp), CancellationToken.None);
        if (activated != LocalCredentialActivationOutcome.Activated)
        {
            throw new InvalidOperationException("The native Identity fixture could not activate its exact account binding.");
        }
        LocalIdentityUser user = (await manager.FindByIdAsync(receipt.LocalSubjectId.ToString("D")))!;
        DateTimeOffset issuedAt = clock.GetUtcNow();
        LocalCredentialReplacementOutcome replaced = await credentials.ReplaceAsync(new LocalCredentialReplacementRequest(
            authority: new LocalCredentialReplacementAuthority(
                subject: new LocalCredentialReplacementSubject(localSubjectId: user.Id,
                    operationId: receipt.OperationId, securityStamp: user.SecurityStamp!),
                issuedAtUtc: issuedAt, expiresAtUtc: issuedAt.AddMinutes(5)),
            newPassword: password), CancellationToken.None);
        if (replaced != LocalCredentialReplacementOutcome.Replaced)
        {
            throw new InvalidOperationException("The native Identity fixture could not establish ready credentials.");
        }
        DbContext identityDatabase = _identityTopology == IdentityDatabaseTopology.External
            ? scope.ServiceProvider.GetRequiredService<ExternalIdentityDbContext>() : database;
        await identityDatabase.Entry(user).ReloadAsync();
        user.EmailConfirmed = emailConfirmed;
        if (!(await manager.UpdateAsync(user)).Succeeded)
        {
            throw new InvalidOperationException("The native Identity fixture could not restore its verification state.");
        }
        applicationUser = await database.Users.SingleAsync(row => row.Id == receipt.LocalSubjectId);
        applicationUser.EmailVerified = emailConfirmed;
        await database.SaveChangesAsync();

        return new LocalAuthRequestDto(Identifier: email, Password: password);
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            _externalAuthority?.Dispose();
            _atprotoOAuthKey?.Dispose();
            _atprotoSessionKey?.Dispose();
            foreach ((string name, string? value) in _previousEnvironment)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            if (_identityConnectionString is not null)
            {
                using var connection = new SqliteConnection(_identityConnectionString);
                SqliteConnection.ClearPool(connection);
            }

            if (_measurementDatabase is null)
            {
                File.Delete(_databasePath + ".setup");
            }
            File.Delete(_passwordBlocklistPath);
            if (_identityTopology == IdentityDatabaseTopology.External)
            {
                File.Delete(_identityDatabasePath);
                File.Delete(_identityDatabasePath + "-wal");
                File.Delete(_identityDatabasePath + "-shm");
            }
        }
    }

    private void ConfigureDatabase(DbContextOptionsBuilder options)
    {
        if (_measurementDatabase is not null)
        {
            PrimaryDatabaseProviderComposition.ConfigureApplication(options, _measurementDatabase);
            if (_persistenceInterceptor is not null)
                options.AddInterceptors(_persistenceInterceptor);
            return;
        }
        if (_postgreSqlConnectionString is not null)
        {
            var configuration = new Dictionary<string, string?>();
            TestDatabaseConfiguration.AddPostgreSql(configuration, _postgreSqlConnectionString);
            PrimaryDatabaseProviderComposition.ConfigureApplication(options,
                PrimaryDatabaseConfiguration.BindRuntime(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build()));
            if (_persistenceInterceptor is not null)
                options.AddInterceptors(_persistenceInterceptor);
            return;
        }
        PrimaryDatabaseProviderComposition.ConfigureApplication(
            optionsBuilder: options,
            options: new PrimaryDatabaseConnectionOptions
            {
                Role = PrimaryDatabaseRole.Runtime,
                Provider = PrimaryDatabaseProvider.Sqlite,
                Database = _databasePath
            });
        options.UseSnakeCaseNamingConvention();
        if (_persistenceInterceptor is not null)
            options.AddInterceptors(_persistenceInterceptor);
    }

    private async Task SeedDatabaseAsync()
    {
        if (_measurementDatabase is null && _postgreSqlConnectionString is null)
        {
            await using var global = await Database.CreateGlobalContextAsync();
            await SeedAdmissionAsync(global);
            return;
        }

        await using ExploreDbContext database = CreateDatabase();
        database.BindTenantLease();
        await database.Database.EnsureCreatedAsync();
        if (_measurementDatabase is not null
            && await database.Tenants.AnyAsync(row => row.Id == PlatformDefaults.DefaultTenantId))
        {
            if (!await database.InstanceBootstrapStates.AnyAsync(row => row.CompletedByUserId != null))
                throw new InvalidOperationException("Measurement fixture cannot borrow an incomplete instance bootstrap.");
            await LookupTableSeeder.SeedAsync(database);
            return;
        }
        if (_measurementDatabase?.Provider == PrimaryDatabaseProvider.Sqlite)
        {
            await SqliteDatabaseInitializer.InitializeAsync(database, CancellationToken.None);
            await using var scope = Services.CreateAsyncScope();
            await using var authority = await scope.ServiceProvider
                .GetRequiredService<IDbContextFactory<EmbeddedPrivacyErasureAuthorityDbContext>>()
                .CreateDbContextAsync();
            await authority.Database.ExecuteSqlRawAsync(authority.Database.GenerateCreateScript());
        }
        else
        {
            await using var scope = Services.CreateAsyncScope();
            var authority = scope.ServiceProvider
                .GetRequiredService<CoLocatedPrivacyErasureAuthorityDbContext>();
            await authority.Database.ExecuteSqlRawAsync(authority.Database.GenerateCreateScript());
        }
        await LookupTableSeeder.SeedAsync(database);
        await SeedAdmissionAsync(database);
    }

    private async Task SeedAdmissionAsync(ExploreDbContext database)
    {
        DateTime now = Clock.GetUtcNow().UtcDateTime;
        var bootstrapUser = new User
        {
            Id = Guid.CreateVersion7(),
            Pii = new UserPii
            {
                Email = $"bootstrap-{Guid.CreateVersion7():N}@example.test",
                FirstName = "Bootstrap",
                LastName = "Operator"
            },
            EmailVerified = true,
            CreatedAt = now
        };
        database.Users.Add(bootstrapUser);
        database.Tenants.Add(new Tenant
        {
            Id = PlatformDefaults.DefaultTenantId,
            FullName = "Local admission instance",
            Slug = "local-admission",
            TenantStatusId = (int)TenantStatusEnum.Active,
            TenantStatus = await database.Set<TenantStatus>().SingleAsync(
                status => status.Id == (int)TenantStatusEnum.Active),
            CreatedAt = now
        });
        var bootstrap = InstanceBootstrapState.CreateInteractivePending(
            id: Guid.CreateVersion7(),
            deploymentMode: _deploymentMode,
            createdAt: now);
        if (!_incompleteSetup)
        {
            bootstrap.CompleteInteractive(completedByUserId: bootstrapUser.Id, completedAt: now);
            database.InstanceBootstrapStates.Add(bootstrap);
        }
        database.SystemSettings.Add(new SystemSetting
        {
            Id = Guid.CreateVersion7(),
            SettingKey = GovernanceSettingKeys.Email.DeliveryEnabled,
            Value = "true",
            ValueType = SettingValueType.Boolean,
            Category = "Email",
            CreatedAt = now
        });
        database.Set<SecretBinding>().Add(SecretBinding.CreateEnvironmentVariable(
            settingKey: SecretDefinitionRegistry.Keys.Authentication.LocalJwtKey,
            scope: SecretScope.Instance,
            scopeId: null,
            variableName: SigningKeyVariable));
        if (_atprotoOAuthKey is not null)
        {
            database.SystemSettings.AddRange(new SystemSetting
            {
                SettingKey = GovernanceSettingKeys.Authentication.AtprotoLoginEnabled,
                Value = "true",
                ValueType = SettingValueType.Boolean,
                Category = "Authentication",
                CreatedAt = now
            }, new SystemSetting
            {
                SettingKey = GovernanceSettingKeys.Authentication.AtprotoPublicUrl,
                Value = JsonSerializer.Serialize("https://localhost"),
                ValueType = SettingValueType.String,
                Category = "Authentication",
                CreatedAt = now
            });
        }
        await database.SaveChangesAsync();
    }

    private void SetEnvironment(string name, string? value)
    {
        _previousEnvironment.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }
}
