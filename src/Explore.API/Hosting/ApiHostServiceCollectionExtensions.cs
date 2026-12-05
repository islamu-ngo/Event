using System.IO.Compression;
using Explore.API.BackgroundServices;
using Explore.API.Authorization;
using Explore.API.Configuration;
using Explore.API.Extensions;
using Explore.API.HealthChecks;
using Explore.API.Mcp;
using Explore.API.OpenApi;
using Explore.API.Services;
using Explore.API.Services.Calendar;
using Explore.API.Services.OpenGraph;
using Explore.Application;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Scheduling;
using Explore.Application.Contracts.Services;
using Explore.Application.Contracts.Services.Registration;
using Explore.Application.Contracts.Webhooks;
using Explore.Application.Features.Events.OpenGraph;
using Explore.Application.Features.OrganizerPaymentConnections;
using Explore.Application.Services.Webhooks;
using Explore.Application.Telemetry;
using Explore.Application.Operations;
using Explore.Infrastructure;
using Explore.Infrastructure.Configuration;
using Explore.Infrastructure.Geocoding;
using Explore.Infrastructure.HealthChecks;
using Explore.Infrastructure.Messaging;
using Explore.Infrastructure.NotificationFanout;
using Explore.Infrastructure.Webhooks;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Schema;
using Explore.Persistence.Services;
using Microsoft.AspNetCore.OutputCaching;
using Explore.Persistence.Database;
using Explore.Infrastructure.Secrets;
using Explore.ServiceDefaults.Secrets;
using Explore.ServiceDefaults.Configuration;
using Explore.ServiceDefaults.DataProtection;
using Explore.ServiceDefaults.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IO;
using ModelContextProtocol.Server;
using OpenFeature;
using OpenFeature.Hosting.Providers.Memory;
using Serilog;
using Explore.API.Telemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Instrumentation.Http;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Explore.API.Hosting;

public sealed record ApiHostCompositionState(
    bool IsOpenApiGeneration,
    bool UseQuartzScheduler,
    bool HttpsRedirectionEnabled,
    bool OwnsDevelopmentMigrations = true,
    bool OwnsConfigurationManifestStartup = true);

public static class ApiHostServiceCollectionExtensions
{
    private sealed record ApiSecretPreparation(SecretAuthorityAcquisition Owner);

    public static bool IsBuildTimeOpenApiGeneration => OpenApiGenerationMode.IsBuildTimeGeneration;

    /// <summary>Stages selected API groups and the serving key partition before dependent construction.</summary>
    public static async ValueTask PrepareApiHostSecretsAsync(
        this WebApplicationBuilder builder,
        SecretAuthorityAcquisition? owner,
        SecretConsumerRole consumer,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (owner is null)
        {
            if (IsBuildTimeOpenApiGeneration || builder.Environment.IsEnvironment("Testing"))
                return;
            throw new InvalidOperationException("api_secret_preparation_required");
        }
        if (consumer is not (SecretConsumerRole.Api or SecretConsumerRole.Combined)
            || owner.Selection.Consumer != consumer
            || !string.Equals(owner.Selection.EnvironmentName, builder.Environment.EnvironmentName,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("secret_consumer_scope_invalid");
        await builder.Configuration.AddPreparedApiConfigurationAsync(owner, cancellationToken);
        await builder.Services.PrepareExternalDataProtectionAsync(owner,
            consumer == SecretConsumerRole.Combined ? "combined" : "api", cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        builder.Services.AddSingleton(owner);
        builder.Services.AddSingleton(new ApiSecretPreparation(owner));
    }

    /// <summary>Validates the final service collection, including later standalone and test modules.</summary>
    public static void ConfigureNativeOperationValidation(this WebApplicationBuilder builder, bool isOpenApiGeneration)
    {
        builder.Host.UseServiceProviderFactory(new NativeOperationServiceProviderFactory(isOpenApiGeneration));
    }

    private sealed class NativeOperationServiceProviderFactory(bool isOpenApiGeneration) : IServiceProviderFactory<IServiceCollection>
    {
        private readonly DefaultServiceProviderFactory _factory = new(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = !isOpenApiGeneration
        });

        public IServiceCollection CreateBuilder(IServiceCollection services) => _factory.CreateBuilder(services);

        public IServiceProvider CreateServiceProvider(IServiceCollection containerBuilder)
        {
            containerBuilder.ValidateNativeOperationRegistrations();
            return _factory.CreateServiceProvider(containerBuilder);
        }
    }

    /// <summary>
    /// Composes shared API hosting, native operation validation and OpenAPI transformers for runtime and build-time generation.
    /// </summary>
    public static ApiHostCompositionState AddApiHostServices(
        this WebApplicationBuilder builder,
        Func<bool> isShuttingDown,
        bool ownsDevelopmentMigrations = true,
        SecretConsumerRole secretConsumer = SecretConsumerRole.Api,
        bool ownsConfigurationManifestStartup = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(isShuttingDown);

        var isOpenApiGeneration = OpenApiGenerationMode.IsBuildTimeGeneration;
        builder.ConfigureNativeOperationValidation(isOpenApiGeneration);

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.KeepAliveTimeout =
                TimeSpan.FromSeconds(ApiHostStartupExtensions.GracefulShutdownSeconds + 5);
        });
        builder.Host.ConfigureHostOptions(options =>
        {
            options.ShutdownTimeout =
                TimeSpan.FromSeconds(ApiHostStartupExtensions.GracefulShutdownSeconds + 5);
        });

        // Register before ServiceDefaults' exporters: OnEnd processors execute
        // in registration order, including synchronous test/export sinks.
        builder.Services.AddOpenTelemetry().WithTracing(tracing =>
            tracing.AddProcessor(new ApiDiagnosticTraceProcessor()));
        builder.AddServiceDefaults();
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.RecordException = false);
        builder.Services.Configure<HttpClientTraceInstrumentationOptions>(options =>
            options.RecordException = false);
        builder.Logging.AddOpenTelemetry(options => options.IncludeScopes = false);
        builder.Logging.AddFilter((category, _) => !ApiDiagnosticLogEnricher.IsFrameworkCategory(category));
        if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("cache")))
        {
            builder.AddRedisDistributedCache(connectionName: "cache");
        }
        else
        {
            builder.Services.AddDistributedMemoryCache();
        }

        builder.AddDistributedCacheReadinessCheck();
        builder.AddOidcDiscoveryReadinessCheck();
        if ((isOpenApiGeneration || builder.Environment.IsEnvironment("Testing"))
            && builder.Configuration["SecretProvider:Provider"] is null
            && builder.Configuration["SECRET_PROVIDER"] is null)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SecretProvider:Provider"] = nameof(SecretAuthorityKind.Environment)
            });
        }
        if (!isOpenApiGeneration && !builder.Environment.IsEnvironment("Testing"))
        {
            var preparation = builder.Services.Select(descriptor => descriptor.ImplementationInstance)
                .OfType<ApiSecretPreparation>().SingleOrDefault();
            if (preparation is null || preparation.Owner.Selection.Consumer != secretConsumer
                || !string.Equals(preparation.Owner.Selection.EnvironmentName,
                    builder.Environment.EnvironmentName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("api_secret_preparation_required");
        }
        // Testing obtains its explicitly injected final configuration only after
        // WebApplicationFactory callbacks. No vault login or User Secrets file is opened.
        builder.Services.TryAddSingleton(provider =>
        {
            IConfiguration configuration = provider.GetRequiredService<IConfiguration>();
            if (isOpenApiGeneration)
                return SecretAuthorityAcquisition.OpenLocal(
                    new(SecretAuthorityKind.Environment, "Testing", secretConsumer), configuration);
            if (!builder.Environment.IsEnvironment("Testing"))
                throw new InvalidOperationException("api_secret_preparation_required");
            var selection = SecretAuthoritySelection.Select(configuration, "Testing", secretConsumer);
            return SecretAuthorityAcquisition.OpenLocal(selection, configuration);
        });
        builder.Services.AddNativeSecretResolution();
        builder.Services.AddHealthChecks()
            .AddCheck<Explore.Persistence.HealthChecks.SecretResolverHealthCheck>(
                "secret-resolver",
                failureStatus: HealthStatus.Degraded,
                tags: ["ready", "secrets", "infrastructure"]);
        if (!isOpenApiGeneration && ExploreDatabaseMigrator.EnsureAgentBrowserAdmission(builder.Configuration, builder.Environment))
        {
            if (builder.Configuration.GetValue<bool>("EmailDispatchRabbitMq:Enabled"))
                throw new InvalidOperationException("agent_browser_reset_external_consumer");
            builder.Services.AddSingleton<AgentBrowserResetCoordinator>();
            builder.Services.AddSingleton<IAgentBrowserWorkAdmission>(provider => provider.GetRequiredService<AgentBrowserResetCoordinator>());
            builder.Services.AddHostedService(provider => provider.GetRequiredService<AgentBrowserResetCoordinator>());
            builder.Services.AddHealthChecks().AddCheck<AgentBrowserResetCoordinator>("agent-database", tags: ["ready"]);
            builder.Services.Configure<OutputCacheOptions>(options => options.AddBasePolicy(policy => policy.Tag("agent-database")));
        }
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddFooterSetupReads();
        builder.Services.AddScoped<IRegistrationCreationPrincipal, Explore.API.Authentication.HttpRegistrationCreationPrincipal>();
        builder.Services.AddScoped<
            IKeycloakOperatorAuthority,
            HttpKeycloakOperatorAuthority>();

        if ((builder.Environment.IsEnvironment("Testing") || builder.Environment.IsDevelopment()) &&
            string.IsNullOrWhiteSpace(builder.Configuration[$"{EmbeddedPrivacyErasureAuthorityOptions.SectionName}:Path"]))
        {
            var defaultEmbeddedPath = Path.GetFullPath(
                Path.Combine(builder.Environment.ContentRootPath, "..", "..", "privacy-erasure-authority-data", "aspire-local", "privacy_erasure_authority.db"));
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{EmbeddedPrivacyErasureAuthorityOptions.SectionName}:Path"] = defaultEmbeddedPath
            });
        }

        var forwardedHeadersTrust = builder.Configuration
            .GetSection(ForwardedHeadersTrustOptions.SectionName)
            .Get<ForwardedHeadersTrustOptions>() ?? new ForwardedHeadersTrustOptions();

        // Optional Compose slots carry no trust when omitted or explicitly empty.
        forwardedHeadersTrust.KnownProxies.RemoveAll(string.IsNullOrWhiteSpace);
        forwardedHeadersTrust.KnownNetworks.RemoveAll(string.IsNullOrWhiteSpace);
        if ((builder.Environment.IsEnvironment("Testing") || builder.Environment.IsDevelopment()) &&
            builder.Configuration[$"{ForwardedHeadersTrustOptions.SectionName}:TrustLoopbackProxy"] is null &&
            !forwardedHeadersTrust.TrustLoopbackProxy &&
            forwardedHeadersTrust.KnownProxies.Count == 0 &&
            forwardedHeadersTrust.KnownNetworks.Count == 0)
        {
            forwardedHeadersTrust.TrustLoopbackProxy = true;
        }

        forwardedHeadersTrust.Validate();
        builder.Services.AddOptions<EffectiveHostAuthorityOptions>()
            .Bind(builder.Configuration.GetSection(EffectiveHostAuthorityOptions.SectionName))
            .PostConfigure(options =>
            {
                options.InstanceHosts = options.InstanceHosts.Where(host => !string.IsNullOrWhiteSpace(host)).ToArray();
                options.SubdomainBaseDomains = options.SubdomainBaseDomains.Where(host => !string.IsNullOrWhiteSpace(host)).ToArray();
                var publicOrigin = builder.Configuration["PublicBaseUrl"] ?? builder.Configuration["PUBLIC_BASE_URL"];
                if (builder.Configuration[$"{EffectiveHostAuthorityOptions.SectionName}:CanonicalOrigin"] is null
                    && !string.IsNullOrWhiteSpace(publicOrigin)) options.CanonicalOrigin = publicOrigin;
            })
            .Validate(options => { options.Validate(); return true; })
            .ValidateOnStart();
        builder.Services.Configure<ForwardedHeadersOptions>(options => forwardedHeadersTrust.ApplyTo(
            options,
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost));
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
                ["application/json", "application/hal+json"]);
        });
        builder.Services.Configure<BrotliCompressionProviderOptions>(
            options => options.Level = CompressionLevel.Fastest);
        builder.Services.Configure<GzipCompressionProviderOptions>(
            options => options.Level = CompressionLevel.Fastest);

        builder.Services.AddApiCaching();
        builder.Services.AddScoped<IAtprotoDiscoveryCacheInvalidator, AtprotoDiscoveryCacheInvalidator>();
        builder.Services.AddScoped<IEventReportingOutputCacheInvalidator, EventReportingOutputCacheInvalidator>();
        builder.Services.AddSingleton<IEventCalendarFileBuilder, IcalNetEventCalendarFileBuilder>();
        builder.Services.AddSingleton<IEventOpenGraphImageRenderer, SkiaEventOpenGraphImageRenderer>();
        builder.Services.AddScoped<ICoopWebhookSignatureValidator, CoopWebhookSignatureValidator>();
        builder.Services.AddScoped<IIncomingWebhookVerifier, CoopIncomingWebhookVerifier>();
        builder.Services.AddScoped<IIncomingWebhookVerifier, SvixIncomingWebhookVerifier>();
        builder.Services.AddScoped<IIncomingWebhookVerifier, RegistrationProviderIncomingWebhookVerifier>();
        builder.Services.AddScoped<IRegistrationProviderCallbackBindingResolver, RegistrationProviderCallbackBindingResolver>();
        builder.Services.AddScoped<IRegistrationProviderCallbackReceiptProtector, RegistrationProviderCallbackReceiptProtector>();
        builder.Services.AddScoped<Explore.Application.Features.Events.Discovery.IEventDiscoveryCursorProtector,
            EventDiscoveryCursorProtector>();
        builder.Services.AddScoped<IRegistrationProviderCallbackUriBuilder, RegistrationProviderCallbackUriBuilder>();
        builder.Services.AddScoped<IIncomingWebhookVerifierRegistry, IncomingWebhookVerifierRegistry>();
        builder.Services.AddScoped<IIncomingWebhookIntakeService, IncomingWebhookIntakeService>();
        builder.Services.AddScoped<IManagedEventHealthProbe, ManagedEventHealthProbe>();
        builder.Services.AddRouting(options => options.LowercaseUrls = true);

        builder.Services.ConfigureApplicationServices(builder.Configuration);
        builder.Services.ConfigureInfrastructureServices(
            builder.Configuration, builder.Environment, registerBackgroundWorkers: !isOpenApiGeneration);
        builder.Services.Configure<CerbosPolicyBootSyncOptions>(
            builder.Configuration.GetSection(CerbosPolicyBootSyncOptions.SectionName));
        builder.Services.PostConfigure<McpAdapterSettings>(settings =>
        {
            if (string.IsNullOrWhiteSpace(settings.EndpointPath))
            {
                return;
            }

            var endpointPath = settings.EndpointPath.Trim();
            settings.EndpointPath = endpointPath.StartsWith('/') ? endpointPath : $"/{endpointPath}";
        });
        builder.Services.AddOptions<McpAdapterSettings>()
            .Bind(builder.Configuration.GetSection(McpAdapterSettings.SectionName))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<McpAdapterSettings>, McpAdapterSettingsValidator>();
        builder.Services.AddScoped<IMcpRuntimeStateService, McpRuntimeStateService>();

        var mcpAdapterSettings = builder.Configuration
            .GetSection(McpAdapterSettings.SectionName)
            .Get<McpAdapterSettings>() ?? new McpAdapterSettings();
        var emailDispatchProcessorSettings = builder.Configuration
            .GetSection(EmailDispatchProcessorSettings.SectionName)
            .Get<EmailDispatchProcessorSettings>() ?? new EmailDispatchProcessorSettings();
        var emailDispatchRabbitMqSettings = builder.Configuration
            .GetSection(EmailDispatchRabbitMqSettings.SectionName)
            .Get<EmailDispatchRabbitMqSettings>() ?? new EmailDispatchRabbitMqSettings();
        var useQuartzEmailDispatch = emailDispatchProcessorSettings.Enabled &&
            emailDispatchProcessorSettings.Mode == EmailDispatchProcessorMode.Quartz;
        var useQuartzScheduler = !isOpenApiGeneration && !builder.Environment.IsEnvironment("Testing");

        builder.Services.AddSingleton<EmailDispatchHostedDrainRunner>();
        builder.Services.AddApiQuartzScheduler(
            builder.Configuration,
            builder.Environment,
            enabled: useQuartzScheduler,
            useQuartzEmailDispatch);

        var skipDbContext = builder.Environment.IsEnvironment("Testing") || isOpenApiGeneration;
        builder.Services.ConfigurePersistenceServices(
            builder.Configuration,
            skipDbContextRegistration: skipDbContext,
            skipLookupCacheInitializer: isOpenApiGeneration,
            environmentName: builder.Environment.EnvironmentName);
        builder.Services.AddSelectedWebhookManualRetryScheduling(provider =>
        {
            var options = provider.GetRequiredService<IOptionsMonitor<WebhookOptions>>().CurrentValue;
            return !options.IsDisabled &&
                (options.IsProvider(WebhookOptions.ProviderLocal) ||
                 options.IsProvider(WebhookOptions.ProviderComposite));
        });
        if (isOpenApiGeneration)
            builder.Services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider,
                OpenApiGenerationDataProtectionProvider>();
        else
            builder.Services.AddExternalDataProtection(
                secretConsumer == SecretConsumerRole.Combined ? "combined" : "api");

        builder.Services.AddScoped<ITenantResolverService, Explore.Infrastructure.Services.TenantResolverService>();
        builder.Services.AddScoped<ITenantContext, Explore.Infrastructure.Services.TenantContext>();
        builder.Services.AddHateoas();
        builder.Services.AddHateoasAssemblers();
        builder.Services.AddScoped<Explore.API.Hateoas.Assemblers.EventDiscoveryTraversalResourceAssembler>();
        builder.Services.AddApiMediaTypeVersioning();
        builder.Services.AddSingleton<BusinessMetrics>();

        // The scheduler's telemetry listener depends on the narrow recording port, not on the whole metrics
        // surface; the same singleton instance backs both so job metrics land on the platform meter.
        builder.Services.AddSingleton<ISchedulerJobTelemetry>(
            provider => provider.GetRequiredService<BusinessMetrics>());
        builder.Services.AddSingleton<TranslationMetrics>();
        builder.Services.AddSingleton<ProjectionMetrics>();
        builder.Services.AddSingleton<RecyclableMemoryStreamManager>();

        builder.Services.AddControllers()
            // Controllers belong to the API, not runtime dependencies that may contain design-time types.
            .ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
            .AddApplicationPart(typeof(ApiHostServiceCollectionExtensions).Assembly)
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.TypeInfoResolverChain.Add(
                    Explore.Application.Serialization.ExploreJsonContext.Default);
                options.JsonSerializerOptions.PropertyNamingPolicy =
                    System.Text.Json.JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.DefaultIgnoreCondition =
                    System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
                options.JsonSerializerOptions.UnmappedMemberHandling =
                    System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow;
                options.JsonSerializerOptions.Converters.Add(
                    new Explore.API.Serialization.OptionalUpdateJsonConverterFactory());
                options.JsonSerializerOptions.Converters.Add(
                    new Explore.API.Serialization.ModerationAuthorityScopeJsonConverter());
                options.JsonSerializerOptions.Converters.Add(
                    new Explore.API.Serialization.ModerationSubjectReferenceJsonConverter());
                options.JsonSerializerOptions.Converters.Add(
                    new Explore.API.Serialization.ModerationRuleReferenceJsonConverter());
                options.JsonSerializerOptions.Converters.Add(
                    new Explore.API.Serialization.ModerationProposalJsonConverter());
                options.JsonSerializerOptions.Converters.Add(
                    new Explore.API.Serialization.ModerationClassificationMaterialJsonConverter());
                options.JsonSerializerOptions.Converters.Add(
                    new System.Text.Json.Serialization.JsonStringEnumConverter());
            });
        builder.Services.AddSingleton<
            IConfigureOptions<Microsoft.AspNetCore.Mvc.MvcOptions>,
            Explore.API.Serialization.ApiMediaTypeFormatterSetup>();
        builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory =
                Explore.API.ExceptionHandling.ApiValidationProblemDetailsFactory.CreateInvalidModelStateResponse;
            options.ClientErrorMapping[StatusCodes.Status415UnsupportedMediaType].Title =
                "Unsupported media type";
            options.ClientErrorMapping[StatusCodes.Status415UnsupportedMediaType].Link =
                "https://tools.ietf.org/html/rfc9110#section-15.5.16";
        });
        builder.Services.AddApiExceptionHandling();
        builder.Services.AddLocalization();
        builder.Services.Configure<Microsoft.AspNetCore.Builder.RequestLocalizationOptions>(options =>
        {
            var cultures = Explore.Domain.Common.Localization.CultureRegistry.GetAll()
                .Select(entry => new System.Globalization.CultureInfo(entry.Code))
                .ToArray();
            options.SupportedCultures = cultures;
            options.SupportedUICultures = cultures;
            options.DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture("en");
            options.RequestCultureProviders.Clear();
            options.RequestCultureProviders.Insert(
                0,
                new Microsoft.AspNetCore.Localization.CookieRequestCultureProvider());
            options.RequestCultureProviders.Insert(
                1,
                new Microsoft.AspNetCore.Localization.AcceptLanguageHeaderRequestCultureProvider());
        });

        builder.Services.AddEndpointsApiExplorer();
        foreach (string documentName in AudienceDocumentSelection.Documents)
        {
            builder.Services.AddOpenApi(documentName, options => ConfigureOpenApiDocument(options, documentName));
        }

        builder.AddApiBackgroundProcessing(
            isOpenApiGeneration,
            emailDispatchProcessorSettings,
            emailDispatchRabbitMqSettings);

        builder.Services.AddApiCors(builder.Configuration);
        builder.Host.UseApiDiagnosticLogging();
        builder.Services.AddApiAuthentication(
            builder.Configuration,
            builder.Environment,
            skipAuthorityWarmup: isOpenApiGeneration ||
                builder.Configuration.GetValue<bool>("Testing:SkipJwtAuthorityWarmup"));

        builder.Services.AddHsts(options =>
        {
            options.Preload = true;
            options.IncludeSubDomains = true;
            options.MaxAge = TimeSpan.FromDays(365);
        });
        var httpsRedirectionEnabled = builder.Configuration.GetValue("HttpsRedirection:Enabled", true);
        builder.Services.AddHttpsRedirection(options =>
        {
            options.RedirectStatusCode = StatusCodes.Status308PermanentRedirect;
            var configuredHttpsPort = builder.Configuration.GetValue<int?>("HttpsRedirection:HttpsPort");
            if (configuredHttpsPort.HasValue)
            {
                options.HttpsPort = configuredHttpsPort.Value;
            }
            else if (builder.Environment.IsDevelopment())
            {
                options.HttpsPort = 7039;
            }
        });

        builder.Services.AddHealthChecks()
            .AddCheck(
                "shutdown",
                () => isShuttingDown()
                    ? HealthCheckResult.Unhealthy("Application is shutting down")
                    : HealthCheckResult.Healthy(),
                tags: ["live", "ready"])
            .AddDbContextCheck<ExploreDbContext>("database", tags: ["ready"])
            .AddCheck<SmtpHealthCheck>(
                "smtp",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "smtp", "infrastructure"],
                timeout: TimeSpan.FromSeconds(5))
            .AddCheck<EmailDispatchHealthCheck>(
                "email-dispatch",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "email", "dispatch", "infrastructure"])
            .AddCheck<EmailDispatchRetentionCleanupHealthCheck>(
                "email-dispatch-retention-cleanup",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "email", "retention", "cleanup", "infrastructure"])
            .AddCheck<EmailDispatchRabbitMqHealthCheck>(
                "email-dispatch-rabbitmq",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "email", "dispatch", "rabbitmq", "infrastructure"])
            .AddCheck<WebPushDispatchHealthCheck>(
                "web-push-dispatch",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "web-push", "dispatch", "infrastructure"])
            .AddCheck<NotificationFanoutHealthCheck>(
                "notification-fanout",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "notification", "fanout", "infrastructure"])
            .AddCheck<SchedulerHealthCheck>(
                "scheduler",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "scheduler", "background", "infrastructure"])
            .AddCheck<IdempotencyCleanupHealthCheck>(
                "idempotency-cleanup",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "idempotency", "cleanup", "infrastructure"])
            .AddCheck<AiRetentionCleanupHealthCheck>(
                "ai-retention-cleanup",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "ai", "retention", "cleanup", "infrastructure"])
            .AddCheck<McpAdapterHealthCheck>(
                "mcp-adapter",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "ai", "mcp", "infrastructure"])
            .AddCheck<StorageReadinessHealthCheck>(
                "storage",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "storage", "infrastructure"])
            .AddCheck<StorageReconciliationHealthCheck>(
                "storage-reconciliation",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "storage", "reconciliation", "infrastructure"])
            .AddCheck<LocalWebhookDeliveryHealthCheck>(
                "webhook-local-delivery",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "webhooks", "local", "infrastructure", "webhook-local-readiness"])
            .AddCheck<IncomingWebhookEffectHealthCheck>(
                "webhook-coop-effects",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "webhooks", "coop", "infrastructure", "webhook-coop-effect-readiness"])
            .AddCheck<QueueDrainReadinessHealthCheck>(
                "queue-drains",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "scheduler", "background", "infrastructure", "queue-drain-readiness"])
            .AddCheck<PaymentReconciliationHealthCheck>(
                "payment-reconciliation",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "payments", "reconciliation", "infrastructure"])
            .AddCheck<RefundReconciliationHealthCheck>(
                "refund-reconciliation",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "payments", "refunds", "reconciliation", "infrastructure"])
            .AddCheck<SvixWebhookProviderHealthCheck>(
                "webhook-svix-provider",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "webhooks", "svix", "infrastructure", "webhook-svix-readiness"])
            .AddCheck<ListmonkIntegrationHealthCheck>(
                "listmonk-integration",
                failureStatus: HealthStatus.Degraded,
                tags: ["ready", "integrations", "listmonk", "infrastructure"],
                timeout: TimeSpan.FromSeconds(5))
            .AddCheck<CerbosReadinessHealthCheck>(
                "cerbos",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "cerbos", "infrastructure"])
            .AddCheck<AtprotoJetstreamReadinessHealthCheck>(
                "atproto-jetstream",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "atproto", "federation", "infrastructure"])
            .AddCheck<AiProviderHealthCheck>(
                "ai-provider",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "ai", "provider", "infrastructure"])
            .AddCheck<GeocodingReadinessHealthCheck>(
                "geocoding",
                failureStatus: HealthStatus.Degraded,
                tags: ["ready", "geocoding", "provider", "infrastructure"])
            .AddCheck<PrivacyErasureReadinessHealthCheck>(
                "privacy-erasure",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "privacy", "erasure", "infrastructure"])
            .AddCheck<EventLocationReviewQueueHealthCheck>(
                "event-location-privacy-review",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "privacy", "location", "remediation", "infrastructure"]);

        builder.Services.AddApiRequestTimeouts(builder.Configuration);
        if (!isOpenApiGeneration)
        {
            builder.Services.AddMcpServer()
                .WithHttpTransport(options => options.Stateless = mcpAdapterSettings.Stateless)
                .AddAuthorizationFilters()
                .WithTools<AiToolRegistryMcpTools>()
                .WithTools<AiAssistantMcpTools>()
                .WithTools<EventManagementMcpTools>()
                .WithResources<AiAssistantMcpResources>()
                .WithResources<EventManagementMcpResources>()
                .WithPrompts<AiAssistantMcpPrompts>();
            // Scoped because the disclosure gateway it wraps resolves per-request tenant disclosure policy.
            builder.Services.AddScoped<Explore.API.Mcp.EventMcpLocationDisclosureGuard>();
            builder.Services.AddSingleton<IConfigureOptions<McpServerOptions>, AiMcpProjectedToolOptionsSetup>();
        }

        builder.Services.AddApiRateLimiting(builder.Configuration, builder.Environment);
        builder.Services.AddOpenFeature(featureBuilder =>
            featureBuilder.AddInMemoryProvider(flags => { }));

        return new ApiHostCompositionState(
            isOpenApiGeneration,
            useQuartzScheduler,
            httpsRedirectionEnabled,
            ownsDevelopmentMigrations,
            ownsConfigurationManifestStartup);
    }


    /// <summary>
    /// Configures one audience-scoped OpenAPI document. Every document shares the same schema identities and
    /// transformer chain; only the operation selection and the title differ.
    /// </summary>
    private static void ConfigureOpenApiDocument(OpenApiOptions options, string documentName)
    {
        options.CreateSchemaReferenceId = type => ModerationIntentSchemaTransformer.IsIntent(type.Type)
            ? type.Type.Name : OpenApiOptions.CreateDefaultSchemaReferenceId(type);
        options.ShouldInclude = description => AudienceDocumentSelection.ShouldInclude(documentName, description);
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = documentName switch
            {
                AudienceDocumentSelection.PublicDocument => "Event Public API",
                AudienceDocumentSelection.OperatorDocument => "Event Operator API",
                _ => "Event API"
            };
            document.Info.Version = "v0.1";
            return Task.CompletedTask;
        });
        options.AddDocumentTransformer<KeycloakOpenApiSecurityTransformer>();
        options.AddDocumentTransformer<ManagedControlPlaneOpenApiSecurityTransformer>();
        options.AddDocumentTransformer<PrivacyErasureReceiptOpenApiSecurityTransformer>();
        options.AddDocumentTransformer<ModerationRecognitionCorrectionOpenApiSecurityTransformer>();
        options.AddDocumentTransformer<LocalCredentialReplacementOpenApiSecurityTransformer>();
        options.AddDocumentTransformer<AdmissionScannerOpenApiSecurityTransformer>();
        options.AddDocumentTransformer<HalDtoSchemaTransformer>();
        options.AddSchemaTransformer<ExternalApiKeyIssuanceSchemaTransformer>();
        options.AddSchemaTransformer<ModerationIntentSchemaTransformer>();
        options.AddSchemaTransformer<LocalizationImportSchemaTransformer>();
        options.AddSchemaTransformer<LearningRequestSchemaTransformer>();
        options.AddDocumentTransformer<QuotaExceededDetailsOpenApiTransformer>();
        options.AddDocumentTransformer<OpenApiStringEnumDocumentTransformer>();
        options.AddDocumentTransformer<ModerationIntentSchemaTransformer>();
        options.AddDocumentTransformer<OperatorIdentityManifestSchemaTransformer>();
        options.AddDocumentTransformer<SetupLiveRequestBodyTransformer>();
        options.AddDocumentTransformer<OperationIdInvariantTransformer>();
        options.AddDocumentTransformer<ProblemCatalogueDocumentTransformer>();
        // Last document pass: scoped documents keep only schemas their own operations reach.
        options.AddDocumentTransformer<UnreferencedComponentSchemaPruningTransformer>();
        options.AddOperationTransformer<EndpointClassificationTransformer>();
        options.AddOperationTransformer<KeycloakOpenApiSecurityTransformer>();
        options.AddOperationTransformer<ManagedControlPlaneOpenApiSecurityTransformer>();
        options.AddOperationTransformer<PrivacyErasureReceiptOpenApiSecurityTransformer>();
        options.AddOperationTransformer<ModerationRecognitionCorrectionOpenApiSecurityTransformer>();
        options.AddOperationTransformer<ModerationNoticeOpenApiSecurityTransformer>();
        options.AddOperationTransformer<LocalCredentialReplacementOpenApiSecurityTransformer>();
        options.AddOperationTransformer<AdmissionScannerOpenApiSecurityTransformer>();
        options.AddOperationTransformer<StorageUploadRequestBodyTransformer>();
        options.AddOperationTransformer<SetupLiveRequestBodyTransformer>();
        options.AddOperationTransformer<ConfigurationImportRequestBodyTransformer>();
        options.AddOperationTransformer<EventOpenGraphImageResponseTransformer>();
        options.AddOperationTransformer<EventResourceContentResponseTransformer>();
        options.AddOperationTransformer<ConfigurationManifestExportResponseTransformer>();
        // Runs last so every response-content transformer above has settled its media types first.
        options.AddOperationTransformer<ProblemDetailsMediaTypeOperationTransformer>();
    }

    /// <summary>
    /// Registers every long-running in-process worker the API host owns, in one place, with its enablement
    /// condition stated inline.
    /// <para>
    /// The topology is deliberately literal rather than data-driven: which workers run in which environment,
    /// and under which feature flag, is an operational fact self-hosters need to be able to read off the
    /// composition root. Periodic maintenance sweeps are absent here because they moved to the Quartz
    /// scheduler — see <c>QuartzSchedulerExtensions.RegisterMaintenanceSweeps</c>.
    /// </para>
    /// <para>
    /// OpenAPI generation runs the host to emit a document, so nothing that would start doing real work may
    /// be registered during it; the <c>Testing</c> environment is excluded for the same reason.
    /// </para>
    /// </summary>
    private static void AddApiBackgroundProcessing(
        this WebApplicationBuilder builder,
        bool isOpenApiGeneration,
        EmailDispatchProcessorSettings emailDispatchProcessorSettings,
        EmailDispatchRabbitMqSettings emailDispatchRabbitMqSettings)
    {
        var isTesting = builder.Environment.IsEnvironment("Testing");

        if (!isOpenApiGeneration && !isTesting)
        {
            builder.Services.AddHostedService<Explore.Infrastructure.Services.Federation.AtprotoJetstreamSubscriber>();
        }

        builder.Services.AddSingleton<IAiAssistantRunQueue, AiAssistantRunQueue>();
        if (isOpenApiGeneration)
        {
            return;
        }

        builder.Services.AddHostedService<AiAssistantRunWorker>();
        builder.Services.AddHostedService<OutboxProcessor>();

        if (!isTesting)
        {
            builder.Services.AddHostedService<NotificationFanoutProcessor>();
            builder.Services.AddHostedService<WebhookEventTypeCatalogSyncWorker>();
            builder.Services.AddHostedService<SvixWebhookEventTypeSyncWorker>();
            builder.Services.AddHostedService<ManagedControlPlaneRegistrationWorker>();
            builder.Services.AddHostedService<AiProviderSettingsBootstrapWorker>();
            builder.Services.AddSingleton<CerbosPolicyBootSyncRunner>();
            builder.Services.AddHostedService<CerbosPolicyBootSyncWorker>();
        }

        // The hosted-service dispatch loop is the scheduler-free fallback for the same drain service the
        // Quartz `email-dispatch-drain` job uses; exactly one of the two modes runs.
        if (emailDispatchProcessorSettings.Enabled &&
            emailDispatchProcessorSettings.Mode == EmailDispatchProcessorMode.HostedService)
        {
            builder.Services.AddHostedService<EmailDispatchProcessor>();
        }

        if (!emailDispatchRabbitMqSettings.Enabled)
        {
            return;
        }

        builder.Services.AddHostedService<EmailDispatchRabbitMqPointerPublisherService>();
        builder.Services.AddHostedService<EmailDispatchRabbitMqConsumerService>();
        if (emailDispatchRabbitMqSettings.DeadLetterReplayEnabled)
        {
            builder.Services.AddHostedService<EmailDispatchRabbitMqDeadLetterReplayService>();
        }
    }
}
