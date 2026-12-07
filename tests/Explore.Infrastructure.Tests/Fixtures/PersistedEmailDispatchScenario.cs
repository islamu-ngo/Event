using System.Text.Json;
using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Notifications;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Models;
using Explore.Application.Notifications;
using Explore.Application.Telemetry;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Infrastructure.Mail;
using Explore.Infrastructure.Mail.Unsubscribe;
using Explore.Infrastructure.Services;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Explore.Infrastructure.Tests.Fixtures;

internal sealed class PersistedEmailDispatchScenario(MailpitContainerFixture mailpit)
{
    internal static ServiceProvider CreateServiceProvider(DispatchDatabase database, IEmailService transport,
        string consumerId = "mailpit-drain-test", Action<Task<EmailDispatchSingleDrainResult>>? observeNativeTask = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddSingleton<BusinessMetrics>();
        services.AddHttpContextAccessor();
        services.AddSingleton<IConfiguration>(database.Database.Configuration);
        services.AddSingleton<TimeProvider>(database.Database.Time);
        if (database.Interceptor is { } interceptor)
            services.AddSingleton<IDbContextOptionsConfiguration<ExploreDbContext>>(
                new InterceptorConfiguration(interceptor));
        services.ConfigurePersistenceServices(database.Database.Configuration, skipLookupCacheInitializer: true);
        services.AddScoped<ITenantContextAccessor, TenantContextAccessor>();
        services.AddSingleton<NotificationDeliveryPolicyResolver>();
        services.AddScoped<INotificationPreferenceResolver, NotificationPreferenceResolver>();
        services.AddScoped<IEmailDispatchEligibilityEvaluator, EmailDispatchEligibilityEvaluator>();
        services.RemoveAll<ISystemSettingRepository>();
        services.AddScoped<ISystemSettingRepository>(provider => SystemSettingRepository.CreateReadOnly(
            provider.GetRequiredService<ExploreDbContext>(), provider.GetRequiredService<ISettingMutationLock>()));
        services.AddSingleton<IEmailService>(transport);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton<IEmailUnsubscribeTokenService, EmailUnsubscribeTokenService>();
        services.AddSingleton(Options.Create(new EmailDispatchProcessorSettings
        {
            BatchSize = 10,
            ConsumerId = consumerId
        }));
        services.AddSingleton<EmailDispatchDrainService>();
        services.AddSingleton<IEmailDispatchDrainService>(provider => observeNativeTask is null
            ? provider.GetRequiredService<EmailDispatchDrainService>()
            : new ObservedNativeDrain(provider.GetRequiredService<EmailDispatchDrainService>(), observeNativeTask));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    internal async Task<DispatchDatabase> CreateDatabaseAsync(
        TestDatabaseTemplate template, string subject, string body, IInterceptor? interceptor = null)
    {
        DispatchDatabase database = await DispatchDatabase.CreateAsync(template, interceptor);
        try
        {
            await using var context = await database.CreateGlobalContextAsync();
            var unitOfWork = new EfCoreUnitOfWork(context);
            var mutationLock = new RelationalSettingMutationLock(context, unitOfWork);
            var settings = await new InternalEmailDeliverySettingsWriter(context, mutationLock, unitOfWork)
                .ApplyInternalAsync(
                    [new(null, GovernanceSettingKeys.Email.DeliveryEnabled, EmailDeliverySettingMutationKind.SetValue, "true"),
                     new(null, GovernanceSettingKeys.Email.SmtpHost, EmailDeliverySettingMutationKind.SetValue, JsonSerializer.Serialize(mailpit.SmtpHost)),
                     new(null, GovernanceSettingKeys.Email.SmtpPort, EmailDeliverySettingMutationKind.SetValue, mailpit.SmtpPort.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                     new(null, GovernanceSettingKeys.Email.FromAddress, EmailDeliverySettingMutationKind.SetValue, "\"noreply@example.test\""),
                     new(null, GovernanceSettingKeys.Email.SmtpSecurity, EmailDeliverySettingMutationKind.SetValue, "\"None\"")],
                    actorUserId: null);
            await Assert.That(settings.Status).IsEqualTo(EmailDeliverySettingsWriteStatus.Applied);
            await database.SeedAsync(context, subject, body);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    internal static async Task AssertSentStateAsync(DispatchDatabase database)
    {
        await using var context = await database.CreateTenantContextAsync(database.TenantId);
        var dispatch = await context.EmailDispatchOutbox.AsNoTracking().SingleAsync();
        await Assert.That(dispatch.Status).IsEqualTo(EmailDispatchStatus.Sent);
        await Assert.That(dispatch.SentAt).IsNotNull();
        await Assert.That(dispatch.ProviderMessageId).IsNull();
        await Assert.That(dispatch.ProcessingLeaseToken).IsNull();
        await Assert.That(dispatch.ProcessingStartedAt).IsNull();
        await Assert.That(dispatch.AttemptCount).IsEqualTo(1);
        var attempt = await context.EmailDispatchAttempts.AsNoTracking().SingleAsync();
        await Assert.That(attempt.EmailDispatchOutboxId).IsEqualTo(dispatch.Id);
        await Assert.That(attempt.Outcome).IsEqualTo(EmailDispatchAttemptOutcome.Succeeded);
        await Assert.That(attempt.ProviderMessageId).IsNull();
        var receipt = await context.EmailDispatchReceipts.AsNoTracking().SingleAsync();
        await Assert.That(receipt.EmailDispatchOutboxId).IsEqualTo(dispatch.Id);
        await Assert.That(receipt.Status).IsEqualTo(EmailDispatchReceiptStatus.Completed);
        await Assert.That(receipt.ProviderMessageId).IsNull();
        var delivery = await context.NotificationDeliveries.AsNoTracking().SingleAsync();
        await Assert.That(delivery.EmailDispatchOutboxId).IsEqualTo(dispatch.Id);
        await Assert.That(delivery.StatusId).IsEqualTo((int)NotificationDeliveryStatusEnum.Delivered);
    }

    private sealed class InterceptorConfiguration(IInterceptor interceptor)
        : IDbContextOptionsConfiguration<ExploreDbContext>
    {
        public void Configure(IServiceProvider serviceProvider, DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.AddInterceptors(interceptor);
    }

    // Return the original native tasks so teardown can await its real scope disposal.
    private sealed class ObservedNativeDrain(EmailDispatchDrainService native,
        Action<Task<EmailDispatchSingleDrainResult>> observe) : IEmailDispatchDrainService
    {
        public Task<EmailDispatchDrainResult> ProcessBatchAsync(CancellationToken cancellationToken) =>
            native.ProcessBatchAsync(cancellationToken);

        public Task<EmailDispatchRecoveryResult> RecoverStaleProcessingAsync(CancellationToken cancellationToken) =>
            native.RecoverStaleProcessingAsync(cancellationToken);

        public Task<EmailDispatchSingleDrainResult> ProcessSingleAsync(Guid tenantId, Guid publishEventId,
            string consumerId, CancellationToken cancellationToken)
        {
            var task = native.ProcessSingleAsync(tenantId, publishEventId, consumerId, cancellationToken);
            observe(task);
            return task;
        }
    }

    internal sealed class DispatchDatabase : IAsyncDisposable
    {
        private DispatchDatabase(TestDatabase database, IInterceptor? interceptor)
        {
            Database = database;
            Interceptor = interceptor;
        }

        internal TestDatabase Database { get; }
        internal IInterceptor? Interceptor { get; }
        public Guid TenantId { get; } = Guid.CreateVersion7();
        public Guid PublishEventId { get; } = Guid.CreateVersion7();

        internal static async Task<DispatchDatabase> CreateAsync(
            TestDatabaseTemplate template, IInterceptor? interceptor = null)
        {
            TestDatabase database = await template.CloneAsync();
            return new DispatchDatabase(database, interceptor);
        }

        public Task<ExploreDbContext> CreateGlobalContextAsync(CancellationToken cancellationToken = default) =>
            Database.CreateGlobalContextAsync(cancellationToken);

        public Task<ExploreDbContext> CreateTenantContextAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Database.CreateTenantContextAsync(tenantId, cancellationToken);

        public async Task SeedAsync(ExploreDbContext context, string subject, string body)
        {
            DateTime now = Database.Time.GetUtcNow().UtcDateTime;
            Tenant tenant = await new TenantBuilder()
                .WithId(TenantId)
                .WithFullName("Mailpit dispatch tenant")
                .SaveAsync(Database);
            User user = await new UserBuilder()
                .WithEmail("attendee@example.test")
                .WithName("Mailpit", "Recipient")
                .SaveAsync(Database);
            await context.Users.Where(row => row.Id == user.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.EmailVerified, true));
            var membership = new TenantUser
            {
                Id = Guid.CreateVersion7(),
                TenantId = TenantId,
                Tenant = null!,
                UserId = user.Id,
                User = null!,
                StatusId = (int)TenantUserStatusEnum.Active,
                JoinedAt = now,
                CreatedAt = now
            };
            var intent = new NotificationIntent
            {
                Id = Guid.CreateVersion7(),
                TenantId = TenantId,
                CategoryId = (int)NotificationCategoryEnum.RegistrationLifecycle,
                OwnershipTypeId = (int)NotificationOwnershipTypeEnum.IslamuEvent,
                RecipientKindId = (int)NotificationRecipientKindEnum.User,
                StatusId = (int)NotificationIntentStatusEnum.DispatchQueued,
                TemplateKey = "registration.confirmed",
                DeduplicationKey = $"mailpit-dispatch:{Guid.CreateVersion7():N}",
                RecipientUserId = user.Id,
                RecipientTenantUser = membership,
                CreatedAt = now
            };
            var dispatch = new EmailDispatchOutbox
            {
                Id = Guid.CreateVersion7(),
                TenantId = TenantId,
                PublishEventId = PublishEventId,
                Kind = EmailDispatchKind.RegistrationConfirmation,
                SourceType = "notification_intent",
                SourceId = intent.Id,
                NotificationIntentId = intent.Id,
                NotificationIntent = intent,
                RecipientUserId = user.Id,
                RecipientTenantUser = membership,
                RecipientAddressSource = RecipientAddressSource.TenantUserVerifiedEmail,
                RecipientEmail = user.Email,
                Subject = subject,
                PlainTextBody = body,
                HtmlBody = $"<p>{body}</p>",
                Status = EmailDispatchStatus.Pending,
                MaxAttempts = 5,
                CorrelationId = $"corr-{Guid.CreateVersion7():N}",
                CreatedAt = now,
                UpdatedAt = now
            };
            intent.Deliveries.Add(new NotificationDelivery
            {
                Id = Guid.CreateVersion7(),
                TenantId = TenantId,
                NotificationIntentId = intent.Id,
                NotificationIntent = intent,
                ChannelId = (int)NotificationPreferenceChannelEnum.Email,
                DeliveryPolicyId = (int)NotificationDeliveryPolicyEnum.RegistrationStatusOptional,
                PolicyVersion = 1,
                PreferenceCategoryCode = NotificationPreferenceCategoryCodes.RegistrationStatus,
                RecipientAddressSource = RecipientAddressSource.TenantUserVerifiedEmail,
                DisclosureLevel = "standard",
                TemplateKey = intent.TemplateKey,
                TemplateVersion = 1,
                EmailDispatchOutboxId = dispatch.Id,
                EmailDispatchOutbox = dispatch,
                StatusId = (int)NotificationDeliveryStatusEnum.Queued,
                QueuedAt = now,
                CreatedAt = now
            });
            var binding = new UserExternalLogin
            {
                Id = Guid.CreateVersion7(),
                UserId = user.Id,
                User = null!,
                AuthenticationProviderId = (int)AuthenticationProviderKind.Keycloak,
                AuthenticationProvider = null!,
                ProviderKey = Explore.Application.Authentication.PlatformIdentityPrincipalExtensions
                    .CreateOidcAccountKey("https://identity.example.test", Guid.CreateVersion7().ToString("N")).Value,
                CreatedAt = now
            };
            var claim = UserIdentityEmailClaim.Create(user.Id, user.Email!);
            context.AddRange(membership, intent, binding, claim,
                UserIdentityEmailEvidence.Create(user.Id, claim.Id, binding.Id, now),
                new NotificationChannelPreference
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = TenantId,
                    Tenant = null!,
                    ScopeId = (int)ConfigurationScopeEnum.User,
                    Scope = null!,
                    UserId = user.Id,
                    User = null!,
                    CategoryId = (int)NotificationPreferenceCategoryEnum.RegistrationStatus,
                    Category = null!,
                    ChannelId = (int)NotificationPreferenceChannelEnum.Email,
                    Channel = null!,
                    IsEnabled = true,
                    CreatedAt = now
                });
            await context.SaveChangesAsync();
            _ = tenant;
        }

        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }
}
