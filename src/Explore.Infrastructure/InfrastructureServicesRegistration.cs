using Azure.AI.OpenAI;
using Azure.Identity;
using System.ClientModel;
using System.ClientModel.Primitives;
using Explore.Application.Features.AiAssistant.Requests.Queries;
using Cerbos.Sdk;
using Cerbos.Sdk.Builder;
using Explore.Application.Contracts.Admissions;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Infrastructure.Ai;
using Explore.Application.Contracts.Infrastructure.Geocoding;
using Explore.Application.Contracts.Payments;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Contracts.Services.Registration;
using Explore.Application.Contracts.Strategies;
using Explore.Application.Contracts.Webhooks;
using Explore.Application.Features.ConfigurationManifest.Managed;
using Explore.Application.Management;
using Explore.Application.Services;
using Explore.Application.Services.Registration;
using Explore.Application.Services.Webhooks;
using Explore.Application.Utilities;
using Explore.Infrastructure.Ai;
using Explore.Infrastructure.Analytics;
using Explore.Infrastructure.Authentication;
using Explore.Infrastructure.Configuration;
using Explore.Infrastructure.Geocoding;
using Explore.Infrastructure.Identity;
using Explore.Infrastructure.Integrations.Listmonk;
using Explore.Infrastructure.Localization;
using Explore.Infrastructure.Localization.Resilience;
using Explore.Infrastructure.Mail;
using Explore.Infrastructure.Mail.Unsubscribe;
using Explore.Infrastructure.Management;
using Explore.Infrastructure.Messaging;
using Explore.Infrastructure.NotificationFanout;
using Explore.Infrastructure.Payments.Stripe;
using Explore.Infrastructure.Payments.Stripe.Checkout;
using Explore.Infrastructure.Payments.Stripe.Refunds;
using Explore.Infrastructure.Registration;
using Explore.Infrastructure.Services;
using Explore.Infrastructure.Services.Federation;
using Explore.Infrastructure.Services.Keycloak;
using Explore.Application.Contracts.Moderation;
using Explore.Infrastructure.Services.Moderation;
using Explore.Infrastructure.Services.Moderation.Coop;
using Explore.Infrastructure.Services.Privacy;
using Explore.Infrastructure.Services.Registration;
using Explore.Infrastructure.Services.Registration.Providers.Formbricks;
using Explore.Infrastructure.Services.Registration.Providers.GoogleForms;
using Explore.Infrastructure.Services.Registration.Providers.MicrosoftForms;
using Explore.Infrastructure.Services.Registration.Providers.SubmissionSinks;
using Explore.Infrastructure.Storage;
using Explore.Infrastructure.Strategies;
using Explore.Infrastructure.SupportAccess;
using Explore.Infrastructure.ConfigurationManifest;
using Explore.Infrastructure.Webhooks;
using Explore.Infrastructure.WebPush;
using Explore.Infrastructure.Waitlist;
using Explore.Infrastructure.Recovery;
using Explore.Infrastructure.Deployment;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Explore.Application.Contracts.Deployment;

namespace Explore.Infrastructure;

public static class InfrastructureServicesRegistration
{
    private static readonly HttpClient AzureIdentityHttpClient = new(
        AiTransportAuthority.CreateHandler(new AiProviderSettings(), instanceScope: false));

    public static IServiceCollection ConfigureInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment? environment = null,
        bool registerBackgroundWorkers = true)
    {
        services.AddScoped<IConfigurationTransferDestinationResolver,
            ConfigurationTransferDestinationResolver>();
        services.AddOptions<PhotonGeocodingOptions>()
            .Configure(options =>
            {
                // An explicit schedule replaces defaults rather than extending them during binding.
                if (configuration.GetSection($"{PhotonGeocodingOptions.SectionName}:RetryDelaysMilliseconds").Exists())
                    options.RetryDelaysMilliseconds = [];
            })
            .Bind(configuration.GetSection(PhotonGeocodingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<
            IValidateOptions<PhotonGeocodingOptions>,
            PhotonOptionsValidator>();
        services.AddHttpClient(GeocodingReadinessProbe.HttpClientName, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(2)
            });
        services.AddSingleton<GeocodingReadinessProbe>();
        services.AddDataProtection();

        string geocodingProvider =
            configuration[$"{PhotonGeocodingOptions.SectionName}:Provider"]
            ?? PhotonGeocodingOptions.DisabledProvider;
        if (string.Equals(
            geocodingProvider,
            PhotonGeocodingOptions.PhotonProvider,
            StringComparison.OrdinalIgnoreCase))
        {
            services.AddHttpClient<PhotonGeocodingAdapter>(client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(2)
            });
            services.AddScoped<IAddressSuggestionProviderGateway>(provider =>
                provider.GetRequiredService<PhotonGeocodingAdapter>());
            services.AddSingleton<
                IAddressSelectionProtector,
                DataProtectionAddressSelectionProtector>();
        }
        else
        {
            services.AddSingleton<
                IAddressSuggestionProviderGateway,
                DisabledAddressSuggestionProviderGateway>();
            services.AddSingleton<
                IAddressSelectionProtector,
                DisabledAddressSelectionProtector>();
        }

        services.AddConfigurationManifestStartup(configuration,
            Explore.Application.Features.ConfigurationManifest.Application.ConfigurationManifestEffectDeliveryMode.DeferredToRuntime);
        services.AddScoped<ConfiguredAdministratorBootstrapProvider>();
        services.AddScoped<
            IConfiguredAdministratorBootstrapProvider>(provider =>
                provider.GetRequiredService<ConfiguredAdministratorBootstrapProvider>());
        services.AddScoped<ConfiguredAdministratorBootstrapStartupRunner>();
        services.AddScoped<Explore.Application.Features.InstanceOnboarding.Services.LocalAdministratorBootstrapOperation>();
        services.AddScoped<LocalAdministratorBootstrapRunner>();

        services.AddOptions<AtprotoInfrastructureOptions>()
            .Bind(configuration.GetSection(AtprotoInfrastructureOptions.SectionName));
        services.AddOptions<AtprotoJetstreamOptions>()
            .Bind(configuration.GetSection(AtprotoJetstreamOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AtprotoJetstreamOptions>, AtprotoJetstreamOptionsValidator>();
        services.AddSingleton<IAtprotoJetstreamEventSource, CarpaNetJetstreamEventSource>();
        services.AddSingleton<AtprotoJetstreamLiveness>();
        services.AddSingleton<IAtprotoJetstreamArchiveClient, CarpaNetJetstreamArchiveClient>();
        services.AddSingleton<IAtprotoFederationArchiveProbe, AtprotoJetstreamArchiveProbe>();
        services.AddSingleton<IAtprotoJetstreamRuntimeStore, AtprotoJetstreamRuntimeStore>();
        services.AddScoped<IAtprotoThumbnailBlobGateway, AtprotoThumbnailBlobGateway>();
        services.AddScoped<AtprotoOAuthClientFactory>();
        services.AddScoped<AtprotoCoreClientFactory>();
        services.AddScoped<AtprotoSessionEnvelopeProtector>();
        services.AddScoped<AtprotoTransientCleanupService>();
        services.AddScoped<IAtprotoOAuthSecurityGateway, AtprotoOAuthSecurityGateway>();
        services.AddScoped<IAtprotoPublicationPayloadBuilder, AtprotoPublicationPayloadBuilder>();
        services.AddScoped<IAtprotoPdsDeliveryGateway, AtprotoPdsDeliveryGateway>();
        services.AddSingleton<IAtprotoPdsSnapshotGateway, AtprotoPdsSnapshotGateway>();
        services.AddOptions<PdsSyncSettings>()
            .Bind(configuration.GetSection(PdsSyncSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PdsSyncSettings>, PdsSyncSettingsValidator>();
        services.AddSingleton<IPdsSyncDrainService, PdsSyncDrainService>();

        services.AddScoped<IPrivacyErasureReplayService, PrivacyErasureReplayService>();
        services.AddScoped<IPrivacyErasureProviderLocatorProtector, PrivacyErasureProviderLocatorProtector>();
        services.AddScoped<IRegistrationSensitiveValueProtector, RegistrationSensitiveValueProtector>();
        services.AddScoped<IPrivacyErasureCredentialCleanupService, PrivacyErasureCredentialCleanupService>();
        services.AddOptions<StripePaymentOptions>()
            .Bind(configuration.GetSection(StripePaymentOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<StripePaymentOptions>, StripePaymentOptionsValidator>();
        services.AddHttpClient(StripeConnectAccountAdapter.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        });
        services.AddScoped<IOrganizerPaymentOnboardingProvider, StripeConnectAccountAdapter>();
        services.AddHttpClient(StripeCheckoutAdapter.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        });
        services.AddScoped<StripeCheckoutAdapter>();
        services.AddScoped<IHostedCheckoutSessionCreator>(provider => provider.GetRequiredService<StripeCheckoutAdapter>());
        services.AddScoped<IHostedCheckoutSessionRetriever>(provider => provider.GetRequiredService<StripeCheckoutAdapter>());
        services.AddScoped<IPaymentIntentRetriever>(provider => provider.GetRequiredService<StripeCheckoutAdapter>());
        services.AddScoped<IPaymentCancellationProvider>(provider => provider.GetRequiredService<StripeCheckoutAdapter>());
        services.AddScoped<IPaymentProviderDescriptor>(provider => provider.GetRequiredService<StripeCheckoutAdapter>());
        services.AddScoped<ICheckoutDispatchExecutionScopeFactory, CheckoutDispatchExecutionScopeFactory>();
        services.AddScoped<Explore.Infrastructure.Services.RegistrationPaymentCheckoutDispatchService>();
        services.AddHttpClient(StripeRefundAdapter.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        });
        services.AddScoped<StripeRefundAdapter>();
        services.AddScoped<IRefundCreator>(provider => provider.GetRequiredService<StripeRefundAdapter>());
        services.AddScoped<IRefundRetriever>(provider => provider.GetRequiredService<StripeRefundAdapter>());

        services.AddOptions<ManagedControlPlaneOptions>()
            .Bind(configuration.GetSection(ManagedControlPlaneOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ManagedControlPlaneOptions>, ManagedControlPlaneOptionsValidator>();
        services.AddHttpClient<IManagedControlPlaneRegistrationClient, ManagedControlPlaneRegistrationClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(10)
            });

        // Email service: provider-agnostic SMTP via MailKit
        // Config resolved per-tenant from cascading settings engine (SystemSetting → TenantSetting)
        // Instance admin can lock settings to enforce SaaS-wide SMTP or let tenants override
        services.AddScoped<ISmtpConfigResolver, SmtpConfigResolver>();
        services.AddScoped<EmailDeliveryCapabilityResolver>();
        services.AddScoped<IEmailDeliveryCapabilityResolver>(provider => provider.GetRequiredService<EmailDeliveryCapabilityResolver>());
        services.AddScoped<SmtpEmailService>(provider => new SmtpEmailService(
            provider.GetRequiredService<ISmtpConfigResolver>(), provider.GetRequiredService<ILogger<SmtpEmailService>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Explore.Application.Contracts.Notifications.IModerationNoticeEmailAuthority>()));
        services.AddScoped<IEmailService>(provider => provider.GetRequiredService<SmtpEmailService>());
        services.AddScoped<IEmailConnectionTester>(provider => provider.GetRequiredService<SmtpEmailService>());
        services.AddSingleton<IEmailDispatchDrainService, EmailDispatchDrainService>();
        services.AddScoped<IEmailUnsubscribeTokenService, EmailUnsubscribeTokenService>();
        services.AddScoped<IEmailDeliveryDisableTokenService, EmailDeliveryDisableTokenService>();
        services.AddSingleton<IGuestCapabilityTokenService, GuestCapabilityTokenService>();
        services.AddSingleton<IAnonymousRegistrationChallengeService, AnonymousRegistrationChallengeService>();
        services.AddScoped<IRegistrationProviderDescriptor, NullRegistrationProviderDescriptor>();
        services.AddScoped<IRegistrationProviderDescriptor, NativeRegistrationProviderDescriptor>();
        services.AddScoped<IRegistrationProviderDescriptor, FormbricksCloudRegistrationProviderDescriptor>();
        services.AddScoped<IRegistrationProviderDescriptor, FormbricksSelfHostedRegistrationProviderDescriptor>();
        services.AddScoped<IRegistrationProviderDescriptor, GoogleFormsRegistrationProviderDescriptor>();
        services.AddScoped<IRegistrationProviderDescriptor, MicrosoftFormsRegistrationProviderDescriptor>();
        services.AddScoped<IRegistrationProviderDescriptor, CsvRegistrationProviderSubmissionSink>();
        services.AddScoped<IRegistrationProviderDescriptor>(sp => sp.GetRequiredService<GoogleSheetsRegistrationProviderSubmissionSink>());
        services.AddScoped<IRegistrationProviderDescriptor>(sp => sp.GetRequiredService<WebhookRegistrationProviderSubmissionSink>());
        services.AddScoped<IRegistrationProviderRegistry, RegistrationProviderRegistry>();
        services.AddScoped<IPromotionCodeDigestService, PromotionCodeDigestService>();
        services.AddScoped<IAdmissionCredentialDigestService, AdmissionCredentialDigestService>();
        services.AddScoped<IAdmissionCheckInCredentialDigestService, AdmissionCheckInCredentialDigestService>();
        services.AddScoped<IAdmissionCheckInAuthority, AdmissionCheckInAuthority>();
        services.AddScoped<IAdmissionScannerCapabilityMaterialService, AdmissionScannerCapabilityMaterialService>();
        services.AddScoped<IAdmissionRecoveryCapabilityService, AdmissionRecoveryCapabilityService>();
        services.AddSingleton<IAdmissionRecoveryRateLimiter, AdmissionRecoveryRateLimiter>();
        services.AddSingleton<IAdmissionQrRenderer, AdmissionQrSvgRenderer>();
        services.AddScoped<IAdmissionDeliveryEnvelopeProtector, AdmissionDeliveryEnvelopeProtector>();
        services.AddScoped<IAdmissionRecoveryDeliveryEnvelopeProtector, AdmissionRecoveryDeliveryEnvelopeProtector>();
        services.AddScoped<IAdmissionRecoveryRequestEnvelopeProtector, AdmissionRecoveryRequestEnvelopeProtector>();
        services.AddScoped<IAdmissionCredentialDirectDeliveryChannel>(provider => new AdmissionEmailCredentialDeliveryChannel(
            provider.GetRequiredService<IEmailService>(), provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAdmissionRecoveryDirectDeliveryChannel>(provider => new AdmissionRecoveryEmailDeliveryChannel(
            provider.GetRequiredService<IEmailService>(), provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<Explore.Application.Contracts.Persistence.ISystemSettingRepository>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IGooglePubSubOidcTokenValidator, GooglePubSubOidcTokenValidator>();
        services.AddScoped<RegistrationProviderSubscriptionLifecycleService>();
        services.AddHttpClient(FormbricksRegistrationProviderAdapter.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        });
        services.AddScoped<FormbricksRegistrationProviderAdapter>(sp => new FormbricksRegistrationProviderAdapter(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(FormbricksRegistrationProviderAdapter.HttpClientName),
            sp.GetRequiredService<Explore.Application.Contracts.Secrets.ISecretResolver>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddHttpClient(GoogleFormsRegistrationProviderAdapter.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        });
        services.AddScoped<GoogleFormsRegistrationProviderAdapter>(sp => new GoogleFormsRegistrationProviderAdapter(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(GoogleFormsRegistrationProviderAdapter.HttpClientName),
            sp.GetRequiredService<Explore.Application.Contracts.Secrets.ISecretResolver>(),
            sp.GetRequiredService<IRegistrationProviderConnectionCheckpoint>(),
            sp.GetRequiredService<IGooglePubSubOidcTokenValidator>()));
        services.AddHttpClient(GoogleSheetsRegistrationProviderSubmissionSink.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        });
        services.AddScoped<GoogleSheetsRegistrationProviderSubmissionSink>(sp => new GoogleSheetsRegistrationProviderSubmissionSink(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(GoogleSheetsRegistrationProviderSubmissionSink.HttpClientName),
            sp.GetRequiredService<Explore.Application.Contracts.Secrets.ISecretResolver>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddHttpClient(WebhookRegistrationProviderSubmissionSink.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(sp =>
            sp.GetRequiredService<WebhookEndpointSafetyPolicy>()
                .CreateHttpMessageHandler(TimeSpan.FromSeconds(10)));
        services.AddScoped<WebhookRegistrationProviderSubmissionSink>(sp => new WebhookRegistrationProviderSubmissionSink(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(WebhookRegistrationProviderSubmissionSink.HttpClientName),
            sp.GetRequiredService<Explore.Application.Contracts.Secrets.ISecretResolver>(),
            sp.GetRequiredService<WebhookEndpointSafetyPolicy>(),
            sp.GetRequiredService<IOptionsMonitor<WebhookOptions>>(),
            sp.GetRequiredService<TimeProvider>()));

        // Legacy S3-compatible object storage service. New local-first flows use IFileStorageProvider.
        services.AddScoped<S3ConfigResolver>();
        services.AddScoped<IS3ConfigResolver>(sp => sp.GetRequiredService<S3ConfigResolver>());
        services.AddScoped<IInstanceS3ConfigResolver>(sp => sp.GetRequiredService<S3ConfigResolver>());
        services.AddHierarchicalSettingsReader();
        services.AddSingleton<S3ConfigCacheRegistry>();
        services.AddSingleton<IS3ClientFactory, S3ClientFactory>();
        services.AddScoped<IS3PreflightVerifier, S3PreflightVerifier>();
        services.AddScoped<IObjectStorageService, ObjectStorageService>();
        services.AddOptions<LocalFileStorageOptions>()
            .Bind(configuration.GetSection(LocalFileStorageOptions.SectionName));
        services.AddSingleton<IValidateOptions<LocalFileStorageOptions>, LocalFileStorageOptionsValidator>();
        services.AddSingleton<IFileStorageProvider, LocalFileStorageProvider>();
        services.AddScoped<IFileStorageProvider, S3FileStorageProvider>();
        services.AddScoped<IFileStorageProviderResolver, FileStorageProviderResolver>();
        services.AddScoped<IStorageProviderBindingService, StorageProviderBindingService>();
        services.AddScoped<ManagedStorageProducer>();

        // Identity services
        services.AddScoped<IUserContext, UserContext>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<ISupportAccessSessionService, SupportAccessSessionService>();
        services.AddScoped<IPublicUrlBuilder, PublicUrlBuilder>();
        services.AddScoped<IEventReportEvidenceProtector, EventReportEvidenceProtector>();
        services.AddScoped<ILocalVisitorEnrollmentIntentProtector, LocalVisitorEnrollmentIntentProtector>();
        services.AddScoped<ModerationRecognitionKeyRingProvider>();
        services.AddScoped<IModerationRecognitionKeyRingProvider>(provider =>
            provider.GetRequiredService<ModerationRecognitionKeyRingProvider>());
        services.AddScoped<IModerationRecognitionKeyMaterialSource>(provider =>
            provider.GetRequiredService<ModerationRecognitionKeyRingProvider>());
        services.AddSingleton<IModerationMeasurementReceiptVerifier, ModerationMeasurementReceiptVerifier>();
        services.AddSingleton<IModerationMeasurementCatalogueSource, ModerationMeasurementCatalogueSource>();
        services.AddSingleton<IModerationMeasurementRuntimeArtifacts, ModerationMeasurementRuntimeArtifacts>();
        services.AddOptions<ModerationProviderOptions>()
            .Bind(configuration.GetSection(ModerationProviderOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ModerationProviderOptions>, ModerationProviderOptionsValidator>();
        services.AddOptions<OspreyProviderOptions>()
            .Bind(configuration.GetSection(OspreyProviderOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<OspreyProviderOptions>, OspreyProviderOptionsValidator>();
        services.AddOptions<CoopProviderOptions>()
            .Bind(configuration.GetSection(CoopProviderOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<CoopProviderOptions>, CoopProviderOptionsValidator>();
        services.AddScoped<LocalEventReportProvider>();
        services.AddScoped<NoopModerationSignalProvider>();
        services.AddHttpClient(OspreyModerationSignalProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddScoped<OspreyModerationSignalProvider>();
        services.AddHttpClient(CoopReviewQueueProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.None,
            AllowAutoRedirect = false,
            UseCookies = false
        });
        services.AddScoped<CoopReviewQueueProvider>();
        services.AddScoped<NoopReviewQueueProvider>();
        services.AddScoped<IReportingRoutingPolicyResolver, ReportingRoutingPolicyResolver>();
        services.AddScoped<CompositeEventReportProvider>(sp => new CompositeEventReportProvider(
            sp.GetRequiredService<LocalEventReportProvider>(),
            sp.GetRequiredService<OspreyModerationSignalProvider>(),
            sp.GetRequiredService<CoopReviewQueueProvider>(),
            sp.GetRequiredService<IReportingRoutingPolicyResolver>()));
        services.AddScoped<RuntimeModerationProviderResolver>();
        services.AddScoped<IReportProviderSyncDispatcher, ReportProviderSyncDispatcher>();
        services.AddScoped<IEventReportProvider>(sp => sp.GetRequiredService<RuntimeModerationProviderResolver>());
        services.AddScoped<IModerationSignalProvider>(sp => sp.GetRequiredService<RuntimeModerationProviderResolver>());
        services.AddScoped<IReviewQueueProvider>(sp => sp.GetRequiredService<RuntimeModerationProviderResolver>());
        services.AddScoped<IReportDecisionExecutor>(sp => sp.GetRequiredService<RuntimeModerationProviderResolver>());

        // Webhook providers: Local is the self-hostable default; Runtime provider selects configured mode.
        services.AddOptions<WebhookOptions>()
            .Bind(configuration.GetSection(WebhookOptions.SectionName))
            .ValidateOnStart();
        services.AddOptions<WebhookDeliveryProcessorSettings>()
            .Bind(configuration.GetSection(WebhookDeliveryProcessorSettings.SectionName))
            .ValidateOnStart();
        services.AddOptions<WebhookProviderPublicationProcessorSettings>()
            .Bind(configuration.GetSection(WebhookProviderPublicationProcessorSettings.SectionName))
            .ValidateOnStart();
        services.AddOptions<WebhookRetentionSettings>()
            .Bind(configuration.GetSection(WebhookRetentionSettings.SectionName))
            .ValidateOnStart();
        services.AddOptions<WebhookBulkReplaySettings>()
            .Bind(configuration.GetSection(WebhookBulkReplaySettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<WebhookOptions>, WebhookOptionsValidator>();
        services.AddSingleton<IValidateOptions<WebhookDeliveryProcessorSettings>, WebhookDeliveryProcessorSettingsValidator>();
        services.AddSingleton<
            IValidateOptions<WebhookProviderPublicationProcessorSettings>,
            WebhookProviderPublicationProcessorSettingsValidator>();
        services.AddSingleton<IValidateOptions<WebhookRetentionSettings>, WebhookRetentionSettingsValidator>();
        services.AddSingleton<IValidateOptions<WebhookBulkReplaySettings>, WebhookBulkReplaySettingsValidator>();
        services.AddSingleton<IWebhookRetentionPolicyResolver, WebhookRetentionPolicyResolver>();
        services.AddSingleton<IWebhookRetentionCleanupService, WebhookRetentionCleanupService>();
        services.AddSingleton<IWebhookBulkReplayPolicyResolver, WebhookBulkReplayPolicyResolver>();
        services.AddSingleton<IWebhookBulkReplayService, WebhookBulkReplayService>();
        services.AddSingleton<IWebhookSignatureService, WebhookSignatureService>();
        services.AddSingleton<WebhookRetryScheduler>();
        services.AddSingleton<WebhookEndpointSafetyPolicy>();
        services.AddSingleton<WebhookEndpointSecretResolver>();
        services.AddScoped<IWebhookDeliveryGovernanceResolver, WebhookDeliveryGovernanceResolver>();
        services.AddSingleton<IWebhookDeliveryDrainService, WebhookDeliveryDrainService>();
        services.AddHttpClient(WebhookDeliveryDrainService.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        })
        .ConfigurePrimaryHttpMessageHandler(sp =>
        {
            var options = sp.GetRequiredService<IOptionsMonitor<WebhookOptions>>().CurrentValue;
            return sp.GetRequiredService<WebhookEndpointSafetyPolicy>()
                .CreateHttpMessageHandler(TimeSpan.FromSeconds(options.Local.ConnectTimeoutSeconds));
        });
        services.AddScoped<ISvixWebhookClient, SvixWebhookClient>();
        services.AddScoped<WebhookProviderPublicationDispatcher>();
        services.AddScoped<WebhookProviderPublicationReconciler>();
        services.TryAddSingleton<
            IWebhookProviderReconciliationCapabilityPolicy,
            ConformanceBackedWebhookProviderReconciliationCapabilityPolicy>();
        services.AddScoped<
            IWebhookProviderPublicationDrainService,
            WebhookProviderPublicationDrainService>();
        services.AddScoped<IWebhookProviderPortalService, SvixAppPortalService>();
        services.AddScoped<IWebhookProviderPortalEligibilityService, SvixPortalEligibilityService>();
        services.AddSingleton<IWebhookProviderCapabilityResolver, WebhookProviderCapabilityResolver>();
        services.Replace(ServiceDescriptor.Scoped<IWebhookDeliveryPlanResolver, GovernedWebhookDeliveryPlanResolver>());
        services.AddScoped<IWebhookProviderBindingAuthorityService, SvixWebhookProviderBindingAuthorityService>();
        services.AddScoped<IWebhookProviderEventTypeSyncService, SvixEventTypeSyncService>();
        // Memory cache for settings and module governance
        services.AddMemoryCache();

        // Distributed cache: default in-memory fallback.
        // Production overrides this with Redis via Aspire in Program.cs.
        services.AddDistributedMemoryCache();

        // Settings and Module Governance services
        services.AddScoped<IHierarchicalSettingsResolver, HierarchicalSettingsResolver>();
        services.AddHierarchicalSettingsReader();
        services.AddScoped<ITypedSettingsDocumentResolver, TypedSettingsDocumentResolver>();
        services.AddScoped<IResolverConfigService, ResolverConfigService>();
        services.AddScoped<ITenantContextAccessor, TenantContextAccessor>();
        services.AddSingleton<ITenantSlugCache, TenantSlugCache>();
        services.AddScoped<IModuleService, ModuleService>();

        // Admin context (hybrid JWT + database identity resolution)
        services.AddScoped<AdminContext>();
        services.AddScoped<IAdminContext>(sp => sp.GetRequiredService<AdminContext>());

        // Machine principal accessor: reads API-key-derived principal context from the current HttpContext.
        // Required so authorization providers (Cerbos + fallback) treat external API-key callers consistently with human users.
        services.AddScoped<MachinePrincipalAccessor>();
        services.AddScoped<IMachinePrincipalAccessor>(provider => provider.GetRequiredService<MachinePrincipalAccessor>());
        services.AddScoped<IPersistedApiKeyProofAccessor>(provider => provider.GetRequiredService<MachinePrincipalAccessor>());
        services.AddScoped<IMachinePrincipalExecutionAccessor>(provider => provider.GetRequiredService<MachinePrincipalAccessor>());
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.AddScoped<ILocalJwtTokenGenerator, LocalJwtTokenGenerator>();
        services.AddScoped<RuntimeAuthenticationProviderDispatcher>();
        services.AddScoped<IAuthenticationProviderDispatcher>(provider =>
            provider.GetRequiredService<RuntimeAuthenticationProviderDispatcher>());
        services.AddScoped<IAuthenticationProviderModeCacheInvalidator>(provider =>
            provider.GetRequiredService<RuntimeAuthenticationProviderDispatcher>());
        services.AddSingleton<
            ITicketingDeploymentCapabilityCatalog,
            TicketingDeploymentCapabilityCatalog>();
        services.AddOptions<TicketingRecoveryOperatorOptions>()
            .Bind(configuration.GetSection(
                TicketingRecoveryOperatorOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<
            IValidateOptions<TicketingRecoveryOperatorOptions>,
            TicketingRecoveryOperatorOptionsValidator>();
        services.AddScoped<TicketingRecoveryOperatorService>();
        services.AddHealthChecks()
            .AddCheck<TicketingRecoveryHealthCheck>(
                TicketingRecoveryHealthCheck.Name,
                tags: ["ready", "recovery"]);
        services.AddOptions<
                FairReturnOrchestrationDrainSettings>()
            .Bind(configuration.GetSection(
                FairReturnOrchestrationDrainSettings
                    .SectionName))
            .ValidateOnStart();
        services.AddSingleton<
            IValidateOptions<
                FairReturnOrchestrationDrainSettings>,
            FairReturnOrchestrationDrainSettingsValidator>();
        services.AddScoped<
            FairReturnOrchestrationDrainService>();
        services.AddHealthChecks()
            .AddCheck<
                FairReturnOrchestrationHealthCheck>(
                "fair-return-orchestration",
                tags: ["ready"]);
        services.AddSingleton<IIncomingWebhookClaimExecutor, IncomingWebhookTenantExecutor>();
        services.AddSingleton<IIncomingWebhookDrainService, IncomingWebhookDrainService>();
        services.AddScoped<IIncomingWebhookProcessingService, IncomingWebhookProcessingService>();
        services.AddSingleton<IIncomingWebhookEffectClaimExecutor, IncomingWebhookEffectTenantExecutor>();
        services.AddSingleton<IIncomingWebhookEffectDrainService, IncomingWebhookEffectDrainService>();
        services.AddScoped<IIncomingWebhookEffectProcessingService, IncomingWebhookEffectProcessingService>();
        services.AddScoped<IIncomingWebhookHandler, CoopDecisionIncomingWebhookHandler>();
        services.AddScoped<IIncomingWebhookHandler, RegistrationProviderSubmissionIncomingWebhookHandler>();
        services.AddScoped<IIncomingWebhookVerifier, StripeConnectIncomingWebhookVerifier>();
        services.AddScoped<IIncomingWebhookHandler, StripeConnectIncomingWebhookHandler>();
        services.AddScoped<IIncomingWebhookHandler, StripePaymentIncomingWebhookHandler>();
        services.AddScoped<IIncomingWebhookHandler, StripeRefundIncomingWebhookHandler>();
        services.AddScoped<IIncomingWebhookHandler, StripeDisputeIncomingWebhookHandler>();
        services.AddOptions<IncomingWebhookProcessingSettings>()
            .Bind(configuration.GetSection(IncomingWebhookProcessingSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Claims transformation: enriches the server ClaimsPrincipal with DB-resolved admin authority.
        // Admin authority is not serialized to Blazor WASM; browser affordances use BFF/API/HAL/status endpoints.
        services.AddTransient<IClaimsTransformation, AdminClaimsTransformation>();

        // Configuration audit logging
        services.AddScoped<IConfigurationChangeLogService, ConfigurationChangeLogService>();
        services.AddScoped<IAuthorizationProviderConfigurationService, AuthorizationProviderConfigurationService>();
        services.AddSingleton<ICerbosEndpointHealthProbe, CerbosEndpointHealthProbe>();
        services.AddHttpClient<IKeycloakAdminClient, KeycloakAdminClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.MaxResponseContentBufferSize = 1024 * 1024;
        })
            .ConfigurePrimaryHttpMessageHandler(() =>
                new Explore.Infrastructure.Http.VettedAddressConnector(
                    () => new Explore.Infrastructure.Http.OutboundEndpointPolicy(blockPrivateNetworks: false))
                    .CreateHandler(TimeSpan.FromSeconds(10)));
        services.Configure<KeycloakLifecycleEmailOptions>(configuration.GetSection(KeycloakLifecycleEmailOptions.SectionName));
        services.AddHttpClient(KeycloakAccountAuthorityLifecycleEmailService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(45);
        })
        .ConfigurePrimaryHttpMessageHandler(() =>
            new Explore.Infrastructure.Http.VettedAddressConnector(
                () => new Explore.Infrastructure.Http.OutboundEndpointPolicy(blockPrivateNetworks: false))
                .CreateHandler(TimeSpan.FromSeconds(10)));
        services.AddScoped<IAccountAuthorityLifecycleEmailProvider, KeycloakAccountAuthorityLifecycleEmailService>();
        services.AddScoped<IAccountAuthorityLifecycleEmailProvider, LocalIdentityLifecycleEmailService>();
        services.AddScoped<ILocalIdentityLifecycleSmtpTransport, LocalIdentityLifecycleSmtpTransport>();
        services.AddScoped<LocalIdentityLifecycleDeliveryProcessor>();
        if (registerBackgroundWorkers)
            services.AddHostedService<LocalIdentityLifecycleDeliveryWorker>();

        services.AddOptions<AuthorizationProviderDeploymentOptions>()
            .Bind(configuration.GetSection(AuthorizationProviderDeploymentOptions.SectionName))
            .Validate(AuthorizationProviderDeploymentOptions.IsValid,
                "Authorization:Provider must be blank, 'local', or 'cerbos'.")
            .ValidateOnStart();
        services.AddSingleton<AuthorizationProviderBootstrapState>();

        // Both concrete providers are always registered; RuntimeAuthorizationProvider delegates at runtime.
        services.Configure<CerbosSettings>(configuration.GetSection(CerbosSettings.SectionName));
        services.Configure<CerbosAdminApiSettings>(configuration.GetSection(CerbosAdminApiSettings.SectionName));
        services.Configure<CerbosPolicyPackageOptions>(configuration.GetSection(CerbosPolicyPackageOptions.SectionName));
        services.PostConfigure<CerbosPolicyPackageOptions>(options =>
        {
            var policyPackagePath = configuration["Cerbos:PolicyPackagePath"];
            if (!string.IsNullOrWhiteSpace(policyPackagePath))
            {
                options.PoliciesPath = policyPackagePath;
            }
        });

        // Cerbos gRPC SDK client (singleton — gRPC channels are long-lived and thread-safe)
        services.AddSingleton<ICerbosClient>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<CerbosSettings>>().Value;
            var grpcEndpoint = GrpcEndpointNormalizer.Normalize(settings.GrpcEndpoint);
            var builder = CerbosClientBuilder
                .ForTarget(grpcEndpoint)
                .WithGrpcChannelOptions(CerbosGrpcChannelOptionsFactory.Create());

            if (grpcEndpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                builder = builder.WithPlaintext();

            return builder.Build();
        });

        // Client factory for BYO (Bring Your Own) Cerbos endpoints — each tenant may have its own PDP
        services.AddSingleton<ICerbosClientFactory, CerbosClientFactory>();
        services.AddSingleton<CerbosConfigCacheRegistry>();

        // Admin API client for policy package publishing (HTTP-based, separate from gRPC runtime)
        services.AddTransient<CorrelationIdDelegatingHandler>();
        Explore.Infrastructure.Http.CerbosAdminTransport.AddClients(services);

        services.AddScoped<CerbosPrincipalBuilder>();
        services.AddScoped<IHumanCerbosPrincipalReader>(provider => new HumanCerbosPrincipalReader(
            provider.GetRequiredService<Explore.Application.Contracts.Operations.IHumanCommitScopePreparation>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
            provider.GetRequiredService<Explore.Application.Authentication.IHumanAuthenticationLifetimeObserver>(),
            provider.GetRequiredService<Explore.Application.Contracts.Identity.IMachinePrincipalAccessor>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<TimeProvider>(),
            () => provider.GetRequiredService<IHumanPrincipalSourceFence>()));
        services.AddScoped<CerbosAuthorizationService>();
        services.AddHumanEventProviderMutationPreparation();
        services.AddHumanWebhookMutationPreparation();
        services.AddHumanTenantBrandingMutationPreparation();
        services.AddHumanApiKeyManagementPreparation();
        services.AddHumanAdministrativeActionPreparation();
        services.AddHumanManagedProviderProvisioningPreparation();
        services.AddHumanAccountAdministrativeActionPreparation();
        services.AddScoped<IHumanActorContextReader>(provider => new HumanActorContextReader(
            provider.GetRequiredService<Explore.Application.Contracts.Operations.IHumanCommitScopePreparation>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
            provider.GetRequiredService<Explore.Application.Authentication.IHumanAuthenticationLifetimeObserver>(),
            provider.GetRequiredService<Explore.Application.Contracts.Identity.IMachinePrincipalAccessor>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<TimeProvider>(),
            () => provider.GetRequiredService<IHumanPrincipalSourceFence>(),
            () => provider.GetRequiredService<IPolicySourceSetFence>(),
            () => provider.GetRequiredService<ISerializableAttemptOwner>(),
            () => provider.GetRequiredService<IHumanActionCommitFinalizer>(),
            () => provider.GetRequiredService<IAiActorContextRepository>()));
        services.AddScoped<IHumanEventCreationPublisherReader>(provider => new HumanEventCreationPublisherReader(
            provider.GetRequiredService<Explore.Application.Contracts.Operations.IHumanCommitScopePreparation>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
            provider.GetRequiredService<Explore.Application.Authentication.IHumanAuthenticationLifetimeObserver>(),
            provider.GetRequiredService<Explore.Application.Contracts.Identity.IMachinePrincipalAccessor>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<TimeProvider>(),
            () => provider.GetRequiredService<IHumanPrincipalSourceFence>(),
            () => provider.GetRequiredService<IPolicySourceSetFence>(),
            () => provider.GetRequiredService<ISerializableAttemptOwner>(),
            () => provider.GetRequiredService<IHumanActionCommitFinalizer>(),
            () => provider.GetRequiredService<IEventCreationPublisherRepository>()));
        services.AddLocalAdministrationPreparation();
        services.AddHumanEventTeamActionPreparation();
        services.AddHumanPrivateEventManagement();
        services.AddRegistrationPrivateReads();
        services.AddHumanSupportAdministrationPreparation();
        services.AddHumanSettingsMutationPreparation();
        Explore.Infrastructure.Storage.StorageAccountingOriginalAuthorityRegistration
            .AddStorageAccountingOriginalAuthority(services);
        Explore.Infrastructure.Storage.StorageProbeOriginalActionRegistration
            .AddStorageProbeOriginalAction(services);
        services.AddHumanEmailMutationPreparation();
        services.AddPlatformApiKeyPolicyPreparation();
        services.AddHumanFooterOperations();
        services.AddScoped<Explore.Application.Features.InstanceOnboarding.Services.CaptureAtprotoBridge>(provider =>
            Explore.Infrastructure.Services.AtprotoBridgeAssertion.Capture(
                provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(), provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<Explore.Application.Features.InstanceOnboarding.Services.ITrustedSetupSettingsAuthority,
            TrustedSetupSettingsAuthority>();
        services.AddScoped<Explore.Application.Features.InstanceOnboarding.Services.IProviderConfigurationSetupAuthority,
            ProviderConfigurationSetupAuthority>();
        services.AddProviderConfigurationMutationAuthority();
        services.AddScoped<Explore.Application.Settings.IOperatorIdentityMutationAuthority,
            OperatorIdentityMutationAuthority>();
        services.AddScoped<Explore.Application.Settings.IResolverConfigurationMutationAuthority,
            ResolverConfigurationMutationAuthority>();
        services.AddStorageConfigurationAuthority();
        services.AddScoped<IHumanTenantMutationPreparation>(provider => new HumanTenantMutationPreparation(
            provider.GetRequiredService<Explore.Application.Contracts.Operations.IHumanCommitScopePreparation>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
            provider.GetRequiredService<Explore.Application.Authentication.IHumanAuthenticationLifetimeObserver>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<CerbosAuthorizationService>(),
            provider.GetRequiredService<IOptions<AuthorizationProviderDeploymentOptions>>(),
            provider.GetRequiredService<IOptions<CerbosSettings>>(),
            () => provider.GetRequiredService<IHumanPrincipalSourceFence>(),
            () => provider.GetRequiredService<IHumanAuthorizationRouteSource>(),
            () => provider.GetRequiredService<IHumanSupportAccessSourceFactory>(),
            () => provider.GetRequiredService<IPolicySourceSetFence>(),
            () => provider.GetRequiredService<IHumanActionCommitFinalizer>(),
            () => provider.GetRequiredService<Explore.Application.Contracts.Persistence.ISerializableAttemptOwner>(),
            () => provider.GetRequiredService<IEventDiscoveryEnrollmentGate>(),
            () => provider.GetRequiredService<IHumanSecuritySourceGate>(),
            provider.GetRequiredService<Explore.Application.Contracts.Operations.IHumanOriginalCredentialCustody>()));
        services.AddScoped<IManagedTenantWorkerCreationPort, ManagedTenantWorkerCreationPort>();
        services.AddScoped<IHumanTenantCreationPort>(provider => new HumanTenantCreationPort(
            provider.GetRequiredService<Explore.Application.Contracts.Operations.IHumanCommitScopePreparation>(),
            provider.GetRequiredService<Explore.Application.Contracts.Operations.IHumanOriginalCredentialCustody>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
            provider.GetRequiredService<Explore.Application.Authentication.IHumanAuthenticationLifetimeObserver>(),
            provider.GetRequiredService<Explore.Application.Contracts.Identity.IMachinePrincipalAccessor>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<CerbosAuthorizationService>(),
            provider.GetRequiredService<IOptions<AuthorizationProviderDeploymentOptions>>(),
            provider.GetRequiredService<IOptions<CerbosSettings>>(),
            provider.GetRequiredService<IOptions<Explore.Application.Management.ManagedControlPlaneOptions>>(),
            () => provider.GetRequiredService<IHumanPrincipalSourceFence>(),
            () => provider.GetRequiredService<IHumanAuthorizationRouteSource>(),
            () => provider.GetRequiredService<IHumanSupportAccessSourceFactory>(),
            () => provider.GetRequiredService<IPolicySourceSetFence>(),
            () => provider.GetRequiredService<IHumanActionCommitFinalizer>(),
            () => provider.GetRequiredService<Explore.Application.Authorization.AuthorizationResourceContextResolver>(),
            () => provider.GetRequiredService<Explore.Application.Contracts.Persistence.ISerializableAttemptOwner>(),
            () => provider.GetRequiredService<IHumanSecuritySourceGate>(),
            () => provider.GetRequiredService<IEventDiscoveryEnrollmentGate>(),
            () => provider.GetRequiredService<ISettingMutationLock>(),
            () => provider.GetRequiredService<IHumanTenantCreationGraphWriter>()));
        services.AddScoped<FallbackAuthorizationService>();
        services.AddScoped<ICerbosConfigResolver, CerbosConfigResolver>();
        services.AddScoped<EventResourceProviderControlPlane>();
        services.AddScoped<IEventResourcePolicyPublicationFence>(sp =>
            sp.GetRequiredService<EventResourceProviderControlPlane>());
        services.AddScoped<IEventResourceProviderSnapshotReader, EventResourceProviderSnapshotReader>();
        services.AddScoped<IEventResourceAuthorizationProvider, EventResourceAuthorizationProvider>();
        services.AddScoped<IEventResourceAuthoritySnapshotReader, EventResourceAuthoritySnapshotReader>();
        services.AddScoped<EventResourceAuthorityOrchestrator>();
        services.AddScoped<IEventResourceCapabilityAuthorizer, EventResourceCapabilityAuthorizer>();
        services.AddScoped<IEventResourceCursorProtector, EventResourceCursorProtector>();
        services.AddSingleton<IEventResourceDestinationProtector, EventResourceDestinationProtector>();
        services.AddScoped<RuntimeAuthorizationProvider>();
        services.AddScoped<IAuthorizationProvider>(sp => sp.GetRequiredService<RuntimeAuthorizationProvider>());
        services.AddScoped<IAuthorizationProviderModeCacheInvalidator>(sp => sp.GetRequiredService<RuntimeAuthorizationProvider>());
        services.AddScoped<IPolicyPackageService, CerbosPolicyPackageService>();

        // Event Strategies
        services.AddScoped<IEventStrategy, IslamicEventStrategy>();
        services.AddScoped<IEventStrategy, TechEventStrategy>();
        services.AddScoped<IStrategyResolver, StrategyResolver>();

        // Analytics providers (runtime-switchable via SystemSetting "analytics.provider")
        // All concrete providers are always registered; RuntimeAnalyticsProvider delegates at runtime.
        // Config resolved per-tenant from cascading settings engine (SystemSetting -> TenantSetting)
        services.AddHttpClient("PostHogClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddScoped<PostHogAnalyticsProvider>();

        services.AddHttpClient("PlausibleClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddScoped<PlausibleAnalyticsProvider>();

        services.AddHttpClient("RybbitClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddScoped<RybbitAnalyticsProvider>();

        services.AddHttpClient("RudderStackClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddScoped<RudderStackAnalyticsProvider>();
        services.AddScoped<NullAnalyticsProvider>();
        services.AddScoped<IAnalyticsConfigResolver, AnalyticsConfigResolver>();
        services.AddScoped<RuntimeAnalyticsProvider>();
        services.AddScoped<IAnalyticsProvider>(sp => sp.GetRequiredService<RuntimeAnalyticsProvider>());
        services.AddScoped<IAnalyticsFeatureFlagProvider>(sp => sp.GetRequiredService<RuntimeAnalyticsProvider>());

        // AI provider foundation. Strategy pattern dispatches to concrete adapters without if/else bloat.
        services.AddOptions<AiProviderSettings>()
            .Bind(configuration.GetSection(AiProviderSettings.SectionName));
        services.AddOptions<AiResponseLimits>()
            .Bind(configuration.GetSection(AiResponseLimits.SectionName))
            .Validate(limits => limits.IsValid, "AI response limits must be positive and within the supported ceilings.")
            .ValidateOnStart();
        var aiProviderSettingsValidator = new AiProviderSettingsValidator(environment);
        services.AddSingleton(aiProviderSettingsValidator);
        services.AddSingleton<IValidateOptions<AiProviderSettings>>(aiProviderSettingsValidator);
        services.AddScoped<AiProviderConfigurationResolver>();
        services.AddScoped<IAiProviderCapabilityResolver>(sp => sp.GetRequiredService<AiProviderConfigurationResolver>());
        services.AddScoped<IAiModelDiscoveryGateway, AiModelDiscoveryGateway>();
        services.AddScoped<AiProviderHealthReporter>();
        if (aiProviderSettingsValidator.FakeProviderAllowed)
        {
            services.AddScoped<FakeAiChatProvider>();
        }
        RegisterAiHttpClients(services, OpenAiResponsesChatProvider.HttpClientName);
        services.AddScoped<OpenAiResponsesChatProvider>();
        RegisterAiHttpClients(services, OpenAiCompatibleChatProvider.HttpClientName);
        services.AddScoped<OpenAiCompatibleChatProvider>();
        RegisterAiHttpClients(services, AnthropicCompatibleChatProvider.HttpClientName);
        services.AddScoped<AnthropicCompatibleChatProvider>();
        RegisterAiHttpClients(services, AnthropicChatProvider.HttpClientName);
        RegisterAiHttpClients(services, MicrosoftExtensionsAiChatProvider.HttpClientName);
        services.AddScoped<AnthropicChatProvider>();
        if (IsSdkBackedAiProvider(configuration))
        {
            services.AddScoped<MicrosoftExtensionsAiChatProvider>();
        }

        if (aiProviderSettingsValidator.FakeProviderAllowed)
        {
            services.AddScoped<IAiProviderStrategy, FakeAiProviderStrategy>();
        }
        services.AddScoped<IAiProviderStrategy, OpenAiResponsesProviderStrategy>();
        services.AddScoped<IAiProviderStrategy, OpenAiCompatibleProviderStrategy>();
        services.AddScoped<IAiProviderStrategy, AnthropicProviderStrategy>();
        services.AddScoped<IAiProviderStrategy, AnthropicCompatibleProviderStrategy>();
        if (IsSdkBackedAiProvider(configuration))
        {
            services.AddScoped<IAiProviderStrategy, MicrosoftExtensionsProviderStrategy>();
        }
        services.AddScoped<IAiProviderStrategyResolver, AiProviderStrategyResolver>();

        services.AddScoped<RuntimeAiChatProvider>();
        services.AddScoped<IAiChatProvider>(sp => sp.GetRequiredService<RuntimeAiChatProvider>());
        services.AddScoped<IAiModelCatalog>(sp => sp.GetRequiredService<RuntimeAiChatProvider>());
        services.AddOptions<AiRetentionCleanupSettings>()
            .Bind(configuration.GetSection(AiRetentionCleanupSettings.SectionName));
        services.AddSingleton<IValidateOptions<AiRetentionCleanupSettings>, AiRetentionCleanupSettingsValidator>();
        services.AddSingleton<IAiRetentionCleanupService, AiRetentionCleanupService>();

        // Translation Management System providers (runtime-switchable via GovernanceSettings "localization.tms_provider")
        // All concrete providers are always registered; RuntimeTranslationProvider delegates at runtime.
        // None → OfflineTranslationProvider (bundled .json files), Tolgee → TolgeeTranslationProvider, Weblate → WeblateTranslationProvider
        services.AddTransient<TmsResponseBoundaryHandler>();
        services.AddHttpClient("TolgeeClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        })
        .AddResilienceHandler("tolgee-pipeline", builder => TmsResiliencePipelineConfigurator.Configure(builder,
            async args =>
            {
                if (args.Outcome.Result is { } response)
                {
                    var delay = await TolgeeRetryAfterReader.ReadDelayAsync(response, args.Context.CancellationToken);
                    if (delay is not null) return delay.Value;
                }
                return null;
            }));
        services.AddHttpClient("TolgeeClient").AddHttpMessageHandler<TmsResponseBoundaryHandler>();
        services.AddScoped<TolgeeTranslationProvider>();

        services.AddHttpClient("WeblateClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        })
        .AddResilienceHandler("weblate-pipeline", builder => TmsResiliencePipelineConfigurator.Configure(builder,
            args =>
            {
                if (args.Outcome.Result is { } response)
                {
                    var delay = WeblateRateLimitReader.ReadDelay(response);
                    if (delay is not null) return ValueTask.FromResult<TimeSpan?>(delay.Value);
                }
                return ValueTask.FromResult<TimeSpan?>(null);
            }));
        services.AddHttpClient("WeblateClient").AddHttpMessageHandler<TmsResponseBoundaryHandler>();
        services.AddScoped<WeblateTranslationProvider>();
        services.AddSingleton<OfflineTranslationProvider>();
        services.AddSingleton<IStaticTranslationBundleReader>(sp => sp.GetRequiredService<OfflineTranslationProvider>());
        services.AddScoped<NullTranslationProvider>();
        services.AddScoped<ITranslationConfigResolver, TranslationConfigResolver>();
        services.AddScoped<RuntimeTranslationProvider>();
        services.AddScoped<ITranslationManagementProvider>(sp => sp.GetRequiredService<RuntimeTranslationProvider>());
        services.AddScoped<TranslationResolver>();
        services.AddScoped<ITranslationResolver>(sp => sp.GetRequiredService<TranslationResolver>());
        services.AddScoped<IBundleFileWriter, BundleFileWriter>();

        services.AddSingleton<IEmailDispatchTransport, RabbitMqEmailDispatchTransport>();
        services.AddScoped<EmailDispatchRabbitMqPointerPublisher>();

        services.AddOptions<NotificationFanoutProcessorSettings>()
            .Bind(configuration.GetSection(NotificationFanoutProcessorSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<NotificationFanoutProcessorSettings>,
            NotificationFanoutProcessorSettingsValidator>();

        services.AddOptions<WebPushSettings>()
            .Bind(configuration.GetSection(WebPushSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<WebPushSettings>, WebPushSettingsValidator>();
        services.AddSingleton<IWebPushConfigurationProvider, WebPushConfigurationProvider>();
        services.AddSingleton<WebPushEndpointSafetyPolicy>();
        services.AddSingleton<WebPushDispatchDrainService>();
        if (registerBackgroundWorkers)
            services.AddHostedService<WebPushDispatchProcessor>();
        services.AddHttpClient<IWebPushNotificationSender, WebPushNotificationSender>((sp, client) =>
        {
            var webPushSettings = sp.GetRequiredService<IOptions<WebPushSettings>>().Value;
            client.Timeout = TimeSpan.FromSeconds(webPushSettings.RequestTimeoutSeconds);
        })
        .ConfigurePrimaryHttpMessageHandler(sp =>
        {
            var safetyPolicy = sp.GetRequiredService<WebPushEndpointSafetyPolicy>();
            return new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectCallback = (context, cancellationToken) =>
                    WebPushSafeConnector.ConnectAsync(safetyPolicy, context.DnsEndPoint, cancellationToken)
            };
        });

        // Generic Outbox Processor settings and dispatcher
        services.Configure<OutboxProcessorSettings>(configuration.GetSection(OutboxProcessorSettings.SectionName));
        services.AddScoped<EventDiscoveryIdentityCorrectionDispatcher>();
        services.AddScoped<LocationPrivacyCorrectionDispatcher>();
        services.AddScoped<PrivacyErasureCacheInvalidationDispatcher>();
        services.AddScoped<IModerationEffectDispatcher, ModerationEffectOutboxDispatcher>();
        services.AddScoped<IOutboxMessageDispatcher, CompositeOutboxMessageDispatcher>();
        services.AddOptions<EmailDispatchProcessorSettings>()
            .Bind(configuration.GetSection(EmailDispatchProcessorSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailDispatchProcessorSettings>, EmailDispatchProcessorSettingsValidator>();
        services.AddOptions<EmailDispatchRetentionSettings>()
            .Bind(configuration.GetSection(EmailDispatchRetentionSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailDispatchRetentionSettings>, EmailDispatchRetentionSettingsValidator>();
        services.AddScoped<IEmailDispatchRetentionCleanupService, EmailDispatchRetentionCleanupService>();
        services.AddOptions<EmailDispatchRabbitMqSettings>()
            .Bind(configuration.GetSection(EmailDispatchRabbitMqSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailDispatchRabbitMqSettings>, EmailDispatchRabbitMqSettingsValidator>();
        services.AddOptions<IntegrationSyncProcessorSettings>()
            .Bind(configuration.GetSection(IntegrationSyncProcessorSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<IntegrationSyncProcessorSettings>, IntegrationSyncProcessorSettingsValidator>();
        services.AddSingleton<IIntegrationSyncDrainService, IntegrationSyncDrainService>();
        services.AddHttpClient(ListmonkSyncService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<ListmonkSyncService>();
        services.AddScoped<IListmonkConnectionTester, ListmonkConnectionTester>();
        services.AddOptions<IdempotencyCleanupSettings>()
            .Bind(configuration.GetSection(IdempotencyCleanupSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<IdempotencyCleanupSettings>, IdempotencyCleanupSettingsValidator>();
        services.AddScoped<IIdempotencyCleanupService, IdempotencyCleanupService>();
        services.AddOptions<StorageReconciliationSettings>()
            .Bind(configuration.GetSection(StorageReconciliationSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<StorageReconciliationSettings>, StorageReconciliationSettingsValidator>();
        services.AddScoped<IStorageReconciliationService, StorageReconciliationService>();

        // PDS Synchronization services

        // Feature flag service: wraps OpenFeature IFeatureClient for Application layer consumption
        services.AddScoped<IFeatureFlagService, OpenFeatureFlagService>();

        // Deployment mode configuration (single-tenant vs multi-tenant)
        services.Configure<DeploymentSettings>(configuration.GetSection(DeploymentSettings.SectionName));

        // Deployment mode provider: singleton that resolves mode from config → cache → DB.
        // Uses IOptionsMonitor for live config reload and IServiceScopeFactory for scoped DB access.
        services.AddSingleton<IDeploymentModeProvider, DeploymentModeProvider>();

        // Setup secret provider: singleton that manages the bootstrap setup secret lifecycle.
        // Must be singleton because the secret is resolved once at startup and locked after onboarding completion.
        services.AddSingleton<ISetupSecretProvider, SetupSecretProvider>();

        return services;
    }

    private static bool IsSdkBackedAiProvider(IConfiguration configuration)
    {
        var providerValue = configuration[$"{AiProviderSettings.SectionName}:Provider"];
        if (!int.TryParse(providerValue, out var providerId))
            return false;
        return providerId == AiProviderSettings.ProviderAzureOpenAi;
    }

    private static void RegisterAiHttpClients(IServiceCollection services, string name)
    {
        services.AddHttpClient(name, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(sp =>
            {
                var transport = AiTransportAuthority.CreateHandler(new AiProviderSettings(), instanceScope: false);
                return name == MicrosoftExtensionsAiChatProvider.HttpClientName
                    ? new AiResponseBudgetHandler(sp.GetRequiredService<IOptions<AiResponseLimits>>().Value) { InnerHandler = transport }
                    : transport;
            });
        services.AddHttpClient(name + AiTransportAuthority.InstanceClientSuffix,
                client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(sp =>
            {
                var transport = AiTransportAuthority.CreateHandler(
                    sp.GetRequiredService<IOptions<AiProviderSettings>>().Value, instanceScope: true);
                return name == MicrosoftExtensionsAiChatProvider.HttpClientName
                    ? new AiResponseBudgetHandler(sp.GetRequiredService<IOptions<AiResponseLimits>>().Value) { InnerHandler = transport }
                    : transport;
            });
    }

    internal static IChatClient CreateSdkBackedChatClient(AiProviderSettings settings, string apiKey, HttpClient httpClient)
    {
        if (settings.Provider == AiProviderSettings.ProviderAzureOpenAi)
        {
            var endpoint = new Uri(settings.EndpointUrl.Trim(), UriKind.Absolute);
            var clientOptions = new AzureOpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(httpClient)
            };
            var client = settings.AzureCredentialMode.Equals(
                AiProviderSettings.AzureCredentialModeDefaultAzureCredential,
                StringComparison.OrdinalIgnoreCase)
                    ? new AzureOpenAIClient(endpoint, CreateDefaultAzureCredential(settings), clientOptions)
                    : new AzureOpenAIClient(endpoint, new ApiKeyCredential(apiKey), clientOptions);

            return client
                .GetChatClient(settings.ModelId.Trim())
                .AsIChatClient();
        }

        throw new InvalidOperationException("Configured AI provider is not SDK-backed.");
    }

    private static DefaultAzureCredential CreateDefaultAzureCredential(AiProviderSettings settings)
    {
        return new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            TenantId = string.IsNullOrWhiteSpace(settings.AzureTenantId) ? null : settings.AzureTenantId.Trim(),
            // Instance cloud identity never creates an exception for metadata traffic.
            ExcludeManagedIdentityCredential = true,
            Transport = new Azure.Core.Pipeline.HttpClientTransport(AzureIdentityHttpClient)
        });
    }
}
