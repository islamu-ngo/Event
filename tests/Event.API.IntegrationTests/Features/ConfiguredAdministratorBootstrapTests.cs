using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;
using Event.Api.IntegrationTests.Seeds;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.DTOs.User;
using Explore.Application.Features.Users.Requests.Commands;
using Explore.Application.Models;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Persistence.Privacy.ErasureAuthority;
using Explore.Application.Contracts.PrivacyErasure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Explore.Application.Contracts.Operations;
using NSubstitute;

namespace Event.Api.IntegrationTests.Features;

// This host changes the same process environment as the local admission tests.
[NotInParallel]
public sealed class ConfiguredAdministratorBootstrapTests
{
    private const string StatusRoute = "/api/instanceOnboarding/status";
    private const string SyncRoute = "/api/user/sync";
    private const string ExpectedIssuer = "https://auth.example.test/realms/ISLAMU";
    private const string ExpectedSubject = "configured-admin-subject";
    private const string Fingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Test]
    public async Task UnknownExplicitSessionTenantCannotFallThroughToActiveHost()
    {
        await using var factory = new ConfiguredClaimFactory(
            PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject));
        factory.AdditionalConfiguration["EffectiveHostAuthority:CanonicalOrigin"] = "https://active.example.test";
        await SeedPendingAsync(factory, tenantStatus: TenantStatusEnum.Active);
        var deploymentMode = Substitute.For<IDeploymentModeProvider>();
        deploymentMode.IsSingleTenantAsync(Arg.Any<CancellationToken>()).Returns(false);
        deploymentMode.GetCurrentModeAsync(Arg.Any<CancellationToken>()).Returns(DeploymentMode.MultiTenant);
        var resolver = Substitute.For<IResolverConfigService>();
        resolver.GetConfigurationAsync(Arg.Any<CancellationToken>()).Returns(
            new ResolverConfigurationDto { CustomDomainEnabled = true });
        var routingCache = Substitute.For<ITenantSlugCache>();
        routingCache.GetTenantIdByDomainAsync("active.example.test", Arg.Any<CancellationToken>())
            .Returns(new ValueTask<Guid?>(Explore.Domain.Constants.PlatformDefaults.DefaultTenantId));
        await using var hostFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDeploymentModeProvider>();
            services.AddSingleton(deploymentMode);
            services.RemoveAll<IResolverConfigService>();
            services.AddSingleton(resolver);
            services.RemoveAll<ITenantSlugCache>();
            services.AddSingleton(routingCache);
        }));
        using var client = hostFactory.CreateClient();

        foreach (string path in new[] { "/api/user", "/api/user/admin-authority" })
        {
            using var hostRequest = new HttpRequestMessage(HttpMethod.Get, path);
            hostRequest.Headers.Host = "active.example.test";
            using var hostResponse = await client.SendAsync(hostRequest);
            await Assert.That(hostResponse.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);

            using var selectedRequest = new HttpRequestMessage(HttpMethod.Get, path);
            selectedRequest.Headers.Host = "active.example.test";
            selectedRequest.Headers.Add("X-Tenant-Slug", "unknown-selected-tenant");
            using var selectedResponse = await client.SendAsync(selectedRequest);
            await Assert.That(selectedResponse.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
            await Assert.That(selectedResponse.Headers.CacheControl?.NoStore).IsTrue();
        }
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(new DatabaseCounts(0, 0, 0, 0, 0, 0));
    }

    [Test]
    [Arguments(TenantStatusEnum.Provisioning, false)]
    [Arguments(TenantStatusEnum.Provisioning, true)]
    [Arguments(TenantStatusEnum.Active, false)]
    [Arguments(TenantStatusEnum.Active, true)]
    public async Task PrivateSessionReadsConcealPrivateTenantsBeforeAuthentication(
        TenantStatusEnum tenantStatus, bool invalidAuthentication)
    {
        await using var factory = new ConfiguredClaimFactory(
            PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject));
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory, tenantStatus: tenantStatus);

        foreach (string path in new[] { "/api/user", "/api/user/admin-authority" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Tenant-Slug", "configured-bootstrap");
            if (invalidAuthentication)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-authentication");
            using var response = await client.SendAsync(request);

            await Assert.That(response.StatusCode).IsEqualTo(tenantStatus == TenantStatusEnum.Active
                ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound);
            await Assert.That(response.Headers.CacheControl?.NoStore).IsTrue();
        }
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(new DatabaseCounts(0, 0, 0, 0, 0, 0));
    }

    [Test]
    [Arguments(ExpectedIssuer, "keycloak", true)]
    [Arguments(ExpectedIssuer, "google", true)]
    [Arguments("https://accounts.google.com", "google", false)]
    public async Task SyncUser_OnlyExactNormalizedIssuerAndSubject_CompletesConfiguredClaim(string issuer, string providerHint, bool matches)
        => await AssertConfiguredClaimAsync(issuer, providerHint, matches, postgres: null);

    internal static async Task AssertPostgreSqlClaimAsync(PostgreSqlContainerFixture postgres, DeploymentMode mode)
    {
        await postgres.ResetAsync();
        await AssertConfiguredClaimAsync(ExpectedIssuer, "keycloak", matches: true, postgres, mode);
    }

    internal static async Task AssertConcurrentPostgreSqlClaimsAsync(PostgreSqlContainerFixture postgres)
    {
        await postgres.ResetAsync();
        var expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject);
        var provider = new ConcurrentClaimProvider(expected);
        await using var factory = new ConfiguredClaimFactory(expected, configuredProvider: provider, postgres: postgres);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);
        HttpRequestMessage Request() => factory.CreateSyncRequest(("sub", ExpectedSubject), ("iss", ExpectedIssuer),
            ("email", "configured-admin@example.test"), ("given_name", "Configured"), ("family_name", "Administrator"));
        using var first = Request();
        using var second = Request();
        var responses = await Task.WhenAll(client.SendAsync(first), client.SendAsync(second));
        using var left = responses[0];
        using var right = responses[1];
        await Assert.That(responses.Any(response => response.StatusCode == HttpStatusCode.OK)).IsTrue();
        foreach (var response in responses)
            await Assert.That(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict
                or HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized).IsTrue()
                .Because($"Unexpected concurrent claim status {(int)response.StatusCode}.");
        await using var db = await factory.CreateSeedContextAsync();
        var completed = await db.InstanceBootstrapStates.SingleAsync();
        var login = await db.UserExternalLogins.SingleAsync();
        await Assert.That(completed.Status).IsEqualTo(InstanceBootstrapStatus.Completed);
        await Assert.That(completed.CompletedByUserId).IsEqualTo(login.UserId);
        await Assert.That((await db.PlatformUserRoles.SingleAsync()).UserId).IsEqualTo(login.UserId);
        await Assert.That(await db.Users.CountAsync()).IsEqualTo(1);
        foreach (var response in responses.Where(response => response.IsSuccessStatusCode))
            await Assert.That((await response.Content.ReadFromJsonAsync<BaseCommandResponse<Guid>>())!.Id)
                .IsEqualTo(login.UserId);
    }

    private sealed class ConcurrentClaimProvider(ProviderAccountKey account) : IConfiguredAdministratorBootstrapProvider
    {
        private readonly ExactConfiguredProvider _provider = new(account);
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public async Task<ConfiguredAdministratorBootstrapBinding?> GetVerifiedBindingAsync(
            ProviderAccountKey authenticatedAccount, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrivals) == 2) _both.TrySetResult();
            await _both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            return await _provider.GetVerifiedBindingAsync(authenticatedAccount, cancellationToken);
        }
    }

    private static async Task AssertConfiguredClaimAsync(string issuer, string providerHint, bool matches,
        PostgreSqlContainerFixture? postgres, DeploymentMode mode = DeploymentMode.MultiTenant)
    {
        // Normalize the configured selector. JwtBearer must still match the signed issuer to its metadata exactly.
        ProviderAccountKey expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(
            ExpectedIssuer.Replace("https://", "HTTPS://", StringComparison.Ordinal) + "/",
            ExpectedSubject);
        await using var factory = new ConfiguredClaimFactory(expected, postgres: postgres,
            configuredProvider: new ExactConfiguredProvider(expected, mode));
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory, mode: mode);

        using var request = factory.CreateSyncRequest(
            ("sub", ExpectedSubject),
            ("iss", issuer),
            ("idp", providerHint),
            ("email", "configured-admin@example.test"),
            ("given_name", "Configured"),
            ("family_name", "Administrator"));

        using HttpResponseMessage response = await client.SendAsync(request);

        if (!matches)
        {
            await Assert.That(response.IsSuccessStatusCode).IsFalse();
            await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(new DatabaseCounts(0, 0, 0, 0, 0, 0));
            return;
        }
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK)
            .Because($"Actual HTTP status: {(int)response.StatusCode}.");
        await using var db = await factory.CreateSeedContextAsync();
        InstanceBootstrapState state = await db.InstanceBootstrapStates.SingleAsync();
        UserExternalLogin login = await db.UserExternalLogins.SingleAsync();
        var result = await response.Content.ReadFromJsonAsync<BaseCommandResponse<Guid>>();
        await Assert.That(state.Status).IsEqualTo(InstanceBootstrapStatus.Completed);
        await Assert.That(login.ProviderKey).IsEqualTo(expected.Value);
        await Assert.That(login.AuthenticationProviderId).IsEqualTo((int)expected.ProviderKind);
        await Assert.That(result!.Id).IsEqualTo(login.UserId);
        await Assert.That(state.CompletedByUserId).IsEqualTo(login.UserId);
        await Assert.That(state.DeploymentMode).IsEqualTo(mode);
        await Assert.That(await db.PlatformUserRoles.CountAsync()).IsEqualTo(1);
        if (mode == DeploymentMode.SingleTenant)
        {
            await using var observation = factory.Services.CreateAsyncScope();
            observation.ServiceProvider.GetRequiredService<ITenantContextAccessor>()
                .BindExecutionTenant(Explore.Domain.Constants.PlatformDefaults.DefaultTenantId);
            await using var tenant = postgres!.CreateMigratorContext(
                observation.ServiceProvider.GetRequiredService<ITenantContext>());
            var membership = await tenant.TenantUsers.SingleAsync();
            await Assert.That(membership.UserId).IsEqualTo(login.UserId);
            await Assert.That((await tenant.TenantUserRoleGrants.SingleAsync()).TenantUserId).IsEqualTo(membership.Id);
        }
        await Assert.That((await db.Tenants.SingleAsync()).TenantStatusId).IsEqualTo((int)TenantStatusEnum.Provisioning);
        await AssertPrivateSessionAsync(factory, client, issuer);
    }

    [Test]
    public async Task SyncUser_ReplacingTheAuthenticatedPrincipalBeforeSetupCannotClaimTheSameAccount()
    {
        var expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject);
        var provider = new ExactConfiguredProvider(expected);
        await using var factory = new ConfiguredClaimFactory(expected, configuredProvider: provider);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);
        var accessor = factory.Services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        bool replaced = false;
        provider.BeforeBinding = () =>
        {
            var request = accessor.HttpContext!;
            request.User = new System.Security.Claims.ClaimsPrincipal(request.User.Identities);
            replaced = true;
            provider.BeforeBinding = null;
        };
        using var sync = factory.CreateSyncRequest(("sub", ExpectedSubject), ("iss", ExpectedIssuer));
        using var rejected = await client.SendAsync(sync);
        await Assert.That(replaced).IsTrue();
        await Assert.That(rejected.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(new DatabaseCounts(0, 0, 0, 0, 0, 0));
    }

    [Test]
    public async Task SyncUser_ExactConfiguredRetryAfterPostCommitFailure_ReplaysClaimEffects()
    {
        ProviderAccountKey expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(
            ExpectedIssuer,
            ExpectedSubject);
        var notifier = new FailFirstJwtAuthorityRefreshNotifier();
        await using var factory = new ConfiguredClaimFactory(expected, notifier);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);

        using var firstRequest = factory.CreateSyncRequest(
            ("sub", ExpectedSubject),
            ("iss", ExpectedIssuer),
            ("idp", "keycloak"),
            ("email", "configured-admin@example.test"));
        using HttpResponseMessage first = await client.SendAsync(firstRequest);
        using var retryRequest = factory.CreateSyncRequest(
            ("sub", ExpectedSubject),
            ("iss", ExpectedIssuer),
            ("email", "configured-admin@example.test"));
        using HttpResponseMessage retry = await client.SendAsync(retryRequest);

        await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(retry.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(notifier.CallCount).IsEqualTo(2);
        await using var db = await factory.CreateSeedContextAsync();
        await Assert.That(await db.InstanceBootstrapStates.CountAsync(
            state => state.Status == InstanceBootstrapStatus.Completed)).IsEqualTo(1);
        await Assert.That(await db.UserExternalLogins.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task SyncUser_CompletedExactLoginRemainsUsableWhenSelectorAuthorityIsRemoved()
    {
        ProviderAccountKey expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(
            ExpectedIssuer,
            ExpectedSubject);
        var provider = new RevocableConfiguredProvider(expected);
        await using var factory = new ConfiguredClaimFactory(expected, configuredProvider: provider);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);

        using HttpRequestMessage firstRequest = factory.CreateSyncRequest(
            ("sub", ExpectedSubject),
            ("iss", ExpectedIssuer),
            ("idp", "keycloak"),
            ("email", "configured-admin@example.test"));
        using HttpResponseMessage first = await client.SendAsync(firstRequest);
        provider.Retire();
        using var secondRequest = factory.CreateSyncRequest(
            ("sub", ExpectedSubject),
            ("iss", ExpectedIssuer),
            ("email", "configured-admin@example.test"));
        using HttpResponseMessage second = await client.SendAsync(secondRequest);

        await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(provider.ObservedAfterRetirement).IsTrue();
        DatabaseCounts counts = await ReadCountsAsync(factory);
        await Assert.That(counts).IsEqualTo(new DatabaseCounts(1, 1, 1, 1, 1, 0));
        await AssertPrivateSessionAsync(factory, client, ExpectedIssuer);
    }

    [Test]
    [Arguments("wrong-issuer")]
    [Arguments("session-id")]
    [Arguments("email")]
    [Arguments("username")]
    [Arguments("provider-role")]
    [Arguments("nonmatching-provider")]
    [Arguments("realm-only-issuer")]
    [Arguments("subject-case")]
    [Arguments("subject-whitespace")]
    [Arguments("unrelated-visitor")]
    public async Task SyncUser_IndirectOrWrongAuthority_RejectsTakeoverWithZeroWrites(string attack)
    {
        ProviderAccountKey expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(
            ExpectedIssuer,
            ExpectedSubject);
        await using var factory = new ConfiguredClaimFactory(expected);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);
        DatabaseCounts before = await ReadCountsAsync(factory);

        (string Type, string Value)[] claims = CreateAttackClaims(attack);
        using var request = factory.CreateSyncRequest(claims);
        using HttpResponseMessage response = await client.SendAsync(request);

        await Assert.That(response.IsSuccessStatusCode).IsFalse();
        await Assert.That(response.Headers.Contains("Set-Cookie")).IsFalse();
        DatabaseCounts after = await ReadCountsAsync(factory);
        await Assert.That(after).IsEqualTo(before);
        await AssertDeniedSessionAsync(factory, client, claims);
    }

    [Test]
    [Arguments("no-bootstrap")]
    [Arguments("interactive")]
    [Arguments("superseded")]
    [Arguments("no-tenant")]
    [Arguments("wrong-tenant")]
    [Arguments("suspended")]
    [Arguments("archived")]
    public async Task SyncUser_IneligiblePrivateInstance_DeniesHttpAndNativeWithoutWrites(string state)
    {
        ProviderAccountKey expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject);
        Guid boundTenantId = state == "wrong-tenant" ? Guid.CreateVersion7() : Explore.Domain.Constants.PlatformDefaults.DefaultTenantId;
        await using var factory = new ConfiguredClaimFactory(expected, boundTenantId: boundTenantId);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);
        await using (var db = await factory.CreateSeedContextAsync())
        {
            var bootstrap = await db.InstanceBootstrapStates.SingleAsync();
            var tenant = await db.Tenants.SingleAsync();
            if (state is "no-bootstrap" or "interactive")
            {
                db.InstanceBootstrapStates.Remove(bootstrap);
                if (state == "interactive")
                    db.InstanceBootstrapStates.Add(InstanceBootstrapState.CreateInteractivePending(
                        Guid.CreateVersion7(), DeploymentMode.SingleTenant, factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime));
            }
            if (state == "superseded")
                bootstrap.Supersede(Guid.CreateVersion7(), expected.ProviderKind, DeploymentMode.MultiTenant,
                    8, new string('c', 64), Fingerprint, factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
            if (state == "no-tenant") await TenantScenarioSeed.RetireAsync(db, tenant);
            if (state == "wrong-tenant") db.Tenants.Add(new Event.Api.IntegrationTests.Builders.TenantBuilder()
                .WithId(boundTenantId).WithStatus(TenantStatusEnum.Provisioning).Build());
            if (state == "suspended") tenant.TenantStatusId = (int)TenantStatusEnum.Suspended;
            if (state == "archived") tenant.TenantStatusId = (int)TenantStatusEnum.Archived;
            await db.SaveChangesAsync();
        }
        DatabaseCounts before = await ReadCountsAsync(factory);
        using var request = factory.CreateSyncRequest(
            ("sub", ExpectedSubject), ("iss", ExpectedIssuer), ("email", "configured-admin@example.test"));
        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(before);

        await using var nativeScope = factory.Services.CreateAsyncScope();
        nativeScope.ServiceProvider.GetRequiredService<ITenantContextAccessor>().SetTenant(boundTenantId);
        var native = await nativeScope.ServiceProvider.GetRequiredService<ICommandHandler<SyncUserCommand, BaseCommandResponse<Guid>>>()
            .ExecuteAsync(new SyncUserCommand
            {
                AccountKey = expected,
                UserDto = new UserDto
                {
                    Email = "configured-admin@example.test",
                    AuthProvider = "keycloak",
                    FirstName = "Configured",
                    LastName = "Administrator"
                }
            });
        await Assert.That(native.IsSuccess).IsFalse();
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(before);
    }

    [Test]
    public async Task SyncUser_AnonymousCannotClaimOrCreateSession()
    {
        var expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject);
        await using var factory = new ConfiguredClaimFactory(expected);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);
        DatabaseCounts before = await ReadCountsAsync(factory);
        using var response = await client.PostAsync(SyncRoute, null);
        await Assert.That(response.IsSuccessStatusCode).IsFalse();
        await Assert.That(response.Headers.Contains("Set-Cookie")).IsFalse();
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(before);
    }

    [Test]
    public async Task SyncUser_CompletedClaimDoesNotAdmitAnotherIdentityOrAnotherTenant()
    {
        var expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject);
        await using var factory = new ConfiguredClaimFactory(expected);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);
        using var completionRequest = factory.CreateSyncRequest(("sub", ExpectedSubject), ("iss", ExpectedIssuer));
        using var completed = await client.SendAsync(completionRequest);
        await Assert.That(completed.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await using (var db = await factory.CreateSeedContextAsync())
        {
            db.Tenants.Add(new Event.Api.IntegrationTests.Builders.TenantBuilder()
                .WithSlug("other-private").WithStatus(TenantStatusEnum.Provisioning).Build());
            await db.SaveChangesAsync();
        }
        await factory.Services.GetRequiredService<ITenantSlugCache>().RefreshAsync();
        DatabaseCounts before = await ReadCountsAsync(factory);
        using var attackerRequest = factory.CreateSyncRequest(CreateAttackClaims("email"));
        using var attacker = await client.SendAsync(attackerRequest);
        await Assert.That(attacker.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await AssertDeniedSessionAsync(factory, client, CreateAttackClaims("email"));
        foreach (string? slug in new string?[] { "other-private", "unknown-tenant", null })
        {
            using var request = factory.CreateSyncRequest(("sub", ExpectedSubject), ("iss", ExpectedIssuer));
            request.Headers.Remove("X-Tenant-Slug");
            if (slug is not null) request.Headers.Add("X-Tenant-Slug", slug);
            using var response = await client.SendAsync(request);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        }
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(before);
    }

    [Test]
    public async Task SyncUser_IdempotencyKeyCannotReplayRemovedAccountBinding()
    {
        var expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(ExpectedIssuer, ExpectedSubject);
        await using var factory = new ConfiguredClaimFactory(expected);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory);
        string key = Guid.CreateVersion7().ToString();
        using var firstRequest = factory.CreateSyncRequest(("sub", ExpectedSubject), ("iss", ExpectedIssuer));
        firstRequest.Headers.Add("Idempotency-Key", key);
        using var first = await client.SendAsync(firstRequest);
        await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await using (var db = await factory.CreateSeedContextAsync())
        {
            await Assert.That(await db.Set<IdempotencyRecord>().CountAsync()).IsEqualTo(0);
            db.UserExternalLogins.Remove(await db.UserExternalLogins.SingleAsync());
            await db.SaveChangesAsync();
        }
        DatabaseCounts before = await ReadCountsAsync(factory);
        using var retryRequest = factory.CreateSyncRequest(("sub", ExpectedSubject), ("iss", ExpectedIssuer));
        retryRequest.Headers.Add("Idempotency-Key", key);
        using var retry = await client.SendAsync(retryRequest);
        await Assert.That(retry.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(retry.Headers.Contains("X-Idempotency-Replay")).IsFalse();
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(before);
    }

    [Test]
    [Arguments(TenantStatusEnum.Provisioning, HttpStatusCode.NotFound)]
    [Arguments(TenantStatusEnum.Active, HttpStatusCode.MethodNotAllowed)]
    public async Task GetStatus_ConfiguredPending_IsStableGetOnlyAndValueFree(
        TenantStatusEnum tenantStatus, HttpStatusCode rejectedWrite)
    {
        ProviderAccountKey expected = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(
            ExpectedIssuer,
            ExpectedSubject);
        await using var factory = new ConfiguredClaimFactory(expected);
        using var client = factory.CreateClient();
        await SeedPendingAsync(factory, tenantStatus: tenantStatus);

        using HttpResponseMessage response = await client.GetAsync(StatusRoute);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        JsonElement root = body.RootElement;

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(root.GetProperty("state").GetString()).IsEqualTo("ConfiguredAdministratorPending");
        await Assert.That(root.GetProperty("mode").GetString()).IsEqualTo("ConfiguredAdministrator");
        await Assert.That(root.GetProperty("provider").GetString()).IsEqualTo("Keycloak");
        await Assert.That(root.GetProperty("generation").GetInt64()).IsEqualTo(7L);
        string[] relations = root.GetProperty("_links")
            .EnumerateObject()
            .Select(property => property.Name)
            .ToArray();
        await Assert.That(relations).IsEquivalentTo(["self"]);

        string serialized = root.GetRawText();
        await Assert.That(serialized).DoesNotContain(ExpectedIssuer);
        await Assert.That(serialized).DoesNotContain(ExpectedSubject);
        await Assert.That(serialized).DoesNotContain("configured-admin@example.test");
        await Assert.That(serialized).DoesNotContain(Fingerprint);

        using HttpResponseMessage post = await client.PostAsJsonAsync(StatusRoute, new
        {
            issuer = ExpectedIssuer,
            subject = ExpectedSubject
        });
        // An unmatched write stays concealed until the tenant is public.
        await Assert.That(post.StatusCode).IsEqualTo(rejectedWrite);
        await Assert.That(await ReadCountsAsync(factory)).IsEqualTo(new DatabaseCounts(0, 0, 0, 0, 0, 0));
        await Assert.That((await ReadCountsAsync(factory)).Users).IsEqualTo(0);
    }

    private static (string Type, string Value)[] CreateAttackClaims(string attack)
    {
        if (attack == "unrelated-visitor")
            return [("sub", "visitor-subject"), ("iss", ExpectedIssuer), ("email", "visitor@example.test")];

        var claims = new List<(string Type, string Value)>
        {
            ("sub", attack is "wrong-issuer" or "nonmatching-provider" ? ExpectedSubject : "attacker-subject"),
            ("iss", attack == "wrong-issuer"
                ? "https://other.example.test/realms/ISLAMU"
                : attack == "nonmatching-provider" ? "https://accounts.google.com"
                : attack == "realm-only-issuer" ? "ISLAMU" : ExpectedIssuer),
            ("idp", attack == "nonmatching-provider" ? "google" : "keycloak"),
            ("email", "configured-admin@example.test"),
            ("preferred_username", ExpectedSubject),
            ("roles", "instance-admin"),
            ("sid", ExpectedSubject),
            ("handle", ExpectedSubject)
        };

        if (attack == "session-id")
        {
            claims.RemoveAll(claim => claim.Type == "sub");
            claims.Add(("name", "attacker"));
        }

        if (attack is "subject-case" or "subject-whitespace")
        {
            claims.RemoveAll(claim => claim.Type == "sub");
            claims.Add(("sub", attack == "subject-case" ? ExpectedSubject.ToUpperInvariant() : ExpectedSubject + " "));
        }
        return [.. claims];
    }

    private static async Task AssertPrivateSessionAsync(ConfiguredClaimFactory factory, HttpClient client, string issuer)
    {
        foreach (string path in new[] { "/api/user", "/api/user/admin-authority", "/api/PublicExperience/settings", "/api/Event" })
        {
            using var request = factory.CreateSyncRequest(("sub", ExpectedSubject), ("iss", issuer));
            request.Method = HttpMethod.Get;
            request.RequestUri = new Uri(path, UriKind.Relative);
            using var response = await client.SendAsync(request);
            await Assert.That(response.StatusCode).IsEqualTo(path.StartsWith("/api/user", StringComparison.Ordinal)
                ? HttpStatusCode.OK : HttpStatusCode.NotFound);
            await Assert.That(response.Headers.CacheControl?.NoStore).IsTrue();
        }
    }

    private static async Task AssertDeniedSessionAsync(ConfiguredClaimFactory factory, HttpClient client, (string Type, string Value)[] claims)
    {
        foreach (string path in new[] { "/api/user", "/api/user/admin-authority", "/api/PublicExperience/settings" })
        {
            using var request = factory.CreateSyncRequest(claims);
            request.Method = HttpMethod.Get;
            request.RequestUri = new Uri(path, UriKind.Relative);
            using var response = await client.SendAsync(request);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        }
    }


    private static async Task SeedPendingAsync(ConfiguredClaimFactory factory,
        AuthenticationProviderKind provider = AuthenticationProviderKind.Keycloak,
        TenantStatusEnum tenantStatus = TenantStatusEnum.Provisioning,
        DeploymentMode mode = DeploymentMode.MultiTenant)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        if (!factory.NativePostgreSql)
        {
            await scope.ServiceProvider.GetRequiredService<EmbeddedPrivacyErasureAuthorityStorage>().EnsureReadyAsync();
            await using var authority = await scope.ServiceProvider
                .GetRequiredService<IDbContextFactory<EmbeddedPrivacyErasureAuthorityDbContext>>().CreateDbContextAsync();
            await authority.Database.MigrateAsync();
        }
        await using var db = await factory.CreateSeedContextAsync();
        db.Tenants.Add(new Event.Api.IntegrationTests.Builders.TenantBuilder()
            .WithId(Explore.Domain.Constants.PlatformDefaults.DefaultTenantId)
            .WithSlug("configured-bootstrap")
            .WithStatus(tenantStatus)
            .Build());
        db.InstanceBootstrapStates.Add(InstanceBootstrapState.CreateConfiguredAdministratorPending(
            Guid.CreateVersion7(),
            provider,
            mode,
            7,
            new string('b', 64),
            Fingerprint,
            factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync();
        await factory.Services.GetRequiredService<ITenantSlugCache>().RefreshAsync();
    }

    private static async Task<DatabaseCounts> ReadCountsAsync(ConfiguredClaimFactory factory)
    {
        await using var db = await factory.CreateSeedContextAsync();
        return new DatabaseCounts(
            await db.Users.CountAsync(),
            await db.UserExternalLogins.CountAsync(),
            await db.PlatformUserRoles.CountAsync(),
            await db.InstanceBootstrapStates.CountAsync(state => state.Status == InstanceBootstrapStatus.Completed),
            await db.Actors.CountAsync(),
            await db.Set<UserAuthenticationToken>().CountAsync());
    }

    private sealed record DatabaseCounts(int Users, int ExternalLogins, int PlatformRoles, int CompletedStates,
        int Actors, int AuthenticationTokens);

    private sealed class ConfiguredClaimFactory(
        ProviderAccountKey expectedAccount,
        IJwtAuthorityRefreshNotifier? notifier = null,
        IConfiguredAdministratorBootstrapProvider? configuredProvider = null,
        Guid? boundTenantId = null,
        PostgreSqlContainerFixture? postgres = null)
        : AuthenticatedWebApplicationFactory(postgres)
    {
        public bool NativePostgreSql { get; } = postgres is not null;
        protected override bool UsesPostgreSqlContainer => NativePostgreSql;
        private readonly TestPrivacyIdentityFenceKeyProvider _identityFenceKeys = new();
        private readonly TestOidcAuthority _issuer = new(ExpectedIssuer);

        public HttpRequestMessage CreateSyncRequest(params (string Type, string Value)[] claims)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, SyncRoute);
            request.Headers.Add("X-Tenant-Slug", "configured-bootstrap");
            string issuer = claims.Single(claim => claim.Type == "iss").Value;
            var subject = claims.Where(claim => claim.Type != "iss")
                .Select(claim => new Claim(claim.Type, claim.Value)).Append(new Claim("typ", "Bearer"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                _issuer.Issue(Services.GetRequiredService<TimeProvider>(), subject, issuer));
            return request;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            AdditionalConfiguration["Testing:UseRealDatabase"] = "true";
            AdditionalConfiguration["Authentication:CredentialAuthority"] = "keycloak";
            AdditionalConfiguration["Keycloak:Authority"] = ExpectedIssuer;
            AdditionalConfiguration["Keycloak:MetadataAddress"] = ExpectedIssuer + "/.well-known/openid-configuration";
            AdditionalConfiguration["Keycloak:ClientId"] = "bootstrap-browser-client";
            if (!NativePostgreSql)
            {
                AdditionalConfiguration["PrivacyErasure:Authority:Topology"] = "EmbeddedSqlite";
                AdditionalConfiguration["PrivacyErasureAuthorityEmbedded:Path"] = _identityFenceKeys.AuthorityPath;
            }
            if (boundTenantId.HasValue)
                AdditionalConfiguration["Deployment:DefaultTenantId"] = boundTenantId.Value.ToString();
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                _issuer.RegisterWithProductionSchemes(services);
                services.RemoveAll<IPrivacyIdentityFenceKeyProvider>();
                services.AddSingleton<IPrivacyIdentityFenceKeyProvider>(_identityFenceKeys);
                services.RemoveAll<IConfiguredAdministratorBootstrapProvider>();
                services.AddSingleton<IConfiguredAdministratorBootstrapProvider>(
                    configuredProvider ?? new ExactConfiguredProvider(expectedAccount));
                if (notifier is not null)
                {
                    services.RemoveAll<IJwtAuthorityRefreshNotifier>();
                    services.AddSingleton(notifier);
                }
            });
        }


        public override async ValueTask DisposeAsync()
        {
            try { await base.DisposeAsync(); }
            finally
            {
                _issuer.Dispose();
                _identityFenceKeys.Dispose();
            }
        }
    }

    private sealed class FailFirstJwtAuthorityRefreshNotifier : IJwtAuthorityRefreshNotifier
    {
        public int CallCount { get; private set; }

        public Task ReloadAsync(CancellationToken ct = default)
        {
            CallCount++;
            return CallCount == 1
                ? Task.FromException(new InvalidOperationException("Injected post-commit effect failure."))
                : Task.CompletedTask;
        }
    }

    private sealed class ExactConfiguredProvider(ProviderAccountKey expectedAccount, DeploymentMode mode = DeploymentMode.MultiTenant)
        : IConfiguredAdministratorBootstrapProvider
    {
        public Action? BeforeBinding { get; set; }

        public Task<ConfiguredAdministratorBootstrapBinding?> GetVerifiedBindingAsync(
            ProviderAccountKey authenticatedAccount,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BeforeBinding?.Invoke();
            ConfiguredAdministratorBootstrapBinding? binding = authenticatedAccount == expectedAccount
                ? new ConfiguredAdministratorBootstrapBinding(
                    expectedAccount,
                    7,
                    Fingerprint,
                    new CompleteInstanceOnboardingRequest
                    {
                        DeploymentMode = mode,
                        SiteProfile = new SelfHostOnboardingProfileDto { SiteName = "Integration Instance" },
                        AdministrationAccessMode = CompleteInstanceOnboardingRequest.EmbeddedAdministrationAccess
                    },
                    new ConfiguredAdministratorProfile(
                        "configured-admin@example.test",
                        "Configured",
                        "Administrator"))
                : null;
            return Task.FromResult(binding);
        }
    }

    private sealed class RevocableConfiguredProvider(ProviderAccountKey expectedAccount)
        : IConfiguredAdministratorBootstrapProvider
    {
        private readonly ExactConfiguredProvider _inner = new(expectedAccount);

        private bool _retired;
        public bool ObservedAfterRetirement { get; private set; }

        public void Retire() => _retired = true;

        public Task<ConfiguredAdministratorBootstrapBinding?> GetVerifiedBindingAsync(
            ProviderAccountKey authenticatedAccount,
            CancellationToken cancellationToken = default)
        {
            if (!_retired) return _inner.GetVerifiedBindingAsync(authenticatedAccount, cancellationToken);
            ObservedAfterRetirement = true;
            return Task.FromResult<ConfiguredAdministratorBootstrapBinding?>(null);
        }
    }
}
