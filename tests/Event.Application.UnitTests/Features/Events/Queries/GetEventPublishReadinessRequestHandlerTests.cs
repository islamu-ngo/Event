using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.Events.Handlers.Queries;
using Explore.Application.Features.Events.Requests.Queries;
using Explore.Application.Services.Lifecycle;
using Explore.Domain;
using Explore.Domain.Enums;
using NSubstitute;
using TUnit.Assertions;
using TUnit.Core;

namespace Event.Application.UnitTests.Features.Events.Queries;

public class GetEventPublishReadinessRequestHandlerTests
{
    private static readonly DateTimeOffset FirstSessionStart = new(2026, 8, 26, 12, 0, 0, TimeSpan.Zero);

    private readonly IPrivateEventManagementReader _privateManagement;
    private readonly PrivateEventManagementGraph _graph = new();
    private readonly IEventLifecyclePolicyProvider _policyProvider;
    private readonly GetEventPublishReadinessRequestHandler _handler;

    public GetEventPublishReadinessRequestHandlerTests()
    {
        _privateManagement = Substitute.For<IPrivateEventManagementReader>();
        _privateManagement.ReadAsync(
            Arg.Is<PrivateEventManagementRead>(read => read.Kind == PrivateEventManagementReadKind.Readiness),
            Arg.Any<CancellationToken>()).Returns(_graph);
        _policyProvider = Substitute.For<IEventLifecyclePolicyProvider>();
        _policyProvider
            .GetEffectivePolicyAsync(Arg.Any<Guid?>(), ValidationProfile.EventPublish, Arg.Any<CancellationToken>())
            .Returns(CreateEventPublishPolicy());

        _handler = new GetEventPublishReadinessRequestHandler(
            _policyProvider,
            new EventLifecycleReadinessEvaluator(),
            _privateManagement);
    }

    [Test]
    public async Task QueryAsync_WhenEventIsReady_ReturnsReadyResult()
    {
        var @event = CreateReadyEvent();
        _graph.Events.Add(@event);

        var result = await _handler.QueryAsync(new GetEventPublishReadinessRequest { Id = @event.Id }, CancellationToken.None);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.EventId).IsEqualTo(@event.Id);
        await Assert.That(result.IsReady).IsTrue();
        await Assert.That(result.Errors.Count).IsEqualTo(0);
    }

    [Test]
    public async Task QueryAsync_WhenEventIsMissingSchedule_ReturnsMachineReadableError()
    {
        var @event = CreateReadyEvent();
        @event.FirstSessionStartUtc = null;
        _graph.Events.Add(@event);

        var result = await _handler.QueryAsync(new GetEventPublishReadinessRequest { Id = @event.Id }, CancellationToken.None);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.IsReady).IsFalse();
        await Assert.That(result.Errors.Select(error => error.Code)).Contains("schedule_session_required");
        await Assert.That(result.Errors.Select(error => error.Code)).Contains("schedule_first_start_required");
        await Assert.That(result.Errors.Single(error => error.Code == "schedule_session_required").FieldPath).IsEqualTo("schedule.sessions");
        await Assert.That(result.Errors.All(error => error.Severity == "error")).IsTrue();
    }

    [Test]
    public async Task QueryAsync_WhenCommunityProfileEventIsModerated_ReturnsHardInvariantError()
    {
        var @event = CreateReadyEvent(EventStatusEnum.Moderated);
        _graph.Events.Add(@event);
        _policyProvider
            .GetEffectivePolicyAsync(@event.TenantId, ValidationProfile.EventPublish, Arg.Any<CancellationToken>())
            .Returns(CreateCommunityPublishPolicy());

        var result = await _handler.QueryAsync(
            new GetEventPublishReadinessRequest { Id = @event.Id },
            CancellationToken.None);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.IsReady).IsFalse();
        await Assert.That(result.Errors.Select(error => error.Code)).Contains("event_moderated");
    }

    [Test]
    public async Task QueryAsync_WhenEventDoesNotExist_ReturnsNull()
    {
        var eventId = Guid.NewGuid();

        var result = await _handler.QueryAsync(new GetEventPublishReadinessRequest { Id = eventId }, CancellationToken.None);

        await Assert.That(result).IsNull();
    }

    private static Explore.Domain.Event CreateReadyEvent(EventStatusEnum status = EventStatusEnum.Draft) => new(status)
    {
        Id = Guid.NewGuid(),
        Title = "Ready Event",
        ActorId = Guid.NewGuid(),
        Actor = new Actor
        {
            ActorType = new ActorType { Id = 1, FullName = "User", MasterCode = "user" },
            Pii = new ActorPii { DisplayName = "Publisher" }
        },
        TenantId = Guid.NewGuid(),
        Tenant = CreateTenant(),
        VisibilityTypeId = 1,
        VisibilityType = new VisibilityType { Id = 1, FullName = "Public", MasterCode = "public" },
        EventStatus = new EventStatus { Id = (int)EventStatusEnum.Draft, FullName = "Draft", MasterCode = "draft" },
        EventFormatId = 1,
        EventFormat = new EventFormat { Id = 1, FullName = "In person", MasterCode = "in_person" },
        FirstSessionStartUtc = FirstSessionStart,
        LastSessionStartUtc = FirstSessionStart.AddHours(2)
    };

    private static Tenant CreateTenant() => new()
    {
        FullName = "Test Tenant",
        Slug = "test",
        TenantStatus = null!
    };

    private static EventLifecyclePolicy CreateEventPublishPolicy() => new()
    {
        Profile = ValidationProfile.EventPublish,
        RequiredEventFields = new HashSet<Enum>
        {
            EventFieldKey.Title,
            EventFieldKey.Tenant,
            EventFieldKey.Owner,
            EventFieldKey.Status,
            EventFieldKey.Visibility,
            EventFieldKey.Format,
            EventFieldKey.ScheduleSessions,
            EventFieldKey.ScheduleFirstStart
        },
        RequiredSessionFields = new HashSet<Enum>()
    };

    private static EventLifecyclePolicy CreateCommunityPublishPolicy() => new()
    {
        Profile = ValidationProfile.EventPublishCommunityLexicon,
        RequiredEventFields = new HashSet<Enum>
        {
            EventFieldKey.Title,
            EventFieldKey.Tenant,
            EventFieldKey.Owner,
            EventFieldKey.Status
        },
        RequiredSessionFields = new HashSet<Enum>()
    };
}
