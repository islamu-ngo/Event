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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Event.Api.IntegrationTests.Features;

[NotInParallel]
public sealed class OrganizerOnboardingRolloutTests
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

    private sealed class RolloutHost : AuthenticatedWebApplicationFactory
    {
        public Guid EventId { get; } = Guid.CreateVersion7();
        public Guid User { get; } = Guid.CreateVersion7();
        public List<string> Issued { get; } = [];

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                var tenant = PlatformDefaults.DefaultTenantId;
                var actor = new Actor { Id = Guid.CreateVersion7(), UserId = User, ActorTypeId = (int)ActorTypeEnum.User, ActorType = null!, Pii = new ActorPii { DisplayName = "Pilot organizer" } };
                var target = new Explore.Domain.Event { Id = EventId, Title = "Pilot", TenantId = tenant, Tenant = null!, Actor = actor, ActorId = actor.Id, OrganizerActor = actor, OrganizerActorId = actor.Id, VisibilityType = null!, EventStatus = null!, EventFormat = null! };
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
                policies.GetActiveInstanceAsync(Arg.Any<CancellationToken>()).Returns(policy.CreateRevision(true, [ActorTypeEnum.User], false, ["EUR"], null, policy.RefundProtections, [], false, null));
                services.AddSingleton(policies);
                var commerce = Substitute.For<IOrganizerPaymentCommerceConfiguration>();
                commerce.ProviderCode.Returns("stripe"); commerce.ConnectPlatformId.Returns("platform-pilot");
                services.AddSingleton(commerce);
                var connections = Substitute.For<IOrganizerPaymentProviderConnectionRepository>();
                var binding = OrganizerPaymentProviderConnection.Create(Guid.CreateVersion7(), tenant, actor.Id, "stripe", "platform-pilot", "acct_pilot", DateTime.UtcNow);
                connections.GetActiveByScopeAsync(tenant, actor.Id, "stripe", "platform-pilot", Arg.Any<CancellationToken>()).Returns(binding);
                services.AddSingleton(connections);
                var provider = Substitute.For<IOrganizerPaymentOnboardingProvider>();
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
