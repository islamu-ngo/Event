using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Authentication;
using Explore.Application.Configuration;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.Features.Authentication.Atproto.Handlers.Commands;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.Authentication.Atproto.Requests.Commands;
using Explore.Application.Features.Authentication.Atproto.Services;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.ValueObjects;
using Explore.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Event.Api.IntegrationTests.Features;

[NotInParallel("AuthenticatedApiFixture")]
[ClassDataSource<AuthenticatedApiTestFixture>(Shared = SharedType.PerAssembly)]
public class UserExternalLoginIntegrationTests
{
    private readonly AuthenticatedApiTestFixture _fixture;
    private TimeProvider Clock => _fixture.Factory.Services.GetRequiredService<TimeProvider>();

    public UserExternalLoginIntegrationTests(AuthenticatedApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Test]
    public async Task SyncUser_GoogleVerifiedEmail_ShouldAutoMatchExistingUserAndCreateGoogleLink()
    {
        await using var runtime = new RealRuntimeApiFixture();
        await runtime.InitializeAsync();
        await runtime.ResetWithActiveDefaultTenantAsync();
        var existingUserId = Guid.NewGuid();
        string email = $"shared-{Guid.CreateVersion7():N}@example.test";
        await using (var seed = runtime.Factory.CreateMigratorContext())
        {
            DateTime now = runtime.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            seed.Users.Add(new User
            {
                Id = existingUserId,
                Pii = new UserPii { Email = email, FirstName = "Shared", LastName = "User" },
                CreatedAt = now
            });
            var priorBinding = new UserExternalLogin
            {
                Id = Guid.CreateVersion7(),
                UserId = existingUserId,
                User = null!,
                AuthenticationProviderId = (int)AuthenticationProviderKind.Keycloak,
                AuthenticationProvider = null!,
                ProviderKey = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(
                    "https://identity.example.test/realms/previous", Guid.CreateVersion7().ToString("N")).Value,
                CreatedAt = now
            };
            var claim = UserIdentityEmailClaim.Create(existingUserId, email);
            seed.UserExternalLogins.Add(priorBinding);
            seed.UserIdentityEmailClaims.Add(claim);
            seed.UserIdentityEmailEvidence.Add(UserIdentityEmailEvidence.Create(
                existingUserId, claim.Id, priorBinding.Id, now));
            await seed.SaveChangesAsync();
        }
        var correlation = runtime.Factory.Services.GetRequiredService<IOptions<IdentityCorrelationOptions>>().Value;
        var originalIssuers = correlation.TrustedIssuers;
        correlation.TrustedIssuers = ["https://accounts.google.com"];

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/user/sync");
        request.Headers.Add(TestAuthHandler.AuthHeaderName,
            CreateCustomAuthHeader(
                ("sub", "google-sub-123"),
                ("iss", "https://accounts.google.com"),
                ("name", "Shared User"),
                ("email", email),
                ("given_name", "Shared"),
                ("family_name", "User"),
                ("preferred_username", "shared.user"),
                ("email_verified", "true"),
                ("idp", "google")));

        HttpResponseMessage response;
        try
        {
            response = await runtime.Client.SendAsync(request);
        }
        finally
        {
            correlation.TrustedIssuers = originalIssuers;
        }
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK)
            .Because(await response.Content.ReadAsStringAsync());

        var body = await response.Content.ReadFromJsonAsync<BaseCommandResponse<Guid>>();
        await Assert.That(body).IsNotNull();
        await Assert.That(body!.IsSuccess).IsTrue();
        await Assert.That(body.Id).IsEqualTo(existingUserId);

        await using var dbContext = runtime.Factory.CreateMigratorContext();
        string providerKey = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(
            "https://accounts.google.com",
            "google-sub-123").Value;
        var googleLink = await dbContext.UserExternalLogins
            .SingleOrDefaultAsync(x =>
                x.AuthenticationProviderId == (int)AuthenticationProviderKind.Google
                && x.ProviderKey == providerKey);
        await Assert.That(googleLink).IsNotNull();
        await Assert.That(googleLink!.UserId).IsEqualTo(existingUserId);
        var evidence = await dbContext.UserIdentityEmailEvidence
            .SingleAsync(value => value.ExternalLoginId == googleLink.Id);
        await Assert.That(evidence.IsActive).IsTrue();
        await Assert.That(evidence.UserId).IsEqualTo(existingUserId);
        await Assert.That(await dbContext.UserIdentityEmailClaims
            .AnyAsync(value => value.Id == evidence.ClaimId
                && value.UserId == existingUserId && value.NormalizedEmail == email)).IsTrue();
    }

    [Test]
    public async Task SyncUser_AmbientAtprotoClaimsWithoutExplicitLink_ShouldReturnUnauthorized()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/user/sync");
        request.Headers.Add(TestAuthHandler.AuthHeaderName,
            CreateCustomAuthHeader(
                ("sub", "did:plc:abc123"),
                ("name", "ATProto User"),
                ("preferred_username", "did:plc:abc123"),
                ("idp", "atproto")));

        var response = await _fixture.Client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task SyncUser_AmbientAtprotoClaimsWithExistingLink_ShouldReturnUnauthorized()
    {
        var existingUserId = Guid.NewGuid();
        await EnsureUserExistsAsync(existingUserId, "linked@example.com");
        await SeedExternalLoginAsync(existingUserId, "atproto", "did:plc:linked123");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/user/sync");
        request.Headers.Add(TestAuthHandler.AuthHeaderName,
            CreateCustomAuthHeader(
                ("sub", "did:plc:linked123"),
                ("name", "AT Linked"),
                ("preferred_username", "did:plc:linked123"),
                ("idp", "atproto")));

        var response = await _fixture.Client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task BootstrapAtprotoSession_WhenGatewayReturnsDifferentDid_FailsBeforeClaimOrWrites()
    {
        AtprotoDid expectedDid = AtprotoDid.Parse($"did:plc:{Guid.NewGuid():N}");
        AtprotoDid substitutedDid = AtprotoDid.Parse($"did:plc:{Guid.NewGuid():N}");
        var gateway = Substitute.For<IAtprotoOAuthSecurityGateway>();
        gateway.VerifyAsync(Arg.Any<AtprotoOAuthVerificationInput>(), Arg.Any<CancellationToken>())
            .Returns(AtprotoOAuthVerificationResult.Verified(new AtprotoVerifiedOAuthSession(
                substitutedDid,
                "substituted.example.test",
                new Uri("https://pds.example.test"),
                "oauth-key",
                new byte[] { 1 })));
        var claimAdministratorHandler = Substitute.For<ICommandHandler<ClaimConfiguredInstanceAdministratorCommand, BaseCommandResponse<Guid>>>();
        claimAdministratorHandler.ExecuteAsync(Arg.Any<ClaimConfiguredInstanceAdministratorCommand>(), Arg.Any<CancellationToken>())
            .Returns(BaseCommandResponse.Failure<Guid>("claim_rejected", "Claim rejected."));
        var logins = Substitute.For<IUserExternalLoginRepository>();
        var tokenIssuer = Substitute.For<IAtprotoSessionTokenIssuer>();
        using var scope = _fixture.Factory.Services.CreateScope();
        BootstrapAtprotoSessionCommandHandler handler = CreateAtprotoHandler(
            scope.ServiceProvider,
            gateway,
            tokenIssuer,
            claimAdministratorHandler,
            logins,
            out _);

        AtprotoSessionBootstrapResult result = await handler.ExecuteAsync(
            CreateBootstrapCommand(expectedDid),
            CancellationToken.None);

        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.FailureCode).IsEqualTo("pds_identity_mismatch");
        await claimAdministratorHandler.DidNotReceiveWithAnyArgs().ExecuteAsync(default(ClaimConfiguredInstanceAdministratorCommand)!, default);
        await logins.DidNotReceiveWithAnyArgs().GetByProviderAndKey(default!);
        await gateway.DidNotReceiveWithAnyArgs().PreparePersistenceAsync(default!, default, default, default);
        await gateway.DidNotReceiveWithAnyArgs().PersistPreparedAsync(default!, default);
        await tokenIssuer.DidNotReceiveWithAnyArgs().IssueAsync(default, default, default!, default);
    }

    [Test]
    public async Task BootstrapAtprotoSession_ConcurrentFirstClaim_RereadsAfterClaimAndPreservesOrdering()
    {
        AtprotoDid did = AtprotoDid.Parse($"did:plc:{Guid.NewGuid():N}");
        Guid userId = Guid.CreateVersion7();
        var events = new List<string>();
        var currentAttempt = new AsyncLocal<string>();
        var readsByAttempt = new ConcurrentDictionary<string, int>();
        object eventLock = new();
        void Record(string value)
        {
            lock (eventLock)
            {
                events.Add($"{currentAttempt.Value}:{value}");
            }
        }

        var bothVerified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int verifications = 0;
        var gateway = Substitute.For<IAtprotoOAuthSecurityGateway>();
        gateway.VerifyAsync(Arg.Any<AtprotoOAuthVerificationInput>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                Record("verify");
                // Both login attempts may verify concurrently. The original source gates serialize the reads that follow.
                if (Interlocked.Increment(ref verifications) == 2) bothVerified.TrySetResult();
                await bothVerified.Task.WaitAsync(TimeSpan.FromSeconds(5), call.Arg<CancellationToken>());
                return AtprotoOAuthVerificationResult.Verified(new AtprotoVerifiedOAuthSession(
                    did,
                    "primary.example.test",
                    new Uri("https://pds.example.test"),
                    "oauth-key",
                    new byte[] { 1 }));
            });
        gateway.PreparePersistenceAsync(
                Arg.Any<AtprotoVerifiedOAuthSession>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Record("prepare");
                return new AtprotoPreparedOAuthSession(
                    new byte[] { 2 },
                    "encryption-key",
                    1,
                    call.ArgAt<Guid>(1),
                    call.ArgAt<Guid>(2),
                    did,
                    "https://pds.example.test/",
                    "oauth-key",
                    null);
            });
        gateway.PersistPreparedAsync(Arg.Any<AtprotoPreparedOAuthSession>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Record("persist-session");
                return Task.CompletedTask;
            });

        var login = new UserExternalLogin
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            User = null!,
            AuthenticationProviderId = (int)"atproto".ParseAuthenticationProviderKind(),
            AuthenticationProvider = null!,
            ProviderKey = did.Value,
            ProviderDisplayName = "AT Protocol"
        };
        var logins = Substitute.For<IUserExternalLoginRepository>();
        int loginReads = 0;
        logins.GetByProviderAndKey(Arg.Any<ProviderAccountKey>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref loginReads);
                int attemptRead = readsByAttempt.AddOrUpdate(currentAttempt.Value!, 1, (_, count) => count + 1);
                if (attemptRead == 1)
                {
                    Record("initial-read");
                    return (UserExternalLogin?)null;
                }

                Record(attemptRead == 2 ? "post-claim-reread" : "transaction-reread");
                return login;
            });

        var claimAdministratorHandler = Substitute.For<ICommandHandler<ClaimConfiguredInstanceAdministratorCommand, BaseCommandResponse<Guid>>>();
        claimAdministratorHandler.ExecuteAsync(Arg.Any<ClaimConfiguredInstanceAdministratorCommand>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Record("claim");
                return BaseCommandResponse.Success(Guid.CreateVersion7(), "claimed");
            });
        var tokenIssuer = Substitute.For<IAtprotoSessionTokenIssuer>();
        tokenIssuer.IssueAsync(userId, Arg.Any<Guid>(), did, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Record("issue-token");
                return new AtprotoIssuedSessionToken("platform-token", Clock.GetUtcNow().AddMinutes(5));
            });

        var bootstrapReader = Substitute.For<IInstanceBootstrapStateReader>();
        bootstrapReader.GetCurrent(Arg.Any<CancellationToken>()).Returns(
            InstanceBootstrapState.CreateConfiguredAdministratorPending(
                Guid.CreateVersion7(),
                AuthenticationProviderKind.Atproto,
                DeploymentMode.MultiTenant,
                1,
                new string('a', 64),
                new string('b', 64),
                Clock.GetUtcNow().UtcDateTime));

        using var firstScope = _fixture.Factory.Services.CreateScope();
        using var secondScope = _fixture.Factory.Services.CreateScope();
        BootstrapAtprotoSessionCommandHandler first = CreateAtprotoHandler(
            firstScope.ServiceProvider,
            gateway,
            tokenIssuer,
            claimAdministratorHandler,
            logins,
            out _,
            bootstrapReader);
        BootstrapAtprotoSessionCommandHandler second = CreateAtprotoHandler(
            secondScope.ServiceProvider,
            gateway,
            tokenIssuer,
            claimAdministratorHandler,
            logins,
            out _,
            bootstrapReader);

        async Task<AtprotoSessionBootstrapResult> RunAttemptAsync(
            string name, BootstrapAtprotoSessionCommandHandler handler)
        {
            currentAttempt.Value = name;
            return await handler.ExecuteAsync(CreateBootstrapCommand(did), CancellationToken.None);
        }

        AtprotoSessionBootstrapResult[] results = await Task.WhenAll(
            RunAttemptAsync("first", first),
            RunAttemptAsync("second", second));

        await Assert.That(results.All(result => result.Success)).IsTrue();
        await Assert.That(loginReads).IsEqualTo(10);
        await claimAdministratorHandler.Received(2).ExecuteAsync(
            Arg.Any<ClaimConfiguredInstanceAdministratorCommand>(),
            Arg.Any<CancellationToken>());
        List<string> snapshot;
        lock (eventLock)
        {
            snapshot = [.. events];
        }
        foreach (string attempt in new[] { "first", "second" })
        {
            string[] expectedOrder =
            [
                "verify", "initial-read", "claim", "post-claim-reread",
                "transaction-reread", "prepare", "persist-session", "issue-token"
            ];
            int previous = -1;
            foreach (string stage in expectedOrder)
            {
                int position = snapshot.IndexOf($"{attempt}:{stage}");
                await Assert.That(position).IsGreaterThan(previous);
                previous = position;
            }
        }
    }

    [Test]
    public async Task BootstrapAtprotoSession_ExactConfiguredRetryWithLinkedLogin_ReplaysClaimBeforeSessionEffects()
    {
        AtprotoDid did = AtprotoDid.Parse($"did:plc:{Guid.NewGuid():N}");
        Guid userId = Guid.CreateVersion7();
        var login = new UserExternalLogin
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            User = null!,
            AuthenticationProviderId = (int)"atproto".ParseAuthenticationProviderKind(),
            AuthenticationProvider = null!,
            ProviderKey = did.Value,
            ProviderDisplayName = "AT Protocol"
        };
        var gateway = Substitute.For<IAtprotoOAuthSecurityGateway>();
        gateway.VerifyAsync(Arg.Any<AtprotoOAuthVerificationInput>(), Arg.Any<CancellationToken>())
            .Returns(AtprotoOAuthVerificationResult.Verified(new AtprotoVerifiedOAuthSession(
                did,
                "primary.example.test",
                new Uri("https://pds.example.test"),
                "oauth-key",
                new byte[] { 1 })));
        var logins = Substitute.For<IUserExternalLoginRepository>();
        logins.GetByProviderAndKey(Arg.Any<ProviderAccountKey>()).Returns(login);
        var claimAdministratorHandler = Substitute.For<ICommandHandler<ClaimConfiguredInstanceAdministratorCommand, BaseCommandResponse<Guid>>>();
        gateway.PreparePersistenceAsync(
                Arg.Any<AtprotoVerifiedOAuthSession>(),
                Arg.Any<Guid>(),
                userId,
                Arg.Any<CancellationToken>())
            .Returns(call => new AtprotoPreparedOAuthSession(
                new byte[] { 2 },
                "encryption-key",
                1,
                call.ArgAt<Guid>(1),
                userId,
                did,
                "https://pds.example.test/",
                "oauth-key",
                null));
        int claimAttempts = 0;
        ClaimConfiguredInstanceAdministratorCommand? lastClaim = null;
        claimAdministratorHandler.ExecuteAsync(Arg.Any<ClaimConfiguredInstanceAdministratorCommand>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                lastClaim = call.Arg<ClaimConfiguredInstanceAdministratorCommand>();
                return Interlocked.Increment(ref claimAttempts) == 1
                    ? throw new InvalidOperationException("Injected post-commit effect failure.")
                    : BaseCommandResponse.Success(Guid.CreateVersion7(), "reconciled");
            });
        var bootstrapReader = Substitute.For<IInstanceBootstrapStateReader>();
        bootstrapReader.GetCurrent(Arg.Any<CancellationToken>()).Returns(
            InstanceBootstrapState.CreateConfiguredAdministratorPending(
                Guid.CreateVersion7(),
                AuthenticationProviderKind.Atproto,
                DeploymentMode.MultiTenant,
                1,
                new string('a', 64),
                new string('b', 64),
                Clock.GetUtcNow().UtcDateTime));
        var tokenIssuer = Substitute.For<IAtprotoSessionTokenIssuer>();
        tokenIssuer.IssueAsync(userId, Arg.Any<Guid>(), did, Arg.Any<CancellationToken>())
            .Returns(new AtprotoIssuedSessionToken("platform-token", Clock.GetUtcNow().AddMinutes(5)));
        using var scope = _fixture.Factory.Services.CreateScope();
        BootstrapAtprotoSessionCommandHandler handler = CreateAtprotoHandler(
            scope.ServiceProvider,
            gateway,
            tokenIssuer,
            claimAdministratorHandler,
            logins,
            out _,
            bootstrapReader);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.ExecuteAsync(CreateBootstrapCommand(did), CancellationToken.None));
        AtprotoSessionBootstrapResult retry = await handler.ExecuteAsync(
            CreateBootstrapCommand(did),
            CancellationToken.None);

        await Assert.That(retry.Success).IsTrue();
        await Assert.That(claimAttempts).IsEqualTo(2);
        await Assert.That(lastClaim).IsNotNull();
        await Assert.That(lastClaim!.AuthenticatedAccount)
            .IsEqualTo(PlatformIdentityPrincipalExtensions.CreateAtprotoAccountKey(did));
        await Assert.That(lastClaim.UserId).IsEqualTo(userId);
    }

    [Test]
    [Arguments("unchanged")]
    [Arguments("removed")]
    [Arguments("replaced")]
    [Arguments("transferred")]
    public async Task BootstrapAtprotoSession_OrdinarySignInRequiresTheOriginalLogin(string binding)
    {
        AtprotoDid did = AtprotoDid.Parse($"did:plc:{Guid.NewGuid():N}");
        Guid userId = Guid.CreateVersion7();
        var verified = new AtprotoVerifiedOAuthSession(
            did,
            "primary.example.test",
            new Uri("https://pds.example.test"),
            "oauth-key",
            new byte[] { 1 });
        var gateway = Substitute.For<IAtprotoOAuthSecurityGateway>();
        gateway.VerifyAsync(Arg.Any<AtprotoOAuthVerificationInput>(), Arg.Any<CancellationToken>())
            .Returns(AtprotoOAuthVerificationResult.Verified(verified));
        gateway.PreparePersistenceAsync(
                verified,
                Arg.Any<Guid>(),
                userId,
                Arg.Any<CancellationToken>())
            .Returns(call => new AtprotoPreparedOAuthSession(
                new byte[] { 2 },
                "encryption-key",
                1,
                call.ArgAt<Guid>(1),
                userId,
                did,
                "https://pds.example.test/",
                "oauth-key",
                null));
        var login = new UserExternalLogin
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            User = null!,
            AuthenticationProviderId = (int)"atproto".ParseAuthenticationProviderKind(),
            AuthenticationProvider = null!,
            ProviderKey = did.Value,
            ProviderDisplayName = "AT Protocol"
        };
        var logins = Substitute.For<IUserExternalLoginRepository>();
        UserExternalLogin? current = binding switch
        {
            "unchanged" => login,
            "removed" => null,
            "replaced" or "transferred" => new UserExternalLogin
            {
                Id = binding == "replaced" ? Guid.CreateVersion7() : login.Id,
                UserId = binding == "transferred" ? Guid.CreateVersion7() : userId,
                AuthenticationProviderId = login.AuthenticationProviderId,
                ProviderKey = login.ProviderKey,
                ProviderDisplayName = login.ProviderDisplayName,
                AuthenticationProvider = null!,
                User = null!
            },
            _ => throw new ArgumentOutOfRangeException(nameof(binding))
        };
        logins.GetByProviderAndKey(Arg.Any<ProviderAccountKey>()).Returns(login, current);
        var claimAdministratorHandler = Substitute.For<ICommandHandler<ClaimConfiguredInstanceAdministratorCommand, BaseCommandResponse<Guid>>>();
        var tokenIssuer = Substitute.For<IAtprotoSessionTokenIssuer>();
        tokenIssuer.IssueAsync(userId, Arg.Any<Guid>(), did, Arg.Any<CancellationToken>())
            .Returns(new AtprotoIssuedSessionToken("platform-token", Clock.GetUtcNow().AddMinutes(5)));
        using var scope = _fixture.Factory.Services.CreateScope();
        BootstrapAtprotoSessionCommandHandler handler = CreateAtprotoHandler(
            scope.ServiceProvider,
            gateway,
            tokenIssuer,
            claimAdministratorHandler,
            logins,
            out _);

        AtprotoSessionBootstrapResult result = await handler.ExecuteAsync(
            CreateBootstrapCommand(did),
            CancellationToken.None);

        await Assert.That(result.Success).IsEqualTo(binding == "unchanged");
        if (binding != "unchanged")
        {
            await Assert.That(result.FailureCode).IsEqualTo("configured_claim_incomplete");
            await gateway.DidNotReceiveWithAnyArgs().PersistPreparedAsync(default!, default);
            await tokenIssuer.DidNotReceiveWithAnyArgs().IssueAsync(default, default, default!, default);
        }
        await claimAdministratorHandler.DidNotReceiveWithAnyArgs().ExecuteAsync(
            default(ClaimConfiguredInstanceAdministratorCommand)!,
            default);
    }

    [Test]
    public async Task BootstrapAtprotoSession_LinkedLoginIsRejectedWhenAtprotoIsDisabled()
    {
        AtprotoDid did = AtprotoDid.Parse($"did:plc:{Guid.NewGuid():N}");
        Guid userId = Guid.CreateVersion7();
        var verified = new AtprotoVerifiedOAuthSession(
            did,
            "primary.example.test",
            new Uri("https://pds.example.test"),
            "oauth-key",
            new byte[] { 1 });
        var gateway = Substitute.For<IAtprotoOAuthSecurityGateway>();
        gateway.VerifyAsync(
                Arg.Any<AtprotoOAuthVerificationInput>(),
                Arg.Any<CancellationToken>())
            .Returns(AtprotoOAuthVerificationResult.Verified(verified));
        var logins = Substitute.For<IUserExternalLoginRepository>();
        logins.GetByProviderAndKey(Arg.Any<ProviderAccountKey>())
            .Returns(new UserExternalLogin
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                User = null!,
                AuthenticationProviderId =
                    (int)AuthenticationProviderKind.Atproto,
                AuthenticationProvider = null!,
                ProviderKey = did.Value,
                ProviderDisplayName = "AT Protocol"
            });
        using var scope = _fixture.Factory.Services.CreateScope();
        BootstrapAtprotoSessionCommandHandler handler = CreateAtprotoHandler(
            scope.ServiceProvider,
            gateway,
            Substitute.For<IAtprotoSessionTokenIssuer>(),
            Substitute.For<ICommandHandler<ClaimConfiguredInstanceAdministratorCommand, BaseCommandResponse<Guid>>>(),
            logins,
            out _,
            atprotoEnabled: false);

        AtprotoSessionBootstrapResult result = await handler.ExecuteAsync(
            CreateBootstrapCommand(did),
            CancellationToken.None);

        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.FailureCode).IsEqualTo("provider_inactive");
        await gateway.DidNotReceiveWithAnyArgs()
            .PreparePersistenceAsync(default!, default, default, default);
    }

    private static BootstrapAtprotoSessionCommand CreateBootstrapCommand(AtprotoDid did) =>
        new(
            did,
            "https://pds.example.test/",
            "oauth-key",
            AtprotoSubjectClassification.Person,
            new byte[] { 1 });

    private static BootstrapAtprotoSessionCommandHandler CreateAtprotoHandler(
        IServiceProvider services,
        IAtprotoOAuthSecurityGateway gateway,
        IAtprotoSessionTokenIssuer tokenIssuer,
        ICommandHandler<ClaimConfiguredInstanceAdministratorCommand, BaseCommandResponse<Guid>> claimAdministratorHandler,
        IUserExternalLoginRepository logins,
        out IUnitOfWork unitOfWork,
        IInstanceBootstrapStateReader? bootstrapReader = null,
        bool atprotoEnabled = true)
    {
        var users = Substitute.For<IUserRepository>();
        users.GetById(Arg.Any<Guid>()).Returns(call => new User
        {
            Id = call.Arg<Guid>(),
            Pii = new UserPii
            {
                UserId = call.Arg<Guid>(),
                Email = "atproto@example.test",
                FirstName = "ATProto",
                LastName = "User"
            }
        });
        var actors = Substitute.For<IActorRepository>();
        actors.GetTrackedActorByUserId(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => new Actor
            {
                Id = Guid.CreateVersion7(),
                ActorTypeId = (int)ActorTypeEnum.User,
                ActorType = null!,
                UserId = call.ArgAt<Guid>(0),
                Pii = new ActorPii { DisplayName = "ATProto User" }
            });
        var identities = Substitute.For<IAtprotoIdentityRepository>();
        identities.GetByDid(Arg.Any<AtprotoDid>(), Arg.Any<CancellationToken>())
            .Returns((AtprotoIdentity?)null);
        identities.Create(Arg.Any<AtprotoIdentity>()).Returns(call => call.Arg<AtprotoIdentity>());
        var tenantUsers = Substitute.For<ITenantUserRepository>();
        tenantUsers.GetByTenantAndUserAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((TenantUser?)null);
        tenantUsers.CreateForExistingAccountAsync(Arg.Any<TenantUser>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            TenantUser value = call.Arg<TenantUser>();
            value.Id = Guid.CreateVersion7();
            return value;
        });
        var tenantRoles = Substitute.For<ITenantUserRoleGrantRepository>();
        tenantRoles.IsTenantAdminInCurrentTenantAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var tenants = Substitute.For<ITenantRepository>();
        tenants.GetById(PlatformDefaults.DefaultTenantId).Returns(new Tenant
        {
            Id = PlatformDefaults.DefaultTenantId,
            FullName = "ATProto tenant",
            Slug = "atproto",
            TenantStatusId = (int)TenantStatusEnum.Active,
            TenantStatus = null!
        });
        var onboarding = new AtprotoSubjectOnboardingOperation(
            logins,
            identities,
            actors,
            Substitute.For<IActorTypeRepository>(),
            tenants,
            tenantUsers,
            tenantRoles,
            Substitute.For<IOrganizationRepository>(),
            Substitute.For<IOrganizationTenantRepository>(),
            Substitute.For<IOrganizationMemberRepository>(),
            Substitute.For<IGroupRepository>(),
            Substitute.For<IGroupTenantRepository>(),
            Substitute.For<IGroupMemberRepository>(),
            Substitute.For<IActorReferenceConsolidationRepository>(),
            Substitute.For<IGenericRepository<ActorMerge, Guid>>());
        unitOfWork = new InlineUnitOfWork();
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.TenantId.Returns(PlatformDefaults.DefaultTenantId);
        var configuration = new ConfigurationBuilder().Build();
        var settings = Substitute.For<IInstanceTenantSettingsReader>();
        settings.ReadAsync(null, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns((new SystemSetting[]
            {
                new()
                {
                    SettingKey = GovernanceSettingKeys.Authentication.AtprotoLoginEnabled,
                    Value = JsonSerializer.Serialize(atprotoEnabled)
                }
            }, Array.Empty<TenantSetting>()));

        var fenceAuthority = Substitute.For<Explore.Application.Contracts.PrivacyErasure.IPrivacyIdentityFenceAuthority>();
        fenceAuthority.ExecuteEnrollmentSerializedAsync(
                Arg.Any<Func<CancellationToken, Task<AtprotoSessionBootstrapResult>>>(),
                Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<AtprotoSessionBootstrapResult>>>()(
                call.Arg<CancellationToken>()));
        var recognition = Substitute.For<Explore.Application.Contracts.Moderation.IModerationRecognitionContinuity>();
        recognition.ExecuteWithRecognitionLockAsync(
                Arg.Any<Func<CancellationToken, Task<AtprotoSessionBootstrapResult>>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<AtprotoSessionBootstrapResult>>>()(
                call.Arg<CancellationToken>()));
        recognition.MatchAndBindAsync(
                Arg.Any<Explore.Application.Contracts.Moderation.ModerationRecognitionContinuityRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(new Explore.Application.Contracts.Moderation.ModerationRecognitionContinuityResult
            {
                ActionFailure = ModerationRecognitionContinuityFailure.None,
                AdmissionFailure = ModerationRecognitionContinuityFailure.None,
                AdmissionExcluded = false,
                ActionRecoveryStaged = false,
                Actions = []
            });
        return new BootstrapAtprotoSessionCommandHandler(
            gateway,
            tokenIssuer,
            async (command, token) => await claimAdministratorHandler.ExecuteAsync(command, token),
            logins,
            bootstrapReader ?? Substitute.For<IInstanceBootstrapStateReader>(),
            settings,
            new AtprotoJitAccountProvisioningOperation(
                users,
                actors,
                logins),
            onboarding,
            unitOfWork,
            new ImmediateSettingMutationLock(),
            services.GetRequiredService<IVisitorAccessCapabilityResolver>(),
            tenantContext,
            configuration,
            services.GetRequiredService<TimeProvider>(),
            new Explore.Application.Services.PrivacyIdentityFenceOperation(fenceAuthority, recognition,
                services.GetRequiredService<TimeProvider>(), logins, services.GetRequiredService<IHumanActionCommitFinalizer>),
            services.GetRequiredService<IAtprotoParticipationMutationFactory>(), tenantUsers);
    }

    private async Task EnsureUserExistsAsync(Guid userId, string? email = null)
    {
        await using var dbContext = await _fixture.Factory.CreateSeedContextAsync();

        if (await dbContext.Users.AnyAsync(x => x.Id == userId))
        {
            return;
        }

        dbContext.Users.Add(new User
        {
            Id = userId,
            CreatedAt = Clock.GetUtcNow().UtcDateTime,
            CreatedBy = userId,
            Pii = new UserPii
            {
                UserId = userId,
                Email = email ?? $"{userId:N}@integration.test",
                FirstName = "Integration",
                LastName = "User"
            }
        });

        await dbContext.SaveChangesAsync();
    }

    private async Task SeedExternalLoginAsync(Guid userId, string provider, string providerKey)
    {
        await using var dbContext = await _fixture.Factory.CreateSeedContextAsync();

        dbContext.UserExternalLogins.Add(new UserExternalLogin
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            User = null!,
            AuthenticationProviderId = (int)provider.ParseAuthenticationProviderKind(),
            AuthenticationProvider = null!,
            ProviderKey = providerKey,
            ProviderDisplayName = provider,
            CreatedAt = Clock.GetUtcNow().UtcDateTime,
            CreatedBy = userId
        });
        await dbContext.SaveChangesAsync();
    }

    private static string CreateCustomAuthHeader(params (string Type, string Value)[] claims)
    {
        var payload = claims.Select(claim => new TestClaimPayload { Type = claim.Type, Value = claim.Value }).ToList();
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)));
    }

    private sealed class InlineUnitOfWork : IUnitOfWork, IPrivacyIdentityEnrollmentTransaction
    {
        public async Task<T> ExecuteRecognitionEnrollmentAsync<T>(Func<CancellationToken, Task<T>> operation,
            Func<CancellationToken, Task> beforeCommit, CancellationToken ct = default)
        {
            T result = await operation(ct);
            await beforeCommit(ct);
            return result;
        }

        public Task ExecuteInTransactionAsync(
            Func<CancellationToken, Task> operation, CancellationToken ct = default) => operation(ct);

        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> operation, CancellationToken ct = default) => operation(ct);

        public Task<T> ExecuteSerializableAsync<T>(
            Func<CancellationToken, Task<T>> operation, CancellationToken ct = default) => operation(ct);

        public Task<T> ExecuteReadCommittedAsync<T>(
            Func<CancellationToken, Task<T>> operation, CancellationToken ct = default) => operation(ct);
    }

    private sealed class ImmediateSettingMutationLock : ISettingMutationLock
    {
        public Task<T> ExecuteAsync<T>(
            string settingKey,
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) => operation(cancellationToken);

        public Task<T> ExecuteManyAsync<T>(
            IEnumerable<string> settingKeys,
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) => operation(cancellationToken);
    }

    private sealed class TestClaimPayload
    {
        public string Type { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }
}
