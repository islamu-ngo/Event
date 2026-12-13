using System.Net;
using System.Net.Http.Json;
using Event.Api.IntegrationTests.Builders;
using Event.Api.IntegrationTests.Features;
using Event.Api.IntegrationTests.Fixtures;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.API.Models;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.PrivacyErasure;
using Explore.Application.Contracts.Services;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.ValueObjects;
using Explore.Infrastructure.Services;
using Explore.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Event.API.IntegrationTests.Authentication;

[NotInParallel]
[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
public sealed class PostgreSqlConfiguredAdministratorTests(PostgreSqlContainerFixture postgres)
{
    [Test]
    [Arguments(DeploymentMode.MultiTenant)]
    [Arguments(DeploymentMode.SingleTenant)]
    public Task KeycloakCompletesEnrollmentAndSetupTogether(DeploymentMode mode) =>
        ConfiguredAdministratorBootstrapTests.AssertPostgreSqlClaimAsync(postgres, mode);

    [Test]
    public Task ConcurrentSignedClaimsInstallOneAdministrator() =>
        ConfiguredAdministratorBootstrapTests.AssertConcurrentPostgreSqlClaimsAsync(postgres);

    [Test]
    [Arguments("success")]
    [Arguments("issuance-failed")]
    [Arguments("session-missing")]
    public Task AtprotoFirstSessionAndAdministratorShareOneCommit(string scenario) =>
        AssertAtprotoEnrollmentAsync(scenario);

    [Test]
    [Arguments(DeploymentMode.SingleTenant)]
    [Arguments(DeploymentMode.MultiTenant)]
    public Task ConfiguredAtprotoAdministratorCompletesWithoutLocalPasswordRecords(DeploymentMode mode) =>
        AssertAtprotoEnrollmentAsync("sole-provider", mode);

    [Test]
    public Task SuspendingTheProvisioningTenantDuringVerificationDeniesAtprotoSetup() =>
        AssertAtprotoEnrollmentAsync("suspended");

    private async Task AssertAtprotoEnrollmentAsync(string scenario, DeploymentMode mode = DeploymentMode.MultiTenant)
    {
        await postgres.ResetAsync();
        using var keys = new TestPrivacyIdentityFenceKeyProvider();
        var failure = new RequestFailureMetadata();
        bool soleProvider = scenario is "sole-provider" or "suspended";
        var did = AtprotoVisitorAdmissionTests.NewDid();
        using var configuration = new ConfigurationManager
        {
            ["Deployment:Mode"] = mode.ToString(),
            ["Authentication:CredentialAuthority"] = "none",
            ["Authentication:Atproto:Enabled"] = "true",
            ["INSTANCE_BOOTSTRAP_MODE"] = "ConfiguredAdministrator",
            ["INSTANCE_BOOTSTRAP_ADMIN_PROVIDER"] = "atproto",
            ["INSTANCE_BOOTSTRAP_ADMIN_SUBJECT"] = did.Value,
            ["INSTANCE_BOOTSTRAP_BINDING_GENERATION"] = "1",
            ["INSTANCE_BOOTSTRAP_ADMIN_EMAIL"] = "administrator@example.test",
            ["INSTANCE_BOOTSTRAP_ADMIN_FIRST_NAME"] = "Configured",
            ["INSTANCE_BOOTSTRAP_ADMIN_LAST_NAME"] = "Administrator"
        };
        await using var factory = await LocalAdmissionWebApplicationFactory.CreateAsync(
            primaryProvider: soleProvider ? AuthenticationProviderKind.Atproto : AuthenticationProviderKind.Local,
            enableAtproto: true, exceptionObserver: failure, postgres: postgres);
        ConfiguredAdministratorBootstrapProvider CreateProvider(IServiceProvider services) =>
            ActivatorUtilities.CreateInstance<ConfiguredAdministratorBootstrapProvider>(services, configuration);
        await using var setup = factory.Services.CreateAsyncScope();
        var selector = CreateProvider(setup.ServiceProvider).ReadConfiguration();
        int skipped = 0;
        if (scenario == "session-missing")
            factory.SkipSessionPersistence = () => skipped++;
        await using var seed = postgres.CreateMigratorContext();
        seed.EnableTenantFilterBypass("Arrange the pending configured administrator and observe committed effects.");
        seed.Tenants.Add(new TenantBuilder().WithId(PlatformDefaults.DefaultTenantId)
            .WithSlug("local-admission").WithStatus(soleProvider ? TenantStatusEnum.Provisioning : TenantStatusEnum.Active).Build());
        seed.InstanceBootstrapStates.Add(InstanceBootstrapState.CreateConfiguredAdministratorPending(
            Guid.CreateVersion7(), AuthenticationProviderKind.Atproto, mode,
            selector.Generation, selector.ConfigurationFingerprint!, selector.SelectorFingerprint!,
            factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime));
        await seed.SaveChangesAsync();
        seed.ChangeTracker.Clear();
        var policy = seed.Set<ManagedTenantProvisioningPolicySetting>().AsNoTracking()
            .OrderBy(row => row.SettingKey)
            .Select(row => new { row.Id, row.Revision, row.Value, row.IsLocked, row.IsPresent });
        var settings = seed.SystemSettings.AsNoTracking().OrderBy(row => row.SettingKey)
            .Select(row => new { row.Id, row.SettingKey, row.Value, row.UpdatedAt });
        var originalPolicy = await policy.ToArrayAsync();
        var originalSettings = await settings.ToArrayAsync();
        await Assert.That(originalPolicy.Length).IsGreaterThan(0);
        var rejection = new RejectSession();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IConfiguredAdministratorBootstrapProvider>();
            services.AddScoped<IConfiguredAdministratorBootstrapProvider>(CreateProvider);
            services.RemoveAll<IPrivacyIdentityFenceKeyProvider>();
            services.AddSingleton<IPrivacyIdentityFenceKeyProvider>(keys);
            if (scenario == "issuance-failed")
            {
                services.RemoveAll<IAtprotoSessionTokenIssuer>();
                services.AddSingleton<IAtprotoSessionTokenIssuer>(rejection);
            }
        }));
        using var client = AtprotoVisitorAdmissionTests.CreateClient(host);
        await host.Services.GetRequiredService<ITenantSlugCache>().RefreshAsync();
        var visitorDid = AtprotoVisitorAdmissionTests.NewDid();
        if (soleProvider)
        {
            await AssertRegistrationClosedAsync();
            await AssertPrivateRouteDeniedAsync(factory.CreateAtprotoBootstrapAssertion(
                did, AtprotoSubjectClassification.Person, tenantId: Guid.CreateVersion7()));
            await AssertPrivateRouteDeniedAsync(factory.CreateAtprotoBootstrapAssertion(
                did, AtprotoSubjectClassification.Organization));
            await AssertPrivateRouteDeniedAsync(factory.CreateAtprotoBootstrapAssertion(
                did, AtprotoSubjectClassification.Person, issuer: "https://untrusted.example.test"));
            foreach (string[] slugs in new string[][] { [], ["another-tenant"], ["local-admission", "local-admission"] })
            {
                using var denied = await AtprotoVisitorAdmissionTests.BootstrapAsync(factory, client, did, tenantSlugs: slugs);
                await Assert.That(denied.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
            }
            await Assert.That(await seed.Users.AnyAsync()).IsFalse();
        }
        if (scenario == "suspended")
        {
            // Change the real tenant after routing, before enrollment takes its tenant row lock.
            factory.OnAtprotoVerification = async token =>
            {
                await using var independent = postgres.CreateMigratorContext();
                await independent.Tenants.Where(row => row.Id == PlatformDefaults.DefaultTenantId)
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.TenantStatusId,
                        (int)TenantStatusEnum.Suspended), token);
            };
        }
        string replayKey = Guid.CreateVersion7().ToString("N");
        client.DefaultRequestHeaders.Add("Idempotency-Key", replayKey);
        using var response = await AtprotoVisitorAdmissionTests.BootstrapAsync(factory, client, did);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        await Assert.That(await seed.IdempotencyRecords.AnyAsync(record => record.Key == replayKey)).IsFalse();
        var state = await seed.InstanceBootstrapStates.AsNoTracking().SingleAsync();
        await using var observation = host.Services.CreateAsyncScope();
        observation.ServiceProvider.GetRequiredService<ITenantContextAccessor>()
            .BindExecutionTenant(PlatformDefaults.DefaultTenantId);
        await using var tenant = postgres.CreateMigratorContext(
            observation.ServiceProvider.GetRequiredService<ITenantContext>());
        if (scenario is "issuance-failed" or "session-missing" or "suspended")
        {
            await Assert.That(skipped).IsEqualTo(scenario == "session-missing" ? 1 : 0).Because(failure.Metadata);
            await Assert.That(rejection.Calls).IsEqualTo(scenario == "issuance-failed" ? 1 : 0).Because(failure.Metadata);
            await Assert.That(response.IsSuccessStatusCode).IsFalse();
            await Assert.That(response.StatusCode).IsNotEqualTo(HttpStatusCode.GatewayTimeout);
            if (scenario == "suspended")
                await Assert.That(await seed.Tenants.Select(row => row.TenantStatusId).SingleAsync())
                    .IsEqualTo((int)TenantStatusEnum.Suspended);
            if (scenario is "session-missing" or "suspended")
                await Assert.That(failure.Failure?.GetBaseException() is UnauthorizedAccessException)
                    .IsTrue().Because(failure.Metadata);
            else
                await Assert.That(ReferenceEquals(failure.Failure?.GetBaseException(), rejection.Failure))
                    .IsTrue().Because(failure.Metadata);
            await Assert.That(state.Status).IsEqualTo(InstanceBootstrapStatus.Pending);
            await Assert.That(await seed.Users.AnyAsync()).IsFalse();
            await Assert.That(await seed.UserExternalLogins.AnyAsync()).IsFalse();
            await Assert.That(await seed.Actors.AnyAsync()).IsFalse();
            await Assert.That(await seed.AtprotoIdentities.AnyAsync()).IsFalse();
            await Assert.That(await seed.PlatformUserRoles.AnyAsync()).IsFalse();
            await Assert.That(await tenant.UserAuthenticationTokens.AnyAsync()).IsFalse();
            await Assert.That(await tenant.TenantUsers.AnyAsync()).IsFalse();
            await Assert.That((await policy.ToArrayAsync()).SequenceEqual(originalPolicy)).IsTrue();
            await Assert.That((await settings.ToArrayAsync()).SequenceEqual(originalSettings)).IsTrue();
            return;
        }

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK).Because(failure.Metadata);
        await Assert.That(response.Headers.CacheControl?.NoStore).IsEqualTo(true);
        var session = await response.Content.ReadFromJsonAsync<BffAtprotoSessionBridgeResponse>();
        await Assert.That(state.Status).IsEqualTo(InstanceBootstrapStatus.Completed);
        await Assert.That(state.CompletedByUserId).IsEqualTo(session!.UserId);
        await Assert.That((await seed.PlatformUserRoles.SingleAsync()).UserId).IsEqualTo(session.UserId);
        await Assert.That((await seed.UserExternalLogins.SingleAsync()).ProviderKey).IsEqualTo(did.Value);
        await Assert.That((await seed.AtprotoIdentities.SingleAsync()).Did).IsEqualTo(did.Value);
        var stored = await tenant.UserAuthenticationTokens.SingleAsync();
        await Assert.That(stored.UserId).IsEqualTo(session.UserId);
        await Assert.That(stored.TenantId).IsEqualTo(PlatformDefaults.DefaultTenantId);
        await Assert.That(stored.SubjectDid).IsEqualTo(did.Value);
        await Assert.That(stored.Provider).IsEqualTo(RepositoryBackedAtprotoSession.Provider);
        await Assert.That(stored.OAuthClientKeyId).IsEqualTo(factory.AtprotoOAuthKeyId);
        await Assert.That(stored.SessionCiphertext.Length).IsGreaterThan(28);
        await Assert.That((await tenant.TenantUsers.SingleAsync()).Id).IsEqualTo(session.ParticipationId);
        await Assert.That((await policy.ToArrayAsync()).SequenceEqual(originalPolicy)).IsFalse();

        if (soleProvider)
        {
            await AssertRegistrationClosedAsync();
            await AssertPrivateRouteDeniedAsync(factory.CreateAtprotoBootstrapAssertion(
                did, AtprotoSubjectClassification.Person));
            await Assert.That(await seed.Users.CountAsync()).IsEqualTo(1);
            await Assert.That(await seed.LocalIdentityUsers.CountAsync()).IsEqualTo(0);
            await Assert.That((await seed.Tenants.SingleAsync()).TenantStatusId)
                .IsEqualTo((int)TenantStatusEnum.Provisioning);
            return;
        }

        var completedPolicy = await policy.ToArrayAsync();
        var completedSettings = await settings.ToArrayAsync();
        string originalSigningKey = Guid.NewGuid().ToString("N");
        await seed.AtprotoIdentities.Where(identity => identity.Did == did.Value)
            .ExecuteUpdateAsync(update => update.SetProperty(identity => identity.SigningKey, originalSigningKey));
        var originalIdentityStamp = await seed.AtprotoIdentities.Select(identity => identity.ConcurrencyStamp).SingleAsync();
        factory.SkipSessionPersistence = () => skipped++;
        using var rejectedRenewal = await AtprotoVisitorAdmissionTests.BootstrapAsync(factory, client, did);
        await Assert.That(skipped).IsEqualTo(1).Because(failure.Metadata);
        await Assert.That(rejectedRenewal.IsSuccessStatusCode).IsFalse();
        await Assert.That(rejectedRenewal.StatusCode).IsNotEqualTo(HttpStatusCode.GatewayTimeout);
        await Assert.That(await seed.AtprotoIdentities.Select(identity => identity.ConcurrencyStamp).SingleAsync())
            .IsEqualTo(originalIdentityStamp);
        await Assert.That(await tenant.UserAuthenticationTokens.Select(token => token.ConcurrencyStamp).SingleAsync())
            .IsEqualTo(stored.ConcurrencyStamp);
        factory.SkipSessionPersistence = null;

        await AssertLinkedOwnerSignInAsync();
        configuration["INSTANCE_BOOTSTRAP_BINDING_GENERATION"] = "2";
        await AssertLinkedOwnerSignInAsync();
        configuration["INSTANCE_BOOTSTRAP_BINDING_GENERATION"] = "1";
        configuration["INSTANCE_BOOTSTRAP_ADMIN_SUBJECT"] = AtprotoVisitorAdmissionTests.NewDid().Value;
        await AssertLinkedOwnerSignInAsync();

        var receipt = await seed.InstanceBootstrapStates.AsNoTracking().SingleAsync();
        var renewed = await tenant.UserAuthenticationTokens.AsNoTracking().SingleAsync();
        await Assert.That(renewed.Id).IsEqualTo(stored.Id);
        await Assert.That(renewed.ConcurrencyStamp).IsNotEqualTo(stored.ConcurrencyStamp);
        await Assert.That(renewed.SessionCiphertext.SequenceEqual(stored.SessionCiphertext)).IsFalse();
        var identity = await seed.AtprotoIdentities.AsNoTracking().SingleAsync();
        await Assert.That(identity.SigningKey).IsEqualTo(originalSigningKey);
        await Assert.That(identity.ConcurrencyStamp).IsNotEqualTo(originalIdentityStamp);
        await Assert.That(receipt.Id).IsEqualTo(state.Id);
        await Assert.That(receipt.Generation).IsEqualTo(state.Generation);
        await Assert.That(receipt.CompletedIdentityFingerprint).IsEqualTo(state.CompletedIdentityFingerprint);
        await Assert.That(receipt.CompletedByUserId).IsEqualTo(session.UserId);
        await Assert.That((await seed.PlatformUserRoles.AsNoTracking().SingleAsync()).UserId).IsEqualTo(session.UserId);
        await Assert.That((await policy.ToArrayAsync()).SequenceEqual(completedPolicy)).IsTrue();
        await Assert.That((await settings.ToArrayAsync()).SequenceEqual(completedSettings)).IsTrue();

        async Task AssertPrivateRouteDeniedAsync(string assertion)
        {
            using var denied = await AtprotoVisitorAdmissionTests.BootstrapAsync(factory, client, did, assertion);
            await Assert.That(denied.StatusCode).IsEqualTo(HttpStatusCode.NotFound).Because(failure.Metadata);
            await Assert.That(denied.Headers.CacheControl?.NoStore).IsTrue();
        }

        async Task AssertRegistrationClosedAsync()
        {
            await using var scope = host.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantContextAccessor>()
                .BindExecutionTenant(PlatformDefaults.DefaultTenantId);
            var capabilities = scope.ServiceProvider.GetRequiredService<IVisitorAccessCapabilityResolver>();
            var visitorAccess = await capabilities.ResolveAsync(PlatformDefaults.DefaultTenantId);
            await Assert.That(visitorAccess.SignupDestinations).IsEmpty();
            using var visitor = await AtprotoVisitorAdmissionTests.BootstrapAsync(factory, client, visitorDid);
            await Assert.That(visitor.StatusCode).IsEqualTo(HttpStatusCode.NotFound).Because(failure.Metadata);
        }

        async Task AssertLinkedOwnerSignInAsync()
        {
            using var retry = await AtprotoVisitorAdmissionTests.BootstrapAsync(factory, client, did);
            await Assert.That(retry.StatusCode).IsEqualTo(HttpStatusCode.OK).Because(failure.Metadata);
            var linked = await retry.Content.ReadFromJsonAsync<BffAtprotoSessionBridgeResponse>();
            await Assert.That(linked!.UserId).IsEqualTo(session.UserId);
            await Assert.That(linked.ActorId).IsEqualTo(session.ActorId);
            await Assert.That(linked.ParticipationId).IsEqualTo(session.ParticipationId);
        }
    }

    private sealed class RejectSession : IAtprotoSessionTokenIssuer
    {
        internal int Calls { get; private set; }
        internal InvalidOperationException Failure { get; } =
            new("Injected session issuance failure after administrator enrollment.");

        public Task<AtprotoIssuedSessionToken> IssueAsync(Guid userId, Guid tenantId, AtprotoDid did,
            CancellationToken cancellationToken)
        {
            Calls++;
            throw Failure;
        }
    }
}
