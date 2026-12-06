using System.Net;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Configuration;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Event.Api.IntegrationTests.Features;

[NotInParallel]
public sealed partial class OrganizerOnboardingRolloutTests
{
    [Test]
    public async Task SavedStartStopsIssuingLinksButStatusAndNavigationSurvive()
    {
        await using var factory = new RolloutHost { SeedActiveDefaultTenant = true, AuthorizationProviderOverride = new StubAuthorizationProvider() };
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://integration.test"), AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(TestAuthHandler.AuthHeaderName, TestAuthHandler.CreateAuthHeaderValue(factory.User));
        string status = $"/api/events/{factory.EventId:D}/ticketing/payment-connection";
        string savedPost = status + "/onboarding";
        var config = factory.Services.GetRequiredService<IConfiguration>();
        foreach (bool on in new[] { false, true, false })
        {
            config[FeatureFlagPilotManifest.ConfigurationKey] = on
                ? """{"key":"payments-organizer-connections","revision":"internal","enabled":true,"basisPoints":10000}"""
                : null;
            using var snapshot = await client.GetAsync(status);
            await Assert.That(snapshot.StatusCode).IsEqualTo(HttpStatusCode.OK);
            using var body = await JsonDocument.ParseAsync(await snapshot.Content.ReadAsStreamAsync());
            await Assert.That(body.RootElement.GetProperty("connection").ValueKind).IsEqualTo(JsonValueKind.Object);
            await Assert.That(body.RootElement.GetProperty("_links").TryGetProperty("start-onboarding", out _)).IsEqualTo(on);
            int before = factory.Issued.Count;
            using var result = await client.PostAsync(savedPost, null);
            await Assert.That(result.StatusCode).IsEqualTo(on ? HttpStatusCode.OK : HttpStatusCode.NotFound);
            await Assert.That(factory.Issued.Count - before).IsEqualTo(on ? 1 : 0);
            if (!on) await Assert.That(await result.Content.ReadAsStringAsync()).DoesNotContain("onboardingUrl");
        }
        await Assert.That(factory.Issued.Single()).IsEqualTo("acct_pilot");
        foreach (var suffix in new[] { "/return", "/refresh" })
        {
            using var navigation = await client.GetAsync(savedPost + suffix);
            await Assert.That(navigation.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        }
    }

    [Test]
    public async Task ActualCatalogAndConnectionQueriesIntersectOneCohortWithTenantAndInstancePolicy()
    {
        Guid paid = PlatformDefaults.DefaultTenantId, free = Guid.CreateVersion7();
        string sameImage = JsonSerializer.Serialize(new { key = FeatureFlagCatalog.OrganizerOnboarding, revision = "matrix", enabled = true, allow = new[] { paid, free } });
        foreach (var tenant in new[] { paid, free })
        {
            await using var host = new RolloutHost { Tenant = tenant, TenantEnabled = tenant == paid, SeedActiveDefaultTenant = true, AuthorizationProviderOverride = new StubAuthorizationProvider() };
            host.AdditionalConfiguration["Deployment:DefaultTenantId"] = tenant.ToString("D");
            host.AdditionalConfiguration[FeatureFlagPilotManifest.ConfigurationKey] = sameImage;
            using var client = host.CreateClient();
            if (tenant != PlatformDefaults.DefaultTenantId)
            {
                await using var seed = host.CreateMigratorContext();
                if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(seed.Tenants, t => t.Id == tenant))
                {
                    seed.Tenants.Add(new Tenant { Id = tenant, FullName = "Free pilot tenant", Slug = "pilot-free", TenantStatusId = 2, TenantStatus = null! });
                    await seed.SaveChangesAsync();
                }
            }
            client.DefaultRequestHeaders.Add(TestAuthHandler.AuthHeaderName, TestAuthHandler.CreateAuthHeaderValue(host.User));
            var catalog = $"/api/events/{host.EventId:D}/ticketing";
            foreach (var mode in new[] { "enabled", "ceiling", "evaluation-error" })
            {
                host.InstanceEnabled = mode != "ceiling";
                host.EvaluatorFault = mode == "evaluation-error";
                bool expect = tenant == paid && mode == "enabled";
                foreach (var url in new[] { catalog, catalog + "/payment-connection" })
                {
                    using var response = await client.GetAsync(url);
                    await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
                    using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                    var links = body.RootElement.GetProperty("_links");
                    await Assert.That(links.TryGetProperty("start-onboarding", out _)).IsEqualTo(expect);
                    await Assert.That(links.TryGetProperty(url == catalog ? "payment-connection" : "self", out _)).IsTrue();
                }
                int issued = host.Issued.Count;
                using var start = await client.PostAsync(catalog + "/payment-connection/onboarding", null);
                await Assert.That(start.StatusCode).IsEqualTo(expect ? HttpStatusCode.OK : HttpStatusCode.NotFound);
                await Assert.That(host.Issued.Count - issued).IsEqualTo(expect ? 1 : 0);
            }
        }
    }


    private sealed class PositiveError : IFeatureFlagService
    {
        public Task<FeatureFlagDecision> EvaluateAsync(string key, Guid? tenantId, CancellationToken ct) => Task.FromResult(new FeatureFlagDecision(true, true));
    }


    private class RolloutHost : AuthenticatedWebApplicationFactory
    {
        public Guid EventId { get; } = Guid.CreateVersion7();
        public Guid User { get; } = Guid.CreateVersion7();
        public Guid Tenant { get; init; } = PlatformDefaults.DefaultTenantId;
        public Guid Organizer { get; } = Guid.CreateVersion7();
        public bool TenantEnabled { get; init; } = true;
        public bool InstanceEnabled { get; set; } = true;
        public bool EvaluatorFault { get; set; }
        public List<string> Issued { get; } = [];

        protected virtual void ConfigureProvider(IServiceCollection services, IOrganizerPaymentOnboardingProvider provider)
        {
            var connections = Substitute.For<IOrganizerPaymentProviderConnectionRepository>();
            var binding = OrganizerPaymentProviderConnection.Create(Guid.CreateVersion7(), Tenant, Organizer, "stripe", "platform-pilot", "acct_pilot", DateTime.UtcNow);
            connections.GetActiveByScopeAsync(Tenant, Organizer, "stripe", "platform-pilot", Arg.Any<CancellationToken>()).Returns(binding);
            services.AddSingleton(connections);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                var tenant = Tenant;
                var actor = new Actor { Id = Organizer, UserId = User, ActorTypeId = (int)ActorTypeEnum.User, ActorType = null!, Pii = new ActorPii { DisplayName = "Pilot organizer" } };
                var target = new Explore.Domain.Event { Id = EventId, Title = "Pilot", TenantId = tenant, Tenant = null!, Actor = actor, ActorId = actor.Id, OrganizerActor = actor, OrganizerActorId = actor.Id, VisibilityType = null!, EventStatus = null!, EventFormat = null! };
                target.ParticipationConfiguration = EventParticipationConfiguration.Create(EventId, tenant,
                    (int)ParticipationHandlingModeEnum.PlatformManaged, (int)AdvanceRegistrationObligationEnum.Required,
                    (int)IdentityAccessModeEnum.AccountRequired, null, DateTime.UtcNow);
                var catalogs = Substitute.For<IEventTicketCatalogRepository>();
                catalogs.GetManagementCatalogAsync(EventId, tenant, Arg.Any<CancellationToken>()).Returns(EventTicketCatalogVersion.Create(tenant, EventId, "EUR", 1));
                services.AddSingleton(catalogs);
                services.AddScoped<IFeatureFlagService>(sp => EvaluatorFault ? new PositiveError() :
                    Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<Explore.Infrastructure.Services.OpenFeatureFlagService>(sp));
                var events = Substitute.For<IEventRepository>();
                events.GetEventWithDetails(EventId).Returns(target);
                events.GetAuthorizationTargetByIdAsync(EventId, Arg.Any<CancellationToken>()).Returns(target);
                services.AddSingleton(events);
                var actors = Substitute.For<IActorRepository>();
                actors.GetActorWithDetails(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
                services.AddSingleton(actors);
                var users = Substitute.For<ITenantUserRepository>();
                users.IsActiveTenantUserAsync(tenant, User, Arg.Any<CancellationToken>()).Returns(true);
                services.AddSingleton(users);
                var policies = Substitute.For<IPaidEventPolicyRepository>();
                var policy = PaidEventPolicyVersion.CreateDefaultInstance();
                policies.GetActiveInstanceAsync(Arg.Any<CancellationToken>()).Returns(_ => PaidEventPolicyVersion.RestoreActiveForPolicyEvaluation(Guid.CreateVersion7(), null, 1, InstanceEnabled, [ActorTypeEnum.User], false, ["EUR"], null, policy.RefundProtections, [], false, null));
                policies.GetActiveTenantAsync(tenant, Arg.Any<CancellationToken>()).Returns(_ => PaidEventPolicyVersion.CreateTenant(tenant, TenantEnabled, [ActorTypeEnum.User], false, ["EUR"], null, policy.RefundProtections, [], false, null));
                services.AddSingleton(policies);
                var commerce = Substitute.For<IOrganizerPaymentCommerceConfiguration>();
                commerce.ProviderCode.Returns("stripe"); commerce.ConnectPlatformId.Returns("platform-pilot");
                services.AddSingleton(commerce);
                var provider = Substitute.For<IOrganizerPaymentOnboardingProvider>();
                ConfigureProvider(services, provider);
                provider.CreateOnboardingLinkAsync(Arg.Any<OrganizerPaymentOnboardingLinkRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
                {
                    Issued.Add(call.Arg<OrganizerPaymentOnboardingLinkRequest>().ExternalAccountId);
                    return OrganizerPaymentOnboardingLinkCreationResult.Created(new Uri("https://payments.example.test/onboard/pilot"));
                });
                services.AddSingleton(provider);
            });
        }
    }
}
