using Event.Api.IntegrationTests.Fixtures;
using Explore.API.Scheduling;
using Explore.Application.Contracts.Services;
using Explore.Application.Features.OrganizerPaymentConnections;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Quartz;

namespace Event.Api.IntegrationTests.Features;

[NotInParallel]
public sealed class OrganizerPaymentReadinessReconciliationWorkerTests
{
    [Test]
    public async Task ApiHost_DoesNotStartTheSchedulerInTesting()
    {
        await using var factory = new AuthenticatedWebApplicationFactory();

        var schedulerHostTypes = factory.Services.GetServices<IHostedService>()
            .Select(service => service.GetType())
            .Where(type => type.Namespace?.StartsWith("Quartz", StringComparison.Ordinal) == true)
            .ToArray();

        await Assert.That(schedulerHostTypes).IsEmpty();
    }

    [Test]
    public async Task JobPass_RequestsReadinessOnceAndPersistsReadyConnection()
    {
        await using var host = new ReadinessHost { SeedActiveDefaultTenant = true };
        await using var scope = host.Services.CreateAsyncScope();
        Guid organizer = Guid.CreateVersion7();
        Guid id = Guid.CreateVersion7();
        const string account = "acct_worker";
        await using (var seed = host.CreateMigratorContext())
        {
            await TicketingHttpSeed.AddOrganizerAsync(seed, PlatformDefaults.DefaultTenantId, Guid.CreateVersion7(), organizer);
            seed.OrganizerPaymentProviderConnections.Add(OrganizerPaymentProviderConnection.Create(
                id, PlatformDefaults.DefaultTenantId, organizer, "stripe", "platform-main", account, host.Now.AddMinutes(-30)));
            await seed.SaveChangesAsync();
        }

        var job = ActivatorUtilities.CreateInstance<OrganizerPaymentReadinessReconciliationJob>(scope.ServiceProvider);
        await job.Execute(Substitute.For<IJobExecutionContext>());

        await Assert.That(host.RequestedAccounts.Count).IsEqualTo(1);
        await Assert.That(host.RequestedAccounts.Single()).IsEqualTo(account);
        await using var observer = host.CreateMigratorContext();
        var persisted = await observer.OrganizerPaymentProviderConnections.AsNoTracking().SingleAsync(connection => connection.Id == id);
        await Assert.That(persisted.StatusId).IsEqualTo((int)OrganizerPaymentProviderConnectionStatusEnum.Ready);
        await Assert.That(persisted.LastReadinessEvidenceRevision).IsEqualTo("worker-readiness");
    }

    private sealed class ReadinessHost : AuthenticatedWebApplicationFactory
    {
        private readonly OrganizerReadinessTestClock _clock = new();
        public DateTime Now => _clock.GetUtcNow().UtcDateTime;
        public List<string> RequestedAccounts { get; } = [];

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                var provider = Substitute.For<IOrganizerPaymentOnboardingProvider>();
                provider.GetReadinessAsync(Arg.Any<OrganizerPaymentProviderReadinessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
                {
                    RequestedAccounts.Add(call.Arg<OrganizerPaymentProviderReadinessRequest>().ExternalAccountId);
                    return OrganizerPaymentProviderReadinessResult.Retrieved(new OrganizerPaymentProviderReadiness(
                        true, OrganizerPaymentProviderCapabilityState.Active, OrganizerPaymentProviderCapabilityState.Active,
                        OrganizerPaymentProviderRequirementsState.Satisfied, [], [], [], null, "BE", ["EUR"], Now, "worker-readiness"));
                });
                services.RemoveAll<IOrganizerPaymentOnboardingProvider>();
                services.AddSingleton(provider);
                _clock.RegisterForReconciliation(services);
            });
        }
    }
}

internal sealed class OrganizerReadinessTestClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 8, 14, 12, 0, 0, TimeSpan.Zero);

    public void RegisterForReconciliation(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Scoped<OrganizerPaymentReadinessReconciliationService>(provider =>
            ActivatorUtilities.CreateInstance<OrganizerPaymentReadinessReconciliationService>(provider, this)));
    }
}
