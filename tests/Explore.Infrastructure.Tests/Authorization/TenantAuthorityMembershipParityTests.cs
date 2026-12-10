using System.Security.Claims;
using Cerbos.Api.V1.Effect;
using Cerbos.Sdk;
using Cerbos.Sdk.Builder;
using Cerbos.Sdk.Response;
using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Application.Authentication;
using Explore.Application.Authorization;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Infrastructure.Identity;
using Explore.Infrastructure.Services;
using Explore.Infrastructure.Tests.Fixtures;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Explore.Infrastructure.Tests.Authorization;

public sealed partial class TenantAuthorityMembershipParityTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    public enum MembershipState { Active, Suspended, Banned, Removed, Deleted, Revoked }

    [Test]
    [Arguments(MembershipState.Active, true, true)]
    [Arguments(MembershipState.Suspended, false, true)]
    [Arguments(MembershipState.Banned, false, true)]
    [Arguments(MembershipState.Removed, false, true)]
    [Arguments(MembershipState.Deleted, false, false)]
    [Arguments(MembershipState.Revoked, false, false)]
    public async Task Enumeration_MatchesBoolean_WithoutNarrowingInventory(
        MembershipState state, bool expectedAuthority, bool expectedInventory)
    {
        await using var database = await AuthorityDatabase.CreateAsync(DatabaseTemplate, state);
        var grants = new TenantUserRoleGrantRepository(database.Context);
        var inventory = await grants.GetByUserId(database.UserId);
        await Assert.That(inventory.Any(g => g.TenantId == database.TenantId)).IsEqualTo(expectedInventory);
        await Assert.That(await grants.IsTenantAdmin(database.TenantId, database.UserId)).IsEqualTo(expectedAuthority);

        // Each overload independently reads authority from the persisted memberships.
        foreach (var explicitUser in new[] { false, true })
        {
            var admin = database.CreateAdmin();
            var ids = explicitUser
                ? await admin.GetAdminTenantIdsAsync(database.UserId)
                : await admin.GetAdminTenantIdsAsync();
            await Assert.That(ids.Contains(database.TenantId)).IsEqualTo(expectedAuthority);
            await Assert.That(ids).Contains(database.SecondTenantId);
            await Assert.That(ids).DoesNotContain(database.ForeignTenantId);
            await Assert.That(ids.Count).IsEqualTo(expectedAuthority ? 2 : 1);
            await Assert.That(await admin.IsTenantAdminAsync(database.TenantId)).IsEqualTo(expectedAuthority);
            await Assert.That(await admin.GetAdminTenantIdsAsync(database.ForeignUserId))
                .IsEquivalentTo([database.ForeignTenantId]);
        }
    }

    [Test]
    [Arguments(TenantStatusEnum.Provisioning)]
    [Arguments(TenantStatusEnum.Active)]
    [Arguments(TenantStatusEnum.Suspended)]
    [Arguments(TenantStatusEnum.Archived)]
    [Arguments(TenantStatusEnum.Purged)]
    public async Task ActiveMembership_AuthorityDoesNotIntroduceTenantLifecycleFiltering(TenantStatusEnum status)
    {
        await using var database = await AuthorityDatabase.CreateAsync(DatabaseTemplate, MembershipState.Active, status);
        var admin = database.CreateAdmin();
        await Assert.That(await admin.IsTenantAdminAsync(database.TenantId)).IsTrue();
        await Assert.That(await admin.GetAdminTenantIdsAsync()).Contains(database.TenantId);
    }

    [Test]
    [Arguments(MembershipState.Active, true, "local")]
    [Arguments(MembershipState.Suspended, false, "local")]
    [Arguments(MembershipState.Banned, false, "local")]
    [Arguments(MembershipState.Removed, false, "local")]
    [Arguments(MembershipState.Deleted, false, "local")]
    [Arguments(MembershipState.Revoked, false, "local")]
    [Arguments(MembershipState.Active, true, "cerbos")]
    [Arguments(MembershipState.Suspended, false, "cerbos")]
    [Arguments(MembershipState.Banned, false, "cerbos")]
    [Arguments(MembershipState.Removed, false, "cerbos")]
    [Arguments(MembershipState.Deleted, false, "cerbos")]
    [Arguments(MembershipState.Revoked, false, "cerbos")]
    public async Task SelectedProvider_CategoryDelete_UsesPersistedMembershipEligibility(
        MembershipState state, bool expectedAuthority, string providerName)
    {
        await using var database = await AuthorityDatabase.CreateAsync(DatabaseTemplate, state);
        foreach (var machineOwner in new[] { false, true })
            foreach (var batch in new[] { false, true })
            {
                using var cache = new MemoryCache(new MemoryCacheOptions());
                var machine = database.Machine;
                machine.Clear();
                if (machineOwner)
                    machine.SetPrincipal(new ApiKeyPrincipalContext("membership-key", database.TenantId,
                        ExternalApiKeyOwnerType.User, database.UserId, [ExternalApiKeyScopes.AdminTenant]));
                var remote = new CategoryPolicyBoundary();
                var provider = database.CreateProvider(providerName, cache, machine, remote);
                var own = DeleteCategory(database.TenantId);
                var foreign = DeleteCategory(database.ForeignTenantId);
                var checks = new[] { own, foreign, DeleteCategory(database.TenantId) };
                if (batch)
                {
                    var decisions = await provider.AuthorizeBatchAsync(checks);
                    await Assert.That(decisions.Count).IsEqualTo(3);
                    await Assert.That(decisions[0].IsAllowed).IsEqualTo(expectedAuthority);
                    await Assert.That(decisions[1].IsAllowed).IsFalse();
                    await Assert.That(decisions[2].IsAllowed).IsEqualTo(expectedAuthority);
                }
                else
                {
                    await Assert.That((await provider.AuthorizeAsync(own)).IsAllowed).IsEqualTo(expectedAuthority);
                    await Assert.That((await provider.AuthorizeAsync(foreign)).IsAllowed).IsFalse();
                }
                await Assert.That(remote.Requests.Count > 0).IsEqualTo(providerName == "cerbos");
                foreach (var request in remote.Requests)
                {
                    var ids = request.Principal.Attr["tenantMemberships"].StructValue.Fields.Keys;
                    await Assert.That(ids.Contains(database.TenantId.ToString())).IsEqualTo(expectedAuthority);
                    await Assert.That(ids).Contains(database.SecondTenantId.ToString());
                    await Assert.That(ids).DoesNotContain(database.ForeignTenantId.ToString());
                    await Assert.That(request.Principal.Id).IsEqualTo(machineOwner
                        ? "api_key:membership-key" : database.UserId.ToString());
                }
            }
    }

    [Test]
    public async Task UserOwnedMachine_LocalRequiresScopeAndOwnerAuthorityInExactTenant()
    {
        await using var database = await AuthorityDatabase.CreateAsync(DatabaseTemplate, MembershipState.Active);
        foreach (var batch in new[] { false, true })
            foreach (var scenario in new[] { "read-only-scope", "foreign-owner", "wrong-key-tenant" })
            {
                using var cache = new MemoryCache(new MemoryCacheOptions());
                var machine = database.Machine;
                machine.Clear();
                machine.SetPrincipal(new ApiKeyPrincipalContext("membership-key",
                    scenario == "wrong-key-tenant" ? database.SecondTenantId : database.TenantId,
                    ExternalApiKeyOwnerType.User,
                    scenario == "foreign-owner" ? database.ForeignUserId : database.UserId,
                    scenario == "read-only-scope" ? [ExternalApiKeyScopes.LookupsRead] : [ExternalApiKeyScopes.AdminTenant]));
                var provider = database.CreateProvider("local", cache, machine, new CategoryPolicyBoundary());
                var check = DeleteCategory(database.TenantId);
                if (batch)
                    await Assert.That((await provider.AuthorizeBatchAsync([check, check, check])).All(d => !d.IsAllowed)).IsTrue();
                else
                    await Assert.That((await provider.AuthorizeAsync(check)).IsAllowed).IsFalse();
            }
    }

    private static AuthorizationRequest DeleteCategory(Guid tenantId) => TestAuthorizationRequest.Create(
        ResourceKinds.Category, Guid.CreateVersion7().ToString(), AuthorizationActions.Delete,
        new Dictionary<string, object> { ["tenantId"] = tenantId });

    [Test]
    public async Task LocalOrdinaryUserMayEraseOnlyTheirOwnSubject()
    {
        await using var database = await AuthorityDatabase.CreateAsync(DatabaseTemplate, MembershipState.Revoked);
        var admin = database.CreateAdmin();
        await Assert.That(await admin.IsTenantAdminAsync(database.TenantId)).IsFalse();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var machine = database.Machine;
        machine.Clear();
        var provider = database.CreateProvider("local", cache, machine, new CategoryPolicyBoundary());
        var selfRequest = TestAuthorizationRequest.Create(ResourceKinds.User, database.UserId.ToString("D"),
            AuthorizationActions.Delete, new Dictionary<string, object> { ["tenantId"] = database.TenantId });
        var foreignRequest = TestAuthorizationRequest.Create(ResourceKinds.User, database.ForeignUserId.ToString("D"),
            AuthorizationActions.Delete, new Dictionary<string, object> { ["tenantId"] = database.TenantId });
        await Assert.That((await provider.AuthorizeAsync(selfRequest)).IsAllowed).IsTrue();
        await Assert.That((await provider.AuthorizeAsync(foreignRequest)).IsAllowed).IsFalse();
        var batch = await provider.AuthorizeBatchAsync([selfRequest, foreignRequest]);
        await Assert.That(batch[0].IsAllowed).IsTrue();
        await Assert.That(batch[1].IsAllowed).IsFalse();
    }

    /// <summary>
    /// An external client substitute for the bundled category delete rule and tenant derived role:
    /// authenticated parent role plus matching resource tenant in the production principal map.
    /// It neither manufactures membership attributes nor claims to execute a live Cerbos PDP.
    /// </summary>
    private sealed class CategoryPolicyBoundary
    {
        public List<Cerbos.Api.V1.Request.CheckResourcesRequest> Requests { get; } = [];
        public ICerbosClient CreateClient()
        {
            var client = Substitute.For<ICerbosClient>();
            client.CheckResourcesAsync(Arg.Any<CheckResourcesRequest>(), Arg.Any<Metadata>())
                .Returns(call =>
                {
                    var request = call.ArgAt<CheckResourcesRequest>(0).ToCheckResourcesRequest();
                    Requests.Add(request);
                    var response = new Cerbos.Api.V1.Response.CheckResourcesResponse();
                    foreach (var resource in request.Resources)
                    {
                        var result = new Cerbos.Api.V1.Response.CheckResourcesResponse.Types.ResultEntry
                        {
                            Resource = new() { Id = resource.Resource.Id, Kind = resource.Resource.Kind }
                        };
                        foreach (var action in resource.Actions)
                        {
                            var allowed = resource.Resource.Kind == ResourceKinds.Category
                                && action == AuthorizationActions.Delete
                                && request.Principal.Roles.Contains("islamuevent_authenticated_user")
                                && (request.Principal.Attr["isInstanceAdmin"].BoolValue
                                    || resource.Resource.Attr.TryGetValue("tenantId", out var tenant)
                                    && request.Principal.Attr["tenantMemberships"].StructValue.Fields.ContainsKey(tenant.StringValue));
                            result.Actions.Add(action, allowed ? Effect.Allow : Effect.Deny);
                        }
                        response.Results.Add(result);
                    }
                    return new CheckResourcesResponse(response);
                });
            return client;
        }
    }

    private sealed class AuthorityDatabase : IAsyncDisposable
    {
        private readonly TestDatabase _database;
        private readonly IGlobalExploreDbContextFactory _globalFactory;
        private readonly CurrentHumanPrincipalFixture _human;
        public ExploreDbContext Context { get; }
        public Guid UserId { get; }
        public Guid ForeignUserId { get; }
        public Guid TenantId { get; }
        public Guid SecondTenantId { get; }
        public Guid ForeignTenantId { get; }
        public MachinePrincipalAccessor Machine => _human.Machine;

        private AuthorityDatabase(
            TestDatabase database,
            ExploreDbContext context,
            CurrentHumanPrincipalFixture human,
            Guid userId,
            Guid foreignUserId,
            Guid tenantId,
            Guid secondTenantId,
            Guid foreignTenantId)
        {
            _database = database;
            _globalFactory = database.Services.GetRequiredService<IGlobalExploreDbContextFactory>();
            Context = context;
            _human = human;
            UserId = userId;
            ForeignUserId = foreignUserId;
            TenantId = tenantId;
            SecondTenantId = secondTenantId;
            ForeignTenantId = foreignTenantId;
        }

        public static async Task<AuthorityDatabase> CreateAsync(
            TestDatabaseTemplate template,
            MembershipState state,
            TenantStatusEnum tenantStatus = TenantStatusEnum.Active)
        {
            TestDatabase database = await template.CloneAsync();
            try
            {
                User user = await new UserBuilder().WithName("Authority", "Member").SaveAsync(database);
                User foreignUser = await new UserBuilder().WithName("Authority", "Member").SaveAsync(database);
                Tenant tenant = await new TenantBuilder()
                    .WithFullName("Authority tenant")
                    .WithStatus(tenantStatus)
                    .SaveAsync(database);
                Tenant secondTenant = await new TenantBuilder()
                    .WithFullName("Authority tenant")
                    .SaveAsync(database);
                Tenant foreignTenant = await new TenantBuilder()
                    .WithFullName("Authority tenant")
                    .SaveAsync(database);

                await using (ExploreDbContext seed = await database.CreateGlobalContextAsync())
                {
                    AddMembership(seed, tenant.Id, user.Id, state);
                    AddMembership(seed, secondTenant.Id, user.Id, MembershipState.Active);
                    AddMembership(seed, foreignTenant.Id, foreignUser.Id, MembershipState.Active);
                    await seed.SaveChangesAsync();
                }

                ExploreDbContext context = await database.CreateTenantContextAsync(tenant.Id);
                try
                {
                    database.Time.SetUtcNow(CurrentHumanPrincipalFixture.DefaultClockStart);
                    var human = new CurrentHumanPrincipalFixture(user.Id, tenant.Id, database.DatabasePath, timeProvider: database.Time);
                    try
                    {
                        await human.InitializeAsync();
                        return new(database, context, human, user.Id, foreignUser.Id, tenant.Id, secondTenant.Id, foreignTenant.Id);
                    }
                    catch
                    {
                        await human.DisposeAsync();
                        throw;
                    }
                }
                catch
                {
                    await context.DisposeAsync();
                    throw;
                }
            }
            catch
            {
                await database.DisposeAsync();
                throw;
            }
        }

        private static void AddMembership(ExploreDbContext context, Guid tenantId, Guid userId, MembershipState state)
        {
            var membership = new TenantUser
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                Tenant = null!,
                UserId = userId,
                User = null!,
                StatusId = (int)(state switch
                {
                    MembershipState.Suspended => TenantUserStatusEnum.Suspended,
                    MembershipState.Banned => TenantUserStatusEnum.Banned,
                    MembershipState.Removed => TenantUserStatusEnum.Removed,
                    _ => TenantUserStatusEnum.Active
                }),
                IsDeleted = state == MembershipState.Deleted
            };
            context.TenantUsers.Add(membership);
            foreach (var role in new[] { RoleEnum.TenantAdmin, RoleEnum.TenantMember })
                context.TenantUserRoleGrants.Add(new TenantUserRoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenantId,
                    Tenant = null!,
                    TenantUserId = membership.Id,
                    TenantUser = membership,
                    RoleId = (int)role,
                    Role = null!,
                    RoleScopeId = (int)RoleScopeEnum.Tenant,
                    RevokedAt = state == MembershipState.Revoked ? new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc) : null
                });
        }

        public AdminContext CreateAdmin() => new(
            new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId.ToString())], "test")) } },
            new AdministrativeAuthorityRepository(_globalFactory),
            new OrganizationMemberRepository(Context), new GroupMemberRepository(Context),
            new ExternalLoginAuthenticationRepository(_globalFactory, null), NullLogger<AdminContext>.Instance);

        public RuntimeAuthorizationProvider CreateProvider(string providerName, IMemoryCache cache,
            IMachinePrincipalAccessor machine, CategoryPolicyBoundary remote)
        {
            _human.EnterRequest();
            var admin = _human.Admin;
            var organizations = new OrganizationMemberRepository(Context);
            var groups = new GroupMemberRepository(Context);
            var events = new EventAuthoritySnapshotService(Context);
            var settings = Substitute.For<IHierarchicalSettingsResolver>();
            var tenant = new TenantContext(TenantId);
            var principal = new CerbosPrincipalBuilder(admin, machine, events, _human.Reader);
            var cerbos = new CerbosAuthorizationService(remote.CreateClient(), principal, admin, machine,
                settings, tenant, Substitute.For<ICerbosClientFactory>(), Options.Create(new CerbosSettings()),
                NullLogger<CerbosAuthorizationService>.Instance);
            var local = new FallbackAuthorizationService(admin, machine, events, organizations, groups,
                settings, tenant, NullLogger<FallbackAuthorizationService>.Instance);
            return new RuntimeAuthorizationProvider(cerbos, local, Substitute.For<ICerbosConfigResolver>(),
                SystemSettingRepository.CreateReadOnly(Context, new RelationalSettingMutationLock(Context, new EfCoreUnitOfWork(Context))),
                cache, NullLogger<RuntimeAuthorizationProvider>.Instance,
                Options.Create(new AuthorizationProviderDeploymentOptions { Provider = providerName }),
                Substitute.For<IEventResourceCapabilityAuthorizer>());
        }

        public async ValueTask DisposeAsync()
        {
            await _human.DisposeAsync();
            await Context.DisposeAsync();
            await _database.DisposeAsync();
        }
    }

    private sealed record TenantContext(Guid TenantId) : ITenantContext;
}
