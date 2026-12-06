using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Database.ProviderPrimitives;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Event.Testing;

internal static class TestContextOwnerRegistration
{
    public static IServiceCollection AddTestContextOwners(this IServiceCollection services)
    {
        services.AddSingleton<TestContextOwners>();
        foreach (Type factory in new[]
        {
            typeof(IGlobalExploreDbContextFactory), typeof(ITenantExploreDbContextFactory),
            typeof(IPdsSettlementDbContextFactory), typeof(IPdsSyncQueueAdmissionDbContextFactory),
            typeof(IEmailDispatchAdmissionDbContextFactory), typeof(IAtprotoMaterializationDbContextFactory),
            typeof(INotificationFanoutAdmissionDbContextFactory), typeof(INotificationOutboxAdmissionDbContextFactory),
            typeof(IGenericOutboxAdmissionDbContextFactory), typeof(IWebPushDispatchAdmissionDbContextFactory),
            typeof(IWebhookLocalDeliveryAdmissionDbContextFactory), typeof(IPaymentReconciliationAdmissionDbContextFactory),
            typeof(IMixedSettingsDbContextFactory)
        })
            services.Replace(ServiceDescriptor.Singleton(factory,
                sp => sp.GetRequiredService<TestContextOwners>()));
        // SQLite and in-memory hosts open readiness work through the fixture's exact-tenant factory.
        // Keep any purpose-credentialed registration supplied by real database composition.
        services.TryAddScoped<IOrganizerReadinessScopes>(sp => new OrganizerReadinessScopes(
            new PrimaryDatabaseConnectionOptions
            {
                Provider = PrimaryDatabaseProvider.Sqlite,
                Role = PrimaryDatabaseRole.Global
            },
            sp.GetRequiredService<ITenantExploreDbContextFactory>()));
        services.AddPolicyMutationExecutionScopes();
        services.AddCheckoutDispatchPersistence();
        services.AddScoped(sp =>
        {
            if (sp.GetRequiredService<ExploreDbContextExecutionLease>().Context is { } selected)
                return selected;
            var factory = sp.GetRequiredService<IDbContextFactory<ExploreDbContext>>();
            var context = factory.CreateDbContext();

            context.ClearTenantFilterBypass();
            context.TenantContext = sp.GetService<ITenantContext>();
            context.CurrentUserService = sp.GetService<ICurrentUserService>();
            context.BindTenantLease();

            return context;
        });

        return services;
    }

    private sealed class TestContextOwners(IDbContextFactory<ExploreDbContext> factory)
        : IGlobalExploreDbContextFactory, ITenantExploreDbContextFactory, IMixedSettingsDbContextFactory,
            IPdsSettlementDbContextFactory, IPdsSyncQueueAdmissionDbContextFactory,
            IEmailDispatchAdmissionDbContextFactory, IAtprotoMaterializationDbContextFactory,
            INotificationFanoutAdmissionDbContextFactory, INotificationOutboxAdmissionDbContextFactory,
            IGenericOutboxAdmissionDbContextFactory, IWebPushDispatchAdmissionDbContextFactory,
            IWebhookLocalDeliveryAdmissionDbContextFactory, IPaymentReconciliationAdmissionDbContextFactory
    {
        public Task<ExploreDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            CreateAsync(null, cancellationToken);

        public Task<ExploreDbContext> CreateDbContextAsync(Guid tenantId, CancellationToken cancellationToken = default)
        {
            if (tenantId == Guid.Empty)
                throw new ArgumentException("An exact tenant is required.", nameof(tenantId));
            return CreateAsync(tenantId, cancellationToken);
        }

        public async Task<ExploreDbContext> CreateMixedSettingsAsync(Guid? tenantId, CancellationToken cancellationToken)
        {
            if (tenantId == Guid.Empty)
                throw new ArgumentException("An exact tenant is required.", nameof(tenantId));
            var context = await CreateAsync(tenantId, cancellationToken);
            try
            {
                if (!context.Database.IsNpgsql() && !context.Database.IsSqlite())
                    throw new NotSupportedException("mixed_settings_native_provider_not_supported");
                await context.Database.OpenConnectionAsync(cancellationToken);
                return context;
            }
            catch
            {
                await context.DisposeAsync();
                throw;
            }
        }

        private async Task<ExploreDbContext> CreateAsync(Guid? tenantId, CancellationToken cancellationToken)
        {
            var context = await factory.CreateDbContextAsync(cancellationToken);
            context.ClearTenantFilterBypass();
            context.TenantContext = tenantId is { } tenant ? new TestTenantContext(tenant) : null;
            context.CurrentUserService = null;
            context.BindTenantLease();
            return context;
        }
    }
}

internal sealed record TestTenantContext(Guid TenantId) : ITenantContext;
