using System.Collections.Immutable;
using System.Security.Claims;
using Cerbos.Api.V1.Effect;
using Cerbos.Sdk;
using Explore.Application.Authentication;
using Explore.Application.Authorization;
using Explore.Application.Configuration;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.PrivacyErasure;
using Explore.Application.Contracts.Services;
using Explore.Application.Exceptions;
using Explore.Application.Features.Tenants.Requests.Commands;
using Explore.Application.Features.Users.Requests.Queries;
using Explore.Application.Settings;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Infrastructure.Services;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Event.Api.IntegrationTests.Authentication;

public sealed class HumanTenantRetirementCustodyInvariantTests
{
    private static readonly Guid UserId = Guid.Parse("018e4e5c-7f00-7000-8000-000000000181");
    private static readonly Guid TenantA = Guid.Parse("018e4e5c-7f00-7000-8000-000000000182");
    private static readonly Guid TenantB = Guid.Parse("018e4e5c-7f00-7000-8000-000000000183");
    private static readonly Guid BindingId = Guid.Parse("018e4e5c-7f00-7000-8000-000000000184");
    private static readonly Guid OperationId = Guid.Parse("018e4e5c-7f00-7000-8000-000000000185");
    private static readonly Guid ActorId = Guid.Parse("018e4e5c-7f00-7000-8000-000000000186");
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task PrepareAsyncRejectsTenantRoutedOwnerWhenAmbientTenantDoesNotMatch(bool emptyAmbient)
    {
        var harness = await Harness.CreateAsync(
            ambientTenantId: emptyAmbient ? Guid.Empty : TenantB,
            routeSelectedTenantId: TenantA,
            byoTenantCerbos: false,
            vanishLocalSessionOnFinal: false);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            harness.Preparation.PrepareAsync(HumanTenantMutationKind.Delete, TenantA));
        await Assert.That(harness.PdpCalls).IsEqualTo(0);
    }

    [Test]
    public async Task ExecuteDeletionAsyncRejectsAmbientTenantMutationAcrossRollbackRetry()
    {
        var harness = await Harness.CreateAsync(
            ambientTenantId: TenantA,
            routeSelectedTenantId: TenantA,
            byoTenantCerbos: false,
            vanishLocalSessionOnFinal: false,
            mutateAmbientOnFirstAttemptRollback: true);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            harness.Preparation.ExecuteDeletionAsync(new DeleteTenantCommand { Id = TenantA }, harness.Repository));
        await Assert.That(harness.PdpCalls).IsEqualTo(1);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task CompareFinalRejectsCoLocatedLocalSessionVanishingOnTenantRoutedDeletion(bool vanishLocalSession)
    {
        var harness = await Harness.CreateAsync(
            ambientTenantId: TenantA,
            routeSelectedTenantId: TenantA,
            byoTenantCerbos: true,
            vanishLocalSessionOnFinal: vanishLocalSession);

        if (vanishLocalSession)
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                harness.Preparation.ExecuteDeletionAsync(new DeleteTenantCommand { Id = TenantA }, harness.Repository));
        }
        else
        {
            bool deleted = await harness.Preparation.ExecuteDeletionAsync(
                new DeleteTenantCommand { Id = TenantA }, harness.Repository);
            await Assert.That(deleted).IsTrue();
        }

        await Assert.That(harness.PdpCalls).IsEqualTo(1);
    }

    private sealed class Harness
    {
        public required HumanTenantMutationPreparation Preparation { get; init; }
        public required ITenantRepository Repository { get; init; }
        public required Func<int> GetPdpCalls { get; init; }
        public int PdpCalls => GetPdpCalls();

        public static async Task<Harness> CreateAsync(
            Guid ambientTenantId,
            Guid routeSelectedTenantId,
            bool byoTenantCerbos,
            bool vanishLocalSessionOnFinal,
            bool mutateAmbientOnFirstAttemptRollback = false)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim("sub", UserId.ToString("D")),
                new Claim("iss", LocalIdentityOptions.Issuer),
                new Claim("auth_provider", "local")
            ], "local"));
            var subject = await HumanCommitSubject.ResolveAsync(principal, new IdentityQuery(), CancellationToken.None)
                ?? throw new InvalidOperationException("Controlled subject failed to resolve.");
            var localSession = new LocalSessionAuthority(UserId, "stamp-1", true);
            var lifetime = new HumanAuthenticationLifetime(
                "LocalIdentity",
                subject.AccountKey!,
                Now.AddMinutes(-5),
                Now.AddMinutes(30),
                TimeSpan.FromMinutes(1),
                localSession);

            var http = new DefaultHttpContext { User = principal };
            var httpAccessor = new StaticHttpContextAccessor(http);
            var tenantContext = new MutableTenantContext(ambientTenantId);
            var clock = new FixedClock(Now);
            var commitScope = new StubCommitScope(subject);
            var lifetimeObserver = new StubLifetimeObserver(lifetime);

            var initialPrincipalFacts = CreatePrincipalFacts(routeSelectedTenantId, includeTenant: true, includeLocalSession: true);
            var finalPrincipalFacts = CreatePrincipalFacts(
                routeSelectedTenantId,
                includeTenant: false,
                includeLocalSession: !vanishLocalSessionOnFinal);

            var initialRouteFacts = CreateRouteFacts(routeSelectedTenantId, byoTenantCerbos, includeTenantSettings: true);
            var finalRouteFacts = CreateRouteFacts(routeSelectedTenantId, byoTenantCerbos, includeTenantSettings: false);

            var supportService = Substitute.For<ISupportAccessSessionService>();
            var inactiveSupport = Substitute.For<ISupportAccessContext>();
            supportService.GetCurrentAsync(Arg.Any<CancellationToken>())
                .Returns(inactiveSupport);
            var supportTenantAccessor = Substitute.For<ITenantContextAccessor>();
            supportTenantAccessor.TenantId.Returns(routeSelectedTenantId);
            var forwarding = await HumanSupportForwardingObservation.CaptureAsync(
                subject, supportService, supportTenantAccessor, CancellationToken.None);
            var supportFacts = new HumanSupportAccessSourceFacts(forwarding, [], []);

            var finalizer = new StubFinalizer();
            bool deleted = false;
            int attempt = 0;

            var principalFence = new StubPrincipalFence(
                initialPrincipalFacts,
                () => deleted ? finalPrincipalFacts : initialPrincipalFacts);
            var routeSource = new StubRouteSource(
                initialRouteFacts,
                () => deleted ? finalRouteFacts : initialRouteFacts);
            var supportFactory = new StubSupportFactory(supportFacts);
            var exclusionFence = new StubExclusionFence();
            var enrollmentGate = new StubEnrollmentGate();
            var humanGate = new StubHumanGate();

            int pdpCalls = 0;
            var cerbosClient = Substitute.For<ICerbosClient>();
            var cerbosClientFactory = Substitute.For<ICerbosClientFactory>();
            cerbosClientFactory.GetOrCreate(Arg.Any<string>()).Returns(cerbosClient);
            cerbosClient.CheckResourcesAsync(Arg.Any<Cerbos.Sdk.Builder.CheckResourcesRequest>(), Arg.Any<Metadata>())
                .Returns(call =>
                {
                    pdpCalls++;
                    var sent = call.ArgAt<Cerbos.Sdk.Builder.CheckResourcesRequest>(0).ToCheckResourcesRequest();
                    var response = new Cerbos.Api.V1.Response.CheckResourcesResponse { RequestId = sent.RequestId };
                    var entry = new Cerbos.Api.V1.Response.CheckResourcesResponse.Types.ResultEntry
                    {
                        Resource = new()
                        {
                            Kind = sent.Resources.Single().Resource.Kind,
                            Id = sent.Resources.Single().Resource.Id
                        }
                    };
                    entry.Actions.Add(sent.Resources.Single().Actions.Single(), Effect.Allow);
                    response.Results.Add(entry);
                    return new Cerbos.Sdk.Response.CheckResourcesResponse(response);
                });

            var cerbosSettings = Options.Create(new CerbosSettings { GrpcEndpoint = "http://instance-pdp.test:3593" });
            var authOptions = Options.Create(new AuthorizationProviderDeploymentOptions
            {
                Provider = byoTenantCerbos ? null : AuthorizationProviderDeploymentOptions.CerbosProvider
            });
            var adminContext = Substitute.For<IAdminContext>();
            var machineAccessor = Substitute.For<IMachinePrincipalAccessor>();
            var cerbos = new CerbosAuthorizationService(
                cerbosClient,
                new CerbosPrincipalBuilder(
                    adminContext,
                    machineAccessor,
                    Substitute.For<IEventAuthoritySnapshotService>(),
                    Substitute.For<IHumanCerbosPrincipalReader>()),
                adminContext,
                machineAccessor,
                Substitute.For<IHierarchicalSettingsResolver>(),
                tenantContext,
                cerbosClientFactory,
                cerbosSettings,
                NullLogger<CerbosAuthorizationService>.Instance);

            var owner = new StubAttemptOwner(async (action, token) =>
            {
                attempt++;
                if (mutateAmbientOnFirstAttemptRollback && attempt == 1)
                {
                    tenantContext.TenantId = TenantB;
                    throw new HumanMutationAttemptRolledBackException(
                        new InvalidOperationException("Simulated serialization rollback."));
                }
                var result = await action(token);
                await finalizer.CommitAsync(clock.GetUtcNow(), token);
                return result;
            });

            var repository = Substitute.For<ITenantRepository>();
            repository.AcquireHumanDeletionReservationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            repository.DeleteHumanAsync(Arg.Any<Guid>(), Arg.Any<IPreparedHumanTenantMutation>(), Arg.Any<CancellationToken>())
                .Returns(_ =>
                {
                    deleted = true;
                    return Task.FromResult(true);
                });

            var preparation = new HumanTenantMutationPreparation(
                commitScope,
                httpAccessor,
                lifetimeObserver,
                tenantContext,
                clock,
                cerbos,
                authOptions,
                cerbosSettings,
                () => principalFence,
                () => routeSource,
                () => supportFactory,
                () => exclusionFence,
                () => finalizer,
                () => owner,
                () => enrollmentGate,
                () => humanGate);

            return new Harness
            {
                Preparation = preparation,
                Repository = repository,
                GetPdpCalls = () => pdpCalls
            };
        }

        private static HumanPrincipalSourceFacts CreatePrincipalFacts(
            Guid selectedTenantId, bool includeTenant, bool includeLocalSession)
        {
            var localFacts = includeLocalSession
                ? new HumanPrincipalLocalSessionFacts(
                    [new(UserId, true, true, true)],
                    new LocalCredentialStateMetadata(LocalCredentialStateMetadata.CurrentVersion, LocalCredentialState.Ready, OperationId, UserId),
                    [new(OperationId, UserId, (int)LocalCredentialOperationKind.Create,
                        (int)LocalCredentialOperationStage.Replaced, ActorId, BindingId)],
                    [new(ActorId, UserId, (int)ActorTypeEnum.User, false, false)],
                    true)
                : null;
            var tenantUserId = Guid.Parse("018e4e5c-7f00-7000-8000-000000000187");
            return new HumanPrincipalSourceFacts(
                UserId,
                selectedTenantId,
                [new(UserId, false)],
                [new(BindingId, UserId, (int)AuthenticationProviderKind.Local, UserId.ToString("D"))],
                [new(Guid.Parse("018e4e5c-7f00-7000-8000-000000000188"), (int)RoleEnum.Admin)],
                [
                    new((int)RoleEnum.Admin, (int)RoleScopeEnum.Platform, "platform.admin", true),
                    new((int)RoleEnum.TenantAdmin, (int)RoleScopeEnum.Tenant, "tenant.admin", false)
                ],
                includeTenant ? [new(tenantUserId, selectedTenantId, (int)TenantUserStatusEnum.Active, false)] : [],
                includeTenant ? [new(Guid.Parse("018e4e5c-7f00-7000-8000-000000000189"), selectedTenantId, tenantUserId, (int)RoleEnum.TenantAdmin, (int)RoleScopeEnum.Tenant, null)] : [],
                includeTenant ? [new(selectedTenantId, (int)TenantStatusEnum.Active, true)] : [],
                [], [], [], false, [], [], [], [],
                localFacts);
        }

        private static HumanAuthorizationRouteFacts CreateRouteFacts(
            Guid selectedTenantId, bool byoTenantCerbos, bool includeTenantSettings)
        {
            var settings = HumanAuthorizationRouteFacts.Keys.Select(key =>
            {
                SystemSettingFacts? system = key switch
                {
                    GovernanceSettingKeys.Security.AuthorizationProvider =>
                        new(byoTenantCerbos ? "\"local\"" : "\"cerbos\"", SettingValueType.String, false, null, null, null),
                    GovernanceSettingKeys.Cerbos.TenantCustomizationEnabled when byoTenantCerbos =>
                        new("true", SettingValueType.Boolean, false, null, null, null),
                    _ => null
                };
                TenantSettingFacts? tenant = includeTenantSettings && byoTenantCerbos
                    ? key switch
                    {
                        GovernanceSettingKeys.Cerbos.Mode => new("\"custom_endpoint\"", false),
                        GovernanceSettingKeys.Cerbos.CustomEndpoint => new("\"tenant-pdp.example.test:3593\"", false),
                        _ => null
                    }
                    : null;
                return new HumanAuthorizationRouteSettingFact(key, system, tenant);
            }).ToImmutableArray();
            return new HumanAuthorizationRouteFacts(UserId, selectedTenantId, settings);
        }
    }

    private sealed class IdentityQuery : IQueryHandler<ResolveCurrentUserIdByIdentityRequest, Guid?>
    {
        public Task<Guid?> QueryAsync(ResolveCurrentUserIdByIdentityRequest query, CancellationToken cancellationToken = default) =>
            Task.FromResult<Guid?>(query.Provider == "local" && query.ProviderId == UserId.ToString("D") ? UserId : null);
    }

    private sealed class StaticHttpContextAccessor(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private sealed class MutableTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; set; } = tenantId;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubCommitScope(HumanCommitSubject subject) : IHumanCommitScopePreparation
    {
        public HumanCommitSubject? Subject => subject;
        public ValueTask PrepareAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class StubLifetimeObserver(HumanAuthenticationLifetime lifetime) : IHumanAuthenticationLifetimeObserver
    {
        public ValueTask<HumanAuthenticationLifetime?> ObserveAsync(ClaimsPrincipal principal, CancellationToken cancellationToken) =>
            ValueTask.FromResult<HumanAuthenticationLifetime?>(lifetime);
    }

    private sealed class StubExclusionFence : IPolicySourceSetFence
    {
        public Task<IPolicySourceSetLease> AcquireAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IPolicySourceSetLease>(new Lease());
        private sealed class Lease : IPolicySourceSetLease
        {
            public Task ValidateAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
    }

    private sealed class StubPrincipalFence(
        HumanPrincipalSourceFacts initial, Func<HumanPrincipalSourceFacts> current) : IHumanPrincipalSourceFence
    {
        public Task<HumanPrincipalSourceFacts> ObserveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(initial);
        public Task<IHumanPrincipalSourceLease> AcquireAsync(
            IPolicySourceSetLease sourceSet, CancellationToken cancellationToken = default) =>
            Task.FromResult<IHumanPrincipalSourceLease>(new Lease(initial, current));
        private sealed class Lease(HumanPrincipalSourceFacts facts, Func<HumanPrincipalSourceFacts> current)
            : IHumanPrincipalSourceLease
        {
            public HumanPrincipalSourceFacts Facts => facts;
            public Task<HumanPrincipalSourceFacts> ValidateAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(current());
        }
    }

    private sealed class StubRouteSource(
        HumanAuthorizationRouteFacts initial, Func<HumanAuthorizationRouteFacts> current) : IHumanAuthorizationRouteSource
    {
        public Task<HumanAuthorizationRouteFacts> ObserveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(initial);
        public Task<IHumanAuthorizationRouteLease> AcquireAsync(
            IPolicySourceSetLease sourceSet, CancellationToken cancellationToken = default) =>
            Task.FromResult<IHumanAuthorizationRouteLease>(new Lease(initial, current));
        private sealed class Lease(HumanAuthorizationRouteFacts facts, Func<HumanAuthorizationRouteFacts> current)
            : IHumanAuthorizationRouteLease
        {
            public HumanAuthorizationRouteFacts Facts => facts;
            public Task<HumanAuthorizationRouteFacts> ValidateAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(current());
        }
    }

    private sealed class StubSupportFactory(HumanSupportAccessSourceFacts facts) : IHumanSupportAccessSourceFactory
    {
        public Task<IHumanSupportAccessSourceFence> CreateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IHumanSupportAccessSourceFence>(new Fence(facts));
        private sealed class Fence(HumanSupportAccessSourceFacts facts) : IHumanSupportAccessSourceFence
        {
            public Task<HumanSupportAccessSourceFacts> ObserveAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(facts);
            public Task<IHumanSupportAccessSourceLease> AcquireAsync(
                IPolicySourceSetLease sourceSet, IHumanPrincipalSourceLease principal,
                IHumanEventAssignmentSourceLease? assignments = null, CancellationToken cancellationToken = default) =>
                Task.FromResult<IHumanSupportAccessSourceLease>(new Lease(facts));
        }
        private sealed class Lease(HumanSupportAccessSourceFacts facts) : IHumanSupportAccessSourceLease
        {
            public HumanSupportAccessSourceFacts Facts => facts;
            public Task<HumanSupportAccessSourceFacts> ValidateAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(facts);
        }
    }

    private sealed class StubFinalizer : IHumanActionCommitFinalizer
    {
        private readonly List<(Func<CancellationToken, Task> Sources, Action<DateTimeOffset> Assignments)> _checks = [];
        public void Register(Func<CancellationToken, Task> validateSources, Action<DateTimeOffset> validateAssignments) =>
            _checks.Add((validateSources, validateAssignments));
        public async Task CommitAsync(DateTimeOffset now, CancellationToken token)
        {
            foreach (var check in _checks)
                await check.Sources(token);
            foreach (var check in _checks)
                check.Assignments(now);
        }
    }

    private sealed class StubAttemptOwner(Func<Func<CancellationToken, Task<bool>>, CancellationToken, Task<bool>> run)
        : ISerializableAttemptOwner
    {
        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
        {
            if (typeof(T) != typeof(bool))
                throw new NotSupportedException();
            bool result = await run(token => (Task<bool>)(object)action(token), cancellationToken);
            return (T)(object)result;
        }

        public Task<T> ExecuteWithOriginalPrivacyAsync<T>(
            IOriginalPrivacyIdentityFenceAuthority privacyAuthority,
            Func<CancellationToken, Task<T>> action,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubEnrollmentGate : IEventDiscoveryEnrollmentGate
    {
        private bool _held;
        public bool TryRequireCurrent() => _held;
        public void RequireCurrent()
        {
            if (!_held) throw new InvalidOperationException("Enrollment gate not held.");
        }
        public Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken = default)
        {
            _held = true;
            return Task.FromResult<IAsyncDisposable>(new Lease(() => _held = false));
        }
        private sealed class Lease(Action release) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                release();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class StubHumanGate : IHumanSecuritySourceGate
    {
        private bool _held;
        public bool TryRequireCurrent() => _held;
        public void RequireCurrent()
        {
            if (!_held) throw new InvalidOperationException("Human gate not held.");
        }
        public Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken = default)
        {
            _held = true;
            return Task.FromResult<IAsyncDisposable>(new Lease(() => _held = false));
        }
        private sealed class Lease(Action release) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                release();
                return ValueTask.CompletedTask;
            }
        }
    }
}
