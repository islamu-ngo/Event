using System.Net;
using System.Net.Http.Json;
using Event.Api.IntegrationTests.Builders;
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
using Explore.Persistence.Operations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Event.API.IntegrationTests.Authentication.AtprotoVisitorAdmissionTests;

namespace Event.API.IntegrationTests.Authentication;

[NotInParallel]
[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
public sealed class PostgreSqlAtprotoEnrollmentTests(PostgreSqlContainerFixture postgres)
{
    [Test]
    public Task UnlinkedDidOnFreshAtprotoInstanceCreatesOnePasswordlessPlatformAccount() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            var did = NewDid();
            var session = await SignInAsync(factory, client, did, failure);
            await Assert.That(await database.Users.CountAsync()).IsEqualTo(1);
            await Assert.That((await database.Actors.SingleAsync()).Id).IsEqualTo(session.ActorId);
            await Assert.That((await database.TenantUsers.SingleAsync()).Id).IsEqualTo(session.ParticipationId);
            await Assert.That(await database.PlatformUserRoles.AnyAsync()).IsFalse();
            await Assert.That(await database.TenantUserRoleGrants.AnyAsync()).IsFalse();
            var login = await database.UserExternalLogins.SingleAsync();
            await Assert.That(login.UserId).IsEqualTo(session.UserId);
            await Assert.That(login.AuthenticationProviderId).IsEqualTo((int)AuthenticationProviderKind.Atproto);
            await Assert.That(login.ProviderKey).IsEqualTo(did.Value);
            await Assert.That(await database.LocalIdentityUsers.AnyAsync()).IsFalse();
            var token = await database.UserAuthenticationTokens.SingleAsync();
            await Assert.That(token.SubjectDid).IsEqualTo(did.Value);
            await Assert.That(token.UserId).IsEqualTo(session.UserId);
            await Assert.That(token.TenantId).IsEqualTo(PlatformDefaults.DefaultTenantId);
            await Assert.That(token.SessionCiphertext.Length).IsGreaterThan(28);
        });

    [Test]
    public Task DistinctUnlinkedDidsCanOwnDistinctAccountsWithoutEmailAddresses() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            var first = await SignInAsync(factory, client, NewDid(), failure);
            var second = await SignInAsync(factory, client, NewDid(), failure);
            await Assert.That(second.UserId).IsNotEqualTo(first.UserId);
            await Assert.That(await database.UserPii.CountAsync(pii => pii.Email == string.Empty)).IsEqualTo(2);
            await Assert.That(await database.UserExternalLogins.CountAsync(login =>
                login.AuthenticationProviderId == (int)AuthenticationProviderKind.Atproto)).IsEqualTo(2);
            await Assert.That(await database.LocalIdentityUsers.AnyAsync()).IsFalse();
            await Assert.That(await database.UserAuthenticationTokens.CountAsync()).IsEqualTo(2);
        });

    [Test]
    public Task ConcurrentFirstLoginForSameDidConvergesToOneAccount() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            var bothVerifying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int arrivals = 0;
            factory.OnAtprotoVerification = token =>
            {
                if (Interlocked.Increment(ref arrivals) == 2) bothVerifying.TrySetResult();
                return bothVerifying.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
            };
            var did = NewDid();
            var sessions = await Task.WhenAll(SignInAsync(factory, client, did, failure),
                SignInAsync(factory, client, did, failure));
            await Assert.That(sessions[0].UserId).IsEqualTo(sessions[1].UserId);
            await Assert.That(await database.Users.CountAsync()).IsEqualTo(1);
            await Assert.That(await database.Actors.CountAsync()).IsEqualTo(1);
            await Assert.That(await database.UserExternalLogins.CountAsync()).IsEqualTo(1);
            await Assert.That(await database.TenantUsers.CountAsync()).IsEqualTo(1);
            await Assert.That(await database.UserAuthenticationTokens.CountAsync()).IsEqualTo(1);
        });

    [Test]
    public Task EmergencyProvisionerPromotesExactLinkedDidIdempotently() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            var did = NewDid();
            var session = await SignInAsync(factory, client, did, failure);
            var operation = new EmergencyAdminProvisioningOperation(database, factory.Services.GetRequiredService<TimeProvider>());
            await Assert.That(await operation.GrantAsync(did, CancellationToken.None))
                .IsEqualTo(EmergencyAdminProvisioningOutcome.Granted);
            await Assert.That(await operation.GrantAsync(did, CancellationToken.None))
                .IsEqualTo(EmergencyAdminProvisioningOutcome.AlreadyPresent);
            await Assert.That((await database.PlatformUserRoles.SingleAsync()).UserId).IsEqualTo(session.UserId);
        });

    [Test]
    public Task EmergencyProvisionerCanReassignExclusiveInstanceAuthority() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            var did = NewDid();
            var session = await SignInAsync(factory, client, did, failure);
            var previous = new UserBuilder().Build();
            database.Users.Add(previous);
            database.PlatformUserRoles.Add(new PlatformUserRole
            {
                Id = Guid.CreateVersion7(),
                UserId = previous.Id,
                User = previous,
                RoleId = (int)RoleEnum.Admin,
                Role = null!,
                GrantedAt = factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime
            });
            await database.SaveChangesAsync();
            var operation = new EmergencyAdminProvisioningOperation(database, factory.Services.GetRequiredService<TimeProvider>());
            await Assert.That(await operation.GrantAsync(did, CancellationToken.None, revokeOtherAdministrators: true))
                .IsEqualTo(EmergencyAdminProvisioningOutcome.Reassigned);
            database.ChangeTracker.Clear();
            await Assert.That((await database.PlatformUserRoles.SingleAsync()).UserId).IsEqualTo(session.UserId);
        });

    [Test]
    public Task InstalledModerationHostWithNoRecognitionEvidenceAllowsSignup() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            var maintenance = new ServicePrincipal
            {
                Id = Guid.CreateVersion7(),
                Code = "selected-moderation-maintenance",
                DisplayName = "Selected maintenance owner"
            };
            database.AddRange(maintenance, ModerationHostBinding.Establish(Guid.CreateVersion7(),
                Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), maintenance.Id));
            await database.SaveChangesAsync();
            var session = await SignInAsync(factory, client, NewDid(), failure);
            await Assert.That((await database.Users.SingleAsync()).Id).IsEqualTo(session.UserId);
        });

    [Test]
    public Task MissingSessionRollsBackTheEntireNewAccount() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            int skipped = 0;
            factory.SkipSessionPersistence = () => skipped++;
            using var response = await BootstrapAsync(factory, client, NewDid());
            await Assert.That(skipped).IsEqualTo(1).Because(failure.Metadata);
            await Assert.That(response.IsSuccessStatusCode).IsFalse();
            await Assert.That(failure.Failure?.GetBaseException() is UnauthorizedAccessException).IsTrue().Because(failure.Metadata);
            await AssertNoAccountAsync(database);
        });

    [Test]
    public Task TenantSuspendedAfterRoutingCannotEnrollAVerifiedPerson() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            factory.OnAtprotoVerification = async token =>
            {
                await using var independent = postgres.CreateMigratorContext();
                await independent.Tenants.Where(tenant => tenant.Id == PlatformDefaults.DefaultTenantId)
                    .ExecuteUpdateAsync(update => update.SetProperty(tenant => tenant.TenantStatusId,
                        (int)TenantStatusEnum.Suspended), token);
            };
            using var response = await BootstrapAsync(factory, client, NewDid());
            await Assert.That((await database.Tenants.AsNoTracking().SingleAsync()).TenantStatusId)
                .IsEqualTo((int)TenantStatusEnum.Suspended);
            await Assert.That(response.IsSuccessStatusCode).IsFalse().Because(failure.Metadata);
            await Assert.That(response.StatusCode).IsNotEqualTo(HttpStatusCode.GatewayTimeout);
            await AssertNoAccountAsync(database);
        });

    [Test]
    public Task RegistrationClosingDuringVerificationCannotCreateAnAccount() =>
        WithSignupAsync(async (factory, client, database, failure) =>
        {
            factory.OnAtprotoVerification = async token =>
            {
                var tenant = await database.Tenants.SingleAsync(token);
                database.TenantSettingOverrides.Add(new TenantSetting
                {
                    Id = Guid.CreateVersion7(),
                    Tenant = tenant,
                    TenantId = tenant.Id,
                    SettingKey = GovernanceSettingKeys.PublicExperience.VisitorAccessMode,
                    Value = "\"AuthenticatedOnly\""
                });
                await database.SaveChangesAsync(token);
            };
            using var response = await BootstrapAsync(factory, client, NewDid());
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Forbidden).Because(failure.Metadata);
            await Assert.That(await database.TenantSettingOverrides.AnyAsync(setting =>
                setting.SettingKey == GovernanceSettingKeys.PublicExperience.VisitorAccessMode)).IsTrue();
            await AssertNoAccountAsync(database);
        });

    [Test]
    public Task MismatchedAssertionCannotEnrollAnotherDid() =>
        WithSignupAsync(async (factory, client, database, _) =>
        {
            var assertion = factory.CreateAtprotoBootstrapAssertion(NewDid(), AtprotoSubjectClassification.Person);
            using var response = await BootstrapAsync(factory, client, NewDid(), assertion);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
            await AssertNoAccountAsync(database);
        });

    private static async Task AssertNoAccountAsync(ExploreDbContext database)
    {
        await Assert.That(await database.Users.AnyAsync()).IsFalse();
        await Assert.That(await database.UserPii.AnyAsync()).IsFalse();
        await Assert.That(await database.Actors.AnyAsync()).IsFalse();
        await Assert.That(await database.UserExternalLogins.AnyAsync()).IsFalse();
        await Assert.That(await database.TenantUsers.AnyAsync()).IsFalse();
        await Assert.That(await database.AtprotoIdentities.AnyAsync()).IsFalse();
        await Assert.That(await database.UserAuthenticationTokens.AnyAsync()).IsFalse();
    }

    private static async Task<BffAtprotoSessionBridgeResponse> SignInAsync(LocalAdmissionWebApplicationFactory factory,
        HttpClient client, AtprotoDid did, RequestFailureMetadata failure)
    {
        using var response = await BootstrapAsync(factory, client, did);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK).Because(failure.Metadata);
        var session = await response.Content.ReadFromJsonAsync<BffAtprotoSessionBridgeResponse>();
        await Assert.That(session!.UserId).IsNotEqualTo(Guid.Empty);
        await Assert.That(session.ActorId).IsNotEqualTo(Guid.Empty);
        await Assert.That(session.ParticipationId).IsNotEqualTo(Guid.Empty);
        return session;
    }

    private async Task WithSignupAsync(
        Func<LocalAdmissionWebApplicationFactory, HttpClient, ExploreDbContext, RequestFailureMetadata, Task> test)
    {
        await postgres.ResetAsync();
        using var keys = new TestPrivacyIdentityFenceKeyProvider();
        var failure = new RequestFailureMetadata();
        await using var factory = await LocalAdmissionWebApplicationFactory.CreateAsync(
            primaryProvider: AuthenticationProviderKind.Atproto, enableAtproto: true, exceptionObserver: failure, postgres: postgres);
        await using var seed = postgres.CreateMigratorContext();
        seed.Tenants.Add(new TenantBuilder().WithId(PlatformDefaults.DefaultTenantId)
            .WithSlug("local-admission").WithStatus(TenantStatusEnum.Active).Build());
        await seed.SaveChangesAsync();
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Atproto:PublicUrl", "https://localhost")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IPrivacyIdentityFenceKeyProvider>();
                services.AddSingleton<IPrivacyIdentityFenceKeyProvider>(keys);
            }));
        using var client = CreateClient(host);
        await host.Services.GetRequiredService<ITenantSlugCache>().RefreshAsync();
        await using var observation = host.Services.CreateAsyncScope();
        observation.ServiceProvider.GetRequiredService<ITenantContextAccessor>()
            .BindExecutionTenant(PlatformDefaults.DefaultTenantId);
        await using var database = postgres.CreateMigratorContext(observation.ServiceProvider.GetRequiredService<ITenantContext>());
        await test(factory, client, database, failure);
    }
}
