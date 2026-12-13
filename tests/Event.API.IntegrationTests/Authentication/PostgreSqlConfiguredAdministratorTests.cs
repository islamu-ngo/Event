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
using Explore.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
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
    public async Task AtprotoFirstSessionAndAdministratorShareOneCommit(string scenario)
    {
        await postgres.ResetAsync();
        using var keys = new TestPrivacyIdentityFenceKeyProvider();
        var failure = new RequestFailureMetadata();
        var provider = new TestConfiguredAdministratorBootstrapProvider();
        var did = AtprotoVisitorAdmissionTests.NewDid();
        provider.Configure(did);
        await using var factory = await LocalAdmissionWebApplicationFactory.CreateAsync(
            enableAtproto: true, exceptionObserver: failure, postgres: postgres);
        int skipped = 0;
        if (scenario == "session-missing")
            factory.SkipSessionPersistence = () => skipped++;
        await using var seed = postgres.CreateMigratorContext();
        seed.EnableTenantFilterBypass("Arrange the pending configured administrator and observe committed effects.");
        seed.Tenants.Add(new TenantBuilder().WithId(PlatformDefaults.DefaultTenantId)
            .WithSlug("local-admission").WithStatus(TenantStatusEnum.Active).Build());
        seed.InstanceBootstrapStates.Add(InstanceBootstrapState.CreateConfiguredAdministratorPending(
            Guid.CreateVersion7(), AuthenticationProviderKind.Atproto, DeploymentMode.MultiTenant,
            provider.Generation, provider.ConfigurationFingerprint, provider.IdentityFingerprint,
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
            services.AddSingleton<IConfiguredAdministratorBootstrapProvider>(provider);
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
        using var response = await AtprotoVisitorAdmissionTests.BootstrapAsync(factory, client, did);
        var state = await seed.InstanceBootstrapStates.AsNoTracking().SingleAsync();
        await using var observation = host.Services.CreateAsyncScope();
        observation.ServiceProvider.GetRequiredService<ITenantContextAccessor>()
            .BindExecutionTenant(PlatformDefaults.DefaultTenantId);
        await using var tenant = postgres.CreateMigratorContext(
            observation.ServiceProvider.GetRequiredService<ITenantContext>());
        if (scenario != "success")
        {
            await Assert.That(skipped).IsEqualTo(scenario == "session-missing" ? 1 : 0).Because(failure.Metadata);
            await Assert.That(rejection.Calls).IsEqualTo(scenario == "issuance-failed" ? 1 : 0).Because(failure.Metadata);
            await Assert.That(response.IsSuccessStatusCode).IsFalse();
            await Assert.That(response.StatusCode).IsNotEqualTo(HttpStatusCode.GatewayTimeout);
            if (scenario == "session-missing")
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
