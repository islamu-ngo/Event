using System.Collections.Concurrent;
using System.Text.Json;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.InstanceAdmin;
using Explore.Application.DTOs.TenantSettingsDocuments;
using Explore.Application.Exceptions;
using Explore.Application.Features.InstanceAdmin.Handlers.Commands;
using Explore.Application.Features.InstanceAdmin.Requests.Commands;
using Explore.Application.Features.Management;
using Explore.Application.Features.TenantSettingsDocuments.Handlers.Commands;
using Explore.Application.Features.TenantSettingsDocuments.Requests.Commands;
using Explore.Application.Management;
using Explore.Application.Models.Common;
using Explore.Application.Responses;
using Explore.Application.Settings;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Domain.Settings.Documents;
using Explore.Domain.Settings.Documents.Payloads;
using Explore.Domain.ValueObjects;
using NSubstitute;

namespace Event.Application.UnitTests.Features.InstanceAdmin.Commands;

public sealed class TenantIdentityActivationConcurrencyTests
{
    [Test]
    public async Task ActivationWinningSharedLease_ForcesIncompletePatchConflictWithoutLostRevision()
    {
        Guid tenantId = Guid.CreateVersion7();
        Guid userId = Guid.CreateVersion7();
        int tenantStatus = (int)TenantStatusEnum.Provisioning;
        TenantSettingsDocument document = ReadyDocument(tenantId);
        Guid originalRevision = document.ConcurrencyStamp;
        var activationAtCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowActivationCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var mutationLock = new EventControlledMutationLock();
        using var humanGate = new InMemoryHumanGate();
        using var discoveryGate = new InMemoryDiscoveryGate();
        var identityRepository = Substitute.For<ITenantSettingsDocumentRepository>();
        identityRepository.GetTrackedByTenantAndDocumentKey(
                tenantId,
                SettingsDocumentKeys.Tenant.DirectoryOperatorIdentity,
                Arg.Any<CancellationToken>())
            .Returns(document);
        var readiness = Substitute.For<ITenantDirectoryOperatorReadinessEvaluator>();
        TenantDirectoryOperatorIdentity readyIdentity = TenantDirectoryOperatorIdentity.Evaluate(
            Deserialize(document),
            TenantDirectoryOperatorIdentityCapability.Activation).Identity!;
        readiness.EvaluateAsync(
                tenantId,
                TenantDirectoryOperatorIdentityCapability.Activation,
                Arg.Any<CancellationToken>())
            .Returns(TenantDirectoryOperatorReadinessAssessment.Ready(
                readyIdentity,
                document.ConcurrencyStamp,
                document.Id));
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.UserId.Returns(userId);
        var (tenantRepository, activationHandler) = CreateLifecycleHandler(
            tenantId,
            currentUser,
            mutationLock,
            readiness,
            humanGate,
            discoveryGate,
            getTenant: () => TenantWithStatus(tenantId, (TenantStatusEnum)Volatile.Read(ref tenantStatus)),
            tryTransition: async (id, from, to, _, actorId) =>
            {
                if (id != tenantId || from != (int)TenantStatusEnum.Provisioning
                    || to != (int)TenantStatusEnum.Active || actorId != userId)
                    return false;
                activationAtCommit.TrySetResult();
                await allowActivationCommit.Task.WaitAsync(TimeSpan.FromSeconds(10));
                return Interlocked.CompareExchange(
                    ref tenantStatus,
                    (int)TenantStatusEnum.Active,
                    (int)TenantStatusEnum.Provisioning) == (int)TenantStatusEnum.Provisioning;
            });
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.TenantId.Returns(tenantId);
        ICommandHandler<PatchTenantDirectoryOperatorIdentityDocumentCommand, BaseCommandResponse<TenantDirectoryOperatorIdentityDocumentDto>> patchHandler = new PatchTenantDirectoryOperatorIdentityDocumentCommandHandler(
            tenantContext,
            currentUser,
            identityRepository,
            tenantRepository,
            mutationLock,
            Substitute.For<ITypedSettingsDocumentResolver>());

        Task<BaseCommandResponse<InstanceTenantLifecycleTransitionDto>> activationTask =
            activationHandler.ExecuteAsync(
                new TransitionInstanceTenantLifecycleCommand(
                    tenantId,
                    TenantStatusEnum.Active,
                    reason: null),
                CancellationToken.None);
        await activationAtCommit.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Task<BaseCommandResponse<TenantDirectoryOperatorIdentityDocumentDto>> patchTask =
            patchHandler.ExecuteAsync(
                new PatchTenantDirectoryOperatorIdentityDocumentCommand
                {
                    TenantId = tenantId,
                    Patch = new PatchTenantDirectoryOperatorIdentityDocumentDto
                    {
                        ExpectedConcurrencyStamp = originalRevision,
                        LegalEntity = new PatchTenantDirectoryOperatorLegalEntityDto
                        {
                            LegalName = OptionalUpdate<string?>.Set(null)
                        }
                    }
                },
                CancellationToken.None);
        await mutationLock.ContenderQueued.WaitAsync(TimeSpan.FromSeconds(10));
        allowActivationCommit.TrySetResult();

        BaseCommandResponse<InstanceTenantLifecycleTransitionDto> activation =
            await activationTask;
        ConcurrencyConflictException conflict = await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => patchTask);

        await Assert.That(activation.IsSuccess).IsTrue();
        await Assert.That(conflict.Code).IsEqualTo(ConcurrencyConflictException.ConcurrentUpdate);
        await Assert.That(conflict.Message).DoesNotContain("Community Events ASBL");
        await Assert.That((TenantStatusEnum)Volatile.Read(ref tenantStatus))
            .IsEqualTo(TenantStatusEnum.Active);
        await Assert.That(TenantDirectoryOperatorIdentity.Evaluate(
            Deserialize(document),
            TenantDirectoryOperatorIdentityCapability.Activation).IsReady).IsTrue();
        await Assert.That(document.ConcurrencyStamp).IsEqualTo(originalRevision);
        await identityRepository.DidNotReceiveWithAnyArgs().Update(default!);
        await Assert.That(mutationLock.ObservedKeys.Distinct(StringComparer.Ordinal).ToArray())
            .IsEquivalentTo([TenantDirectoryOperatorIdentityMutationLockKeys.ForTenant(tenantId)]);
    }

    private static TenantSettingsDocument ReadyDocument(Guid tenantId)
    {
        TenantSettingsDocument document = TenantDirectoryOperatorIdentityDocumentDefaults.Create(
            tenantId,
            new TenantDirectoryOperatorIdentitySettings
            {
                PublicName = "Community Events",
                LegalName = "Community Events ASBL",
                OperatorKindCode = "registered_organization",
                JurisdictionCountryCode = "BE",
                PublicContactEmail = "contact@example.test",
                LegalNoticeUrl = "https://example.test/legal",
                PrivacyUrl = "https://example.test/privacy"
            });
        document.Id = Guid.CreateVersion7();
        document.ConcurrencyStamp = Guid.CreateVersion7();
        return document;
    }

    private static TenantDirectoryOperatorIdentitySettings Deserialize(TenantSettingsDocument document) =>
        JsonSerializer.Deserialize<TenantDirectoryOperatorIdentitySettings>(
            document.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static Tenant TenantWithStatus(Guid tenantId, TenantStatusEnum status) => new()
    {
        Id = tenantId,
        FullName = "Concurrent tenant",
        Slug = "concurrent-tenant",
        TenantStatusId = (int)status,
        TenantStatus = new TenantStatus
        {
            Id = (int)status,
            MasterCode = status.ToString(),
            FullName = status.ToString(),
            IsActiveState = status == TenantStatusEnum.Active
        }
    };

    /// <summary>
    /// Application-only cooperative lease; database custody is covered by the real
    /// persistence producer tests, not by this identity-document state race.
    /// </summary>
    private sealed class InMemoryHumanGate : IHumanSecuritySourceGate, IDisposable
    {
        private readonly SemaphoreSlim _resource = new(1, 1);
        private int _held;

        public async Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken = default)
        {
            await _resource.WaitAsync(cancellationToken);
            Volatile.Write(ref _held, 1);
            return new Lease(this);
        }

        public bool TryRequireCurrent() => Volatile.Read(ref _held) == 1;

        public void RequireCurrent()
        {
            if (!TryRequireCurrent()) throw new InvalidOperationException("The Application race lost its Human lease.");
        }

        private sealed class Lease(InMemoryHumanGate owner) : IAsyncDisposable
        {
            private int _disposed;
            public ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    Volatile.Write(ref owner._held, 0);
                    owner._resource.Release();
                }
                return ValueTask.CompletedTask;
            }
        }

        public void Dispose() => _resource.Dispose();
    }

    private sealed class InMemoryDiscoveryGate(List<string>? events = null) : IEventDiscoveryEnrollmentGate, IDisposable
    {
        private readonly List<string>? _events = events;
        private readonly SemaphoreSlim _resource = new(1, 1);
        private int _held;

        public async Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken = default)
        {
            await _resource.WaitAsync(cancellationToken);
            Volatile.Write(ref _held, 1);
            _events?.Add("discovery:acquire");
            return new Lease(this);
        }

        public bool TryRequireCurrent() => Volatile.Read(ref _held) != 0;

        public void RequireCurrent()
        {
            if (!TryRequireCurrent()) throw new InvalidOperationException("The Application race lost its Discovery lease.");
        }

        private sealed class Lease(InMemoryDiscoveryGate owner) : IAsyncDisposable
        {
            private int _disposed;
            public ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    owner._events?.Add("discovery:release");
                    Volatile.Write(ref owner._held, 0);
                    owner._resource.Release();
                }
                return ValueTask.CompletedTask;
            }
        }

        public void Dispose() => _resource.Dispose();
    }

    [Test]
    public async Task TransitionAcquiresHumanBeforeDiscoveryGate_AndRejectsInvertedOrder()
    {
        Guid tenantId = Guid.CreateVersion7();
        Guid userId = Guid.CreateVersion7();
        var events = new List<string>();
        using var mutationLock = new EventControlledMutationLock();
        using var humanGate = new RecordingHumanGate(events);
        using var discoveryGate = new InMemoryDiscoveryGate(events);
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.UserId.Returns(userId);
        var (_, handler) = CreateLifecycleHandler(
            tenantId,
            currentUser,
            mutationLock,
            Substitute.For<ITenantDirectoryOperatorReadinessEvaluator>(),
            humanGate,
            discoveryGate,
            getTenant: () => TenantWithStatus(tenantId, TenantStatusEnum.Active),
            tryTransition: (id, from, to, _, actorId) =>
            {
                if (id != tenantId || from != (int)TenantStatusEnum.Active
                    || to != (int)TenantStatusEnum.Suspended || actorId != userId)
                    return Task.FromResult(false);
                humanGate.RequireCurrent();
                discoveryGate.RequireCurrent();
                events.Add("transition");
                return Task.FromResult(true);
            });

        var result = await handler.ExecuteAsync(
            new TransitionInstanceTenantLifecycleCommand(tenantId, TenantStatusEnum.Suspended, "maintenance"),
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(events).IsEquivalentTo(
            ["human:acquire", "discovery:acquire", "transition", "discovery:release", "human:release"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);

        await using var preHeldDiscovery = await discoveryGate.AcquireAsync();
        var inverted = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.ExecuteAsync(
            new TransitionInstanceTenantLifecycleCommand(tenantId, TenantStatusEnum.Suspended, "maintenance"),
            CancellationToken.None));
        await Assert.That(inverted!.Message).IsEqualTo("discovery_source_gate_order_invalid");
    }

    private static (ITenantRepository TenantRepository,
        ICommandHandler<TransitionInstanceTenantLifecycleCommand, BaseCommandResponse<InstanceTenantLifecycleTransitionDto>> Handler)
        CreateLifecycleHandler(
            Guid tenantId,
            ICurrentUserService currentUser,
            ISettingMutationLock mutationLock,
            ITenantDirectoryOperatorReadinessEvaluator readiness,
            IHumanSecuritySourceGate humanGate,
            IEventDiscoveryEnrollmentGate discoveryGate,
            Func<Tenant> getTenant,
            Func<Guid, int, int, DateTime, Guid, Task<bool>> tryTransition)
    {
        var tenantRepository = Substitute.For<ITenantRepository>();
        tenantRepository.GetByIdAsNoTrackingAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(_ => getTenant());
        tenantRepository.TryTransitionStatusAsync(
                Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<int>(),
                Arg.Any<DateTime>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => tryTransition(
                call.ArgAt<Guid>(0), call.ArgAt<int>(1), call.ArgAt<int>(2),
                call.ArgAt<DateTime>(3), call.ArgAt<Guid>(4)));
        var lifecycleLog = Substitute.For<ITenantLifecycleLogRepository>();
        lifecycleLog.CreateAsync(Arg.Any<TenantLifecycleLog>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<TenantLifecycleLog>()));
        ICommandHandler<TransitionInstanceTenantLifecycleCommand, BaseCommandResponse<InstanceTenantLifecycleTransitionDto>> handler =
            new TransitionInstanceTenantLifecycleCommandHandler(
                tenantRepository,
                lifecycleLog,
                Substitute.For<IEmailDispatchOutboxRepository>(),
                currentUser,
                mutationLock,
                new TenantActivationCapacityPolicy(
                    Substitute.For<IInstanceBootstrapStateReader>(),
                    tenantRepository,
                    Substitute.For<IManagedTenantProvisioningOperationRepository>(),
                    Microsoft.Extensions.Options.Options.Create(new ManagedControlPlaneOptions())),
                readiness,
                () => humanGate,
                () => discoveryGate);
        return (tenantRepository, handler);
    }

    private sealed class RecordingHumanGate(List<string> events) : IHumanSecuritySourceGate, IDisposable
    {
        private readonly List<string> _events = events;
        private readonly SemaphoreSlim _resource = new(1, 1);
        private int _held;

        public async Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken = default)
        {
            await _resource.WaitAsync(cancellationToken);
            Volatile.Write(ref _held, 1);
            _events.Add("human:acquire");
            return new Lease(this);
        }

        public bool TryRequireCurrent() => Volatile.Read(ref _held) != 0;

        public void RequireCurrent()
        {
            if (!TryRequireCurrent()) throw new InvalidOperationException("human_security_source_gate_missing");
        }

        private sealed class Lease(RecordingHumanGate owner) : IAsyncDisposable
        {
            private int _disposed;
            public ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    owner._events.Add("human:release");
                    Volatile.Write(ref owner._held, 0);
                    owner._resource.Release();
                }
                return ValueTask.CompletedTask;
            }
        }

        public void Dispose() => _resource.Dispose();
    }

    private sealed class EventControlledMutationLock : ISettingMutationLock, IDisposable
    {
        private readonly SemaphoreSlim _lease = new(1, 1);
        public ConcurrentQueue<string> ObservedKeys { get; } = new();
        public Task ContenderQueued => _contenderQueued.Task;
        private readonly TaskCompletionSource _contenderQueued =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<T> ExecuteAsync<T>(
            string settingKey,
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) =>
            ExecuteManyAsync([settingKey], operation, cancellationToken);

        public async Task<T> ExecuteManyAsync<T>(
            IEnumerable<string> settingKeys,
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default)
        {
            string[] keys = settingKeys.Order(StringComparer.Ordinal).ToArray();
            foreach (string key in keys)
                ObservedKeys.Enqueue(key);

            if (!await _lease.WaitAsync(0, cancellationToken))
            {
                _contenderQueued.TrySetResult();
                await _lease.WaitAsync(cancellationToken);
            }

            try
            {
                return await operation(cancellationToken);
            }
            finally
            {
                _lease.Release();
            }
        }

        public void Dispose() => _lease.Dispose();
    }
}
