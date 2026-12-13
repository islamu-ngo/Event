using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Event.Api.IntegrationTests.Builders;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.Authentication.Atproto.Requests.Commands;
using Explore.Application.Features.Authentication.Local.Models;
using Explore.Application.Models;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.ValueObjects;
using Explore.Application.Contracts.Operations;
using Explore.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Event.API.IntegrationTests.Authentication;

[ClassDataSource<AtprotoSoleProviderFixture>(Shared = SharedType.PerAssembly)]
[NotInParallel("SecurityInfra")]
public sealed class AtprotoSoleProviderInvariantTests(
    AtprotoSoleProviderFixture fixture)
{
    [Test]
    [Arguments(null, false)]
    [Arguments(TenantStatusEnum.Provisioning, false)]
    [Arguments(TenantStatusEnum.Suspended, false)]
    [Arguments(TenantStatusEnum.Archived, false)]
    [Arguments(TenantStatusEnum.Purged, false)]
    [Arguments(TenantStatusEnum.Active, true)]
    [Arguments(TenantStatusEnum.Active, false)]
    public async Task UnlinkedDidWithoutSignedBridgeCannotCreateAccount(
        TenantStatusEnum? tenantStatus, bool foreignTenant)
    {
        await fixture.ResetDatabaseAsync();
        // Even a published target tenant cannot authorize a command without its signed bridge.
        await fixture.SeedVisitorSignupAsync(tenantStatus,
            foreignTenant ? Guid.CreateVersion7() : PlatformDefaults.DefaultTenantId);
        await using AsyncServiceScope scope = fixture.Factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<ICommandHandler<BootstrapAtprotoSessionCommand, AtprotoSessionBootstrapResult>>();
        AtprotoDid did = AtprotoDid.Parse(
            $"did:plc:{Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()}");

        AtprotoSessionBootstrapResult result = await handler.ExecuteAsync(
            CreateBootstrapCommand(did), CancellationToken.None);

        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.FailureCode).IsEqualTo("account_not_linked");
        await Assert.That(result.UserId).IsNull();
        await Assert.That(result.ActorId).IsNull();
        await Assert.That(result.ParticipationId).IsNull();
        await Assert.That(result.Token is null).IsTrue();
        await using ExploreDbContext dbContext = fixture.Factory.CreateMigratorContext();
        await Assert.That(await dbContext.Users.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.UserPii.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.Actors.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.UserExternalLogins.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.AtprotoIdentities.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.TenantUsers.IgnoreQueryFilters().CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.PlatformUserRoles.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.TenantUserRoleGrants.IgnoreQueryFilters().CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.LocalIdentityUsers.CountAsync()).IsEqualTo(0);
        await Assert.That(fixture.PersistedAtprotoSessionCount).IsEqualTo(0);
    }

    [Test]
    public async Task LocalCredentialEndpointsRejectWithoutCreatingPasswordRecords()
    {
        await fixture.ResetDatabaseAsync();
        string password = CreateOpaqueValue();
        string email =
            $"{Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()}@example.test";

        HttpResponseMessage login = await fixture.Client.PostAsJsonAsync(
            "/api/auth/local/login",
            new LocalAuthRequestDto(email, password));
        HttpResponseMessage registration = await fixture.Client.PostAsJsonAsync(
            "/api/auth/local/register",
            new
            {
                Email = email,
                Password = password,
                FirstName = "Test",
                LastName = "Administrator"
            });

        await Assert.That(login.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(registration.StatusCode)
            .IsEqualTo(HttpStatusCode.NotFound);

        await using ExploreDbContext dbContext = fixture.Factory.CreateMigratorContext();
        await Assert.That(await dbContext.LocalIdentityUsers.CountAsync())
            .IsEqualTo(0);
        await Assert.That(fixture.PersistedAtprotoSessionCount)
            .IsEqualTo(0);
    }

    private static BootstrapAtprotoSessionCommand CreateBootstrapCommand(
        AtprotoDid did) =>
        new(
            did,
            "https://pds.example.test/",
            "test-oauth-key",
            AtprotoSubjectClassification.Person,
            RandomNumberGenerator.GetBytes(64));

    private static string CreateOpaqueValue() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
}

public sealed class AtprotoSoleProviderFixture : PostgreSqlApiFixtureBase
{
    private readonly TestAtprotoOAuthSecurityGateway _securityGateway = new();
    private readonly TestAtprotoSessionTokenIssuer _tokenIssuer = new();

    public int PersistedAtprotoSessionCount =>
        _securityGateway.PersistedSessionCount;

    public async Task SeedVisitorSignupAsync(TenantStatusEnum? tenantStatus, Guid? tenantId = null)
    {
        if (tenantStatus is not { } status)
            return;

        await using ExploreDbContext dbContext = Factory.CreateMigratorContext();
        dbContext.Tenants.Add(new TenantBuilder()
            .WithId(tenantId ?? PlatformDefaults.DefaultTenantId)
            .WithSlug("default")
            .WithStatus(status)
            .Build());
        await dbContext.SaveChangesAsync();
    }

    public new async Task ResetDatabaseAsync()
    {
        _securityGateway.Reset();
        await base.ResetDatabaseAsync();
    }

    protected override Dictionary<string, string?> GetAdditionalConfiguration() =>
        new()
        {
            ["Testing:HostProfile"] = TestHostProfile.RealRuntime,
            ["RateLimiting:DisableInTesting"] = "true",
            ["Authentication:CredentialAuthority"] = "none",
            ["Authentication:Atproto:Enabled"] = "true",
            ["Atproto:PublicUrl"] = "https://events.example.test",
        };

    protected override void ConfigureAdditionalTestServices(
        IServiceCollection services)
    {
        services.RemoveAll<IAtprotoOAuthSecurityGateway>();
        services.RemoveAll<IAtprotoSessionTokenIssuer>();
        services.AddSingleton<IAtprotoOAuthSecurityGateway>(_securityGateway);
        services.AddSingleton<IAtprotoSessionTokenIssuer>(_tokenIssuer);
    }
}

internal sealed class TestAtprotoOAuthSecurityGateway
    : IAtprotoOAuthSecurityGateway
{
    private int _persistedSessionCount;

    public int PersistedSessionCount =>
        Volatile.Read(ref _persistedSessionCount);

    public void Reset()
    {
        Interlocked.Exchange(ref _persistedSessionCount, 0);
    }

    public Task<AtprotoOAuthVerificationResult> VerifyAsync(
        AtprotoOAuthVerificationInput request,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(AtprotoOAuthVerificationResult.Verified(
            new AtprotoVerifiedOAuthSession(
                request.ExpectedDid,
                "verified.example.test",
                request.ExpectedPdsUri,
                request.OAuthClientKeyId,
                request.OAuthSessionPayload)));
    }

    public Task<AtprotoPreparedOAuthSession> PreparePersistenceAsync(
        AtprotoVerifiedOAuthSession verifiedSession,
        Guid tenantId,
        Guid userId,
        CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Rejected sign-in reached session preparation.");

    public Task PersistPreparedAsync(
        AtprotoPreparedOAuthSession preparedSession,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _persistedSessionCount);
        return Task.CompletedTask;
    }

    public Task<AtprotoCurrentOAuthSession?> GetCurrentAsync(
        AtprotoCurrentSessionIdentity identity,
        CancellationToken cancellationToken) =>
        Task.FromResult<AtprotoCurrentOAuthSession?>(null);

    public Task<AtprotoOAuthRefreshResult> RefreshAsync(
        AtprotoCurrentSessionIdentity identity,
        CancellationToken cancellationToken) =>
        Task.FromResult(AtprotoOAuthRefreshResult.ReauthenticationRequired());

    public Task<AtprotoSessionRevocationResult> RevokeCurrentAsync(
        AtprotoCurrentSessionIdentity identity,
        CancellationToken cancellationToken) =>
        Task.FromResult(new AtprotoSessionRevocationResult(
            AtprotoSessionRevocationOutcome.Revoked));
}

internal sealed class TestAtprotoSessionTokenIssuer
    : IAtprotoSessionTokenIssuer
{
    public Task<AtprotoIssuedSessionToken> IssueAsync(
        Guid userId,
        Guid tenantId,
        AtprotoDid did,
        CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Rejected sign-in reached token issuance.");
}

internal sealed class TestConfiguredAdministratorBootstrapProvider
    : IConfiguredAdministratorBootstrapProvider
{
    private ProviderAccountKey? _expectedAccount;
    private readonly string _profileEmail = $"{Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()}@example.test";
    public Action? BeforeBindingRead { get; set; }

    public long Generation { get; set; } = 9;
    public string ConfigurationFingerprint { get; } =
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
            .ToLowerInvariant();
    public string IdentityFingerprint { get; set; } =
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
            .ToLowerInvariant();

    public void Configure(AtprotoDid did) =>
        _expectedAccount =
            PlatformIdentityPrincipalExtensions.CreateAtprotoAccountKey(did);

    public Task<ConfiguredAdministratorBootstrapBinding?> GetVerifiedBindingAsync(
        ProviderAccountKey authenticatedAccount,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BeforeBindingRead?.Invoke();
        ConfiguredAdministratorBootstrapBinding? binding =
            _expectedAccount is { } expected
            && authenticatedAccount == expected
                ? new ConfiguredAdministratorBootstrapBinding(
                    expected,
                    Generation,
                    IdentityFingerprint,
                    new CompleteInstanceOnboardingRequest
                    {
                        DeploymentMode = DeploymentMode.MultiTenant,
                        SiteProfile = new SelfHostOnboardingProfileDto
                        {
                            SiteName = "AT Protocol Test Instance",
                        },
                        AdministrationAccessMode =
                            CompleteInstanceOnboardingRequest
                                .EmbeddedAdministrationAccess,
                    },
                    new ConfiguredAdministratorProfile(
                        _profileEmail,
                        "Configured",
                        "Administrator"))
                : null;
        return Task.FromResult(binding);
    }
}
