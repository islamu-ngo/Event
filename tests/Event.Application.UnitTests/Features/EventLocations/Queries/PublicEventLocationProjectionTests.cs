using Event.Application.UnitTests.Common;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.LocationPrivacy;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.EventAgendaItem;
using Explore.Application.DTOs.EventSession;
using Explore.Application.DTOs.EventSessionAgendaItem;
using Explore.Application.DTOs.EventSessionGroup;
using Explore.Application.Features.Agenda.Handlers.Queries;
using Explore.Application.Features.Agenda.Requests.Queries;
using Explore.Application.Features.EventAgendaItems.Handlers.Queries;
using Explore.Application.Features.EventAgendaItems.Requests.Queries;
using Explore.Application.Features.EventPrograms.Handlers.Queries;
using Explore.Application.Features.EventPrograms.Requests.Queries;
using Explore.Application.Features.EventSessionAgendaItems.Handlers.Queries;
using Explore.Application.Features.EventSessionAgendaItems.Requests.Queries;
using Explore.Application.Features.EventSessionGroups.Handlers.Queries;
using Explore.Application.Features.EventSessionGroups.Requests.Queries;
using Explore.Application.Features.EventSessions.Handlers.Queries;
using Explore.Application.Features.EventSessions.Requests.Queries;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Domain.Services.Scheduling;
using NSubstitute;

namespace Event.Application.UnitTests.Features.EventLocations.Queries;

[Category("EventLocationPrivacy")]
[Category("EventSessionMapping")]
[Category("EventAgendaMapping")]
public sealed class PublicEventLocationProjectionTests
{
    private const string PublicVenueName = "Purpose-limited venue";
    private const string PublicRoomName = "Purpose-limited room";

    [Test]
    public async Task SessionResponses_MaterializePublicLocationAndRedactLegacyFields()
    {
        var repository = Substitute.For<IEventSessionRepository>();
        var disclosureService = new RecordingDisclosureService();
        Guid tenantId = Guid.NewGuid();
        Guid eventId = Guid.NewGuid();
        Guid roomId = Guid.NewGuid();
        EventSession session = CreateSession(tenantId, eventId, roomId);
        Guid eventLocationId = session.EventLocationId!.Value;
        repository.GetPublicSessionWithDetailsAsync(session.Id, Arg.Any<CancellationToken>()).Returns(session);
        repository.GetPublicSessionsWithDetailsPagedAsync(1, 20, Arg.Any<CancellationToken>()).Returns(([session], 1));
        repository.GetPublicSessionsByEventAsync(eventId, Arg.Any<CancellationToken>()).Returns([session]);

        EventSessionDto? detail = await new GetEventSessionDetailsRequestHandler(repository, disclosureService)
            .QueryAsync(new GetEventSessionDetailsRequest { Id = session.Id }, CancellationToken.None);
        EventSessionListDto paged = (await new GetEventSessionListRequestHandler(
                repository,
                Substitute.For<ICustomPropertyQuotaResolver>(),
                Substitute.For<ITenantContext>(),
                disclosureService)
            .QueryAsync(new GetEventSessionListRequest(), CancellationToken.None)).Items.Single();
        EventSessionListDto byEvent = (await new GetSessionsByEventRequestHandler(repository, disclosureService)
            .QueryAsync(new GetSessionsByEventRequest { EventId = eventId }, CancellationToken.None)).Single();

        await AssertPublicLocationAsync(detail!.EventLocation, eventLocationId, expectRoom: true);
        await AssertPublicLocationAsync(paged.EventLocation, eventLocationId, expectRoom: true);
        await AssertPublicLocationAsync(byEvent.EventLocation, eventLocationId, expectRoom: true);
        await Assert.That(detail.LocationId is null
            && detail.LocationFullName is null
            && detail.LocationAddress is null
            && detail.LocationCity is null
            && detail.LocationCountry is null
            && detail.RoomId is null
            && detail.RoomName is null).IsTrue();
        await Assert.That(paged.LocationId is null
            && paged.LocationFullName is null
            && paged.LocationCity is null
            && paged.RoomId is null
            && paged.RoomName is null).IsTrue();
        await Assert.That(byEvent.LocationId is null
            && byEvent.LocationFullName is null
            && byEvent.LocationCity is null
            && byEvent.RoomId is null
            && byEvent.RoomName is null).IsTrue();
        await AssertPublicCallsAsync(disclosureService, expectedCallCount: 3, expectedRequestsPerCall: 1);
    }

    [Test]
    public async Task SessionGroupResponses_MaterializePublicLocationAndRedactLegacyFields()
    {
        var repository = Substitute.For<IEventSessionGroupRepository>();
        var disclosureService = new RecordingDisclosureService();
        Guid tenantId = Guid.NewGuid();
        Guid eventId = Guid.NewGuid();
        EventSessionGroup group = CreateSessionGroup(tenantId, eventId, Guid.NewGuid());
        Guid eventLocationId = group.EventLocationId!.Value;
        repository.GetPublicWithDetailsAsync(group.Id, Arg.Any<CancellationToken>()).Returns(group);
        repository.GetPublicByEventAsync(eventId, Arg.Any<CancellationToken>()).Returns([group]);

        EventSessionGroupDto? detail = await new GetEventSessionGroupDetailRequestHandler(repository, disclosureService)
            .QueryAsync(new GetEventSessionGroupDetailRequest { Id = group.Id }, CancellationToken.None);
        EventSessionGroupListDto byEvent = (await new GetEventSessionGroupsByEventRequestHandler(repository, disclosureService)
            .QueryAsync(new GetEventSessionGroupsByEventRequest { EventId = eventId }, CancellationToken.None)).Single();

        await AssertPublicLocationAsync(detail!.EventLocation, eventLocationId, expectRoom: true);
        await AssertPublicLocationAsync(byEvent.EventLocation, eventLocationId, expectRoom: true);
        await Assert.That(detail.LocationId is null
            && detail.LocationName is null
            && detail.RoomId is null
            && detail.RoomName is null).IsTrue();
        await Assert.That(byEvent.LocationId is null
            && byEvent.LocationName is null
            && byEvent.RoomId is null
            && byEvent.RoomName is null).IsTrue();
        await AssertPublicCallsAsync(disclosureService, expectedCallCount: 2, expectedRequestsPerCall: 1);
    }

    [Test]
    public async Task EventAgendaResponses_MaterializePublicLocationAndRedactLegacyFields()
    {
        var repository = Substitute.For<IEventAgendaItemRepository>();
        var disclosureService = new RecordingDisclosureService();
        Guid tenantId = Guid.Parse("01900000-0000-7000-8000-000000000001");
        Guid eventId = Guid.Parse("01900000-0000-7000-8000-000000000002");
        EventAgendaItem item = CreateEventAgendaItem(tenantId, eventId, Guid.Parse("01900000-0000-7000-8000-000000000003"));
        Guid eventLocationId = item.EventLocationId!.Value;
        repository.GetPublicByIdAsync(item.Id, Arg.Any<CancellationToken>()).Returns(item);
        repository.GetPublicByEventAsync(eventId, Arg.Any<CancellationToken>()).Returns([item]);

        EventAgendaItemDto? detail = await new GetEventAgendaItemDetailRequestHandler(repository, disclosureService)
            .QueryAsync(new GetEventAgendaItemDetailRequest(item.Id), CancellationToken.None);
        EventAgendaItemListDto byEvent = (await new GetEventAgendaItemsByEventRequestHandler(repository, disclosureService)
            .QueryAsync(new GetEventAgendaItemsByEventRequest(eventId), CancellationToken.None)).Single();

        await AssertPublicLocationAsync(detail!.EventLocation, eventLocationId, expectRoom: true);
        await AssertPublicLocationAsync(byEvent.EventLocation, eventLocationId, expectRoom: true);
        await Assert.That(detail.LocationId is null && detail.RoomId is null).IsTrue();
        await AssertPublicCallsAsync(disclosureService, expectedCallCount: 2, expectedRequestsPerCall: 1);
    }

    [Test]
    public async Task SessionAgendaResponses_MaterializePublicLocationAndRedactLegacyFields()
    {
        var repository = Substitute.For<IEventSessionAgendaItemRepository>();
        var disclosureService = new RecordingDisclosureService();
        Guid tenantId = Guid.NewGuid();
        Guid eventId = Guid.NewGuid();
        EventSessionAgendaItem item = CreateSessionAgendaItem(tenantId, eventId);
        Guid eventLocationId = item.EventLocationId!.Value;
        repository.GetPublicByIdWithDetailsAsync(item.Id, Arg.Any<CancellationToken>()).Returns(item);
        repository.GetPublicAgendaItemsWithDetailsPagedAsync(1, 20, Arg.Any<CancellationToken>()).Returns(([item], 1));
        repository.GetPublicBySessionAsync(item.EventSessionId, Arg.Any<CancellationToken>()).Returns([item]);

        EventSessionAgendaItemDto? detail = await new GetEventSessionAgendaItemDetailsRequestHandler(repository, disclosureService)
            .QueryAsync(new GetEventSessionAgendaItemDetailsRequest { Id = item.Id }, CancellationToken.None);
        EventSessionAgendaItemListDto paged = (await new GetEventSessionAgendaItemListRequestHandler(repository, disclosureService)
            .QueryAsync(new GetEventSessionAgendaItemListRequest(), CancellationToken.None)).Items.Single();
        EventSessionAgendaItemListDto bySession = (await new GetAgendaItemsBySessionRequestHandler(repository, disclosureService)
            .QueryAsync(new GetAgendaItemsBySessionRequest { EventSessionId = item.EventSessionId }, CancellationToken.None)).Single();

        await AssertPublicLocationAsync(detail!.EventLocation, eventLocationId, expectRoom: false);
        await AssertPublicLocationAsync(paged.EventLocation, eventLocationId, expectRoom: false);
        await AssertPublicLocationAsync(bySession.EventLocation, eventLocationId, expectRoom: false);
        await Assert.That(detail.LocationId is null && detail.LocationFullName is null).IsTrue();
        await Assert.That(paged.LocationFullName).IsNull();
        await Assert.That(bySession.LocationFullName).IsNull();
        await AssertPublicCallsAsync(disclosureService, expectedCallCount: 3, expectedRequestsPerCall: 1);
    }

    [Test]
    public async Task MergedAgenda_CombinesPlacementsAndSuppressesConflictingRoomContext()
    {
        var eventRepository = Substitute.For<IEventRepository>();
        var eventDayRepository = Substitute.For<IEventDayRepository>();
        var sessionRepository = Substitute.For<IEventSessionRepository>();
        var agendaRepository = Substitute.For<IEventAgendaItemRepository>();
        var disclosureService = new RecordingDisclosureService();
        Guid tenantId = Guid.NewGuid();
        Guid eventId = Guid.NewGuid();
        Explore.Domain.Event parentEvent = CreatePublicEvent(tenantId, eventId);
        EventLocation sharedLocation = EventLocation.CreatePhysical(
            tenantId,
            eventId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            DateTime.UtcNow);
        EventSession session = CreateSession(tenantId, eventId, Guid.NewGuid(), sharedLocation);
        EventAgendaItem agendaItem = CreateEventAgendaItem(tenantId, eventId, Guid.NewGuid(), sharedLocation);
        eventRepository.GetById(eventId).Returns(parentEvent);
        eventRepository.IsPubliclyEligibleAsync(tenantId, eventId, Arg.Any<CancellationToken>()).Returns(true);
        eventDayRepository.GetByEventAsync(eventId, Arg.Any<CancellationToken>()).Returns([]);
        sessionRepository.GetPublicSessionsByEventAsync(eventId, Arg.Any<CancellationToken>()).Returns([session]);
        agendaRepository.GetPublicByEventAsync(eventId, Arg.Any<CancellationToken>()).Returns([agendaItem]);
        var handler = new GetEventAgendaProjectionRequestHandler(
            eventRepository,
            eventDayRepository,
            sessionRepository,
            agendaRepository,
            disclosureService);

        var result = await handler.QueryAsync(
            new GetEventAgendaProjectionRequest { EventId = eventId },
            CancellationToken.None);
        var entries = result!.Days.Single().Entries;

        await Assert.That(entries.Count).IsEqualTo(2);
        await Assert.That(entries.All(entry => entry.EventLocation?.EventLocationId == sharedLocation.Id)).IsTrue();
        await Assert.That(entries.All(entry => entry.EventLocation?.Fields?.RoomName is null)).IsTrue();
        await Assert.That(entries.All(entry => entry.LocationId is null && entry.RoomId is null)).IsTrue();
        await AssertPublicCallsAsync(disclosureService, expectedCallCount: 1, expectedRequestsPerCall: 2);
        await Assert.That(disclosureService.Calls.Single().Select(request => request.RoomId).Distinct().Count())
            .IsEqualTo(2);
    }

    [Test]
    public async Task ProgramSummary_CombinesSessionAndGroupPlacementsInOnePublicBatch()
    {
        var eventRepository = Substitute.For<IEventRepository>();
        var sessionRepository = Substitute.For<IEventSessionRepository>();
        var groupRepository = Substitute.For<IEventSessionGroupRepository>();
        var agendaRepository = Substitute.For<IEventAgendaItemRepository>();
        var disclosureService = new RecordingDisclosureService();
        Guid tenantId = Guid.NewGuid();
        Guid eventId = Guid.NewGuid();
        Explore.Domain.Event parentEvent = CreatePublicEvent(tenantId, eventId);
        EventSessionGroup group = CreateSessionGroup(tenantId, eventId, Guid.NewGuid());
        EventSession session = CreateSession(tenantId, eventId, Guid.NewGuid());
        session.SessionGroups.Add(new EventSessionGroupSession
        {
            Id = Guid.NewGuid(),
            EventSessionGroupId = group.Id,
            EventSessionGroup = group,
            EventSessionId = session.Id,
            EventSession = session,
            EventId = eventId,
            Event = parentEvent,
            IsPrimary = true,
            SortOrder = 1,
            TenantId = tenantId,
            Tenant = null!
        });
        parentEvent.SessionGroups.Add(group);
        eventRepository.GetEventWithDetails(eventId, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<Explore.Domain.Event?>(new UnauthorizedAccessException("managed_event_read_denied")));
        eventRepository.GetPublicEventWithDetailsByIdAsync(eventId, Arg.Any<CancellationToken>()).Returns(parentEvent);
        sessionRepository.GetPublicSessionsByEventAsync(eventId, Arg.Any<CancellationToken>()).Returns([session]);
        groupRepository.GetPublicByEventAsync(eventId, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<List<EventSessionGroup>>(new UnauthorizedAccessException("raw_program_group_read_denied")));
        agendaRepository.GetPublicByEventAsync(eventId, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<List<EventAgendaItem>>(new UnauthorizedAccessException("raw_program_agenda_read_denied")));
        var handler = new GetEventProgramSummaryRequestHandler(
            eventRepository,
            sessionRepository,
            groupRepository,
            agendaRepository,
            disclosureService);

        var summary = await handler.QueryAsync(
            new GetEventProgramSummaryRequest(eventId),
            CancellationToken.None);
        var groupDto = summary!.Sections.Single().SessionGroups.Single();
        var itemDto = groupDto.Days.Single().Items.Single();

        await AssertPublicLocationAsync(groupDto.EventLocation, group.EventLocationId!.Value, expectRoom: true);
        await AssertPublicLocationAsync(itemDto.EventLocation, session.EventLocationId!.Value, expectRoom: true);
        await Assert.That(groupDto.LocationName is null && groupDto.RoomName is null).IsTrue();
        await Assert.That(itemDto.LocationName is null && itemDto.RoomName is null).IsTrue();
        await AssertPublicCallsAsync(disclosureService, expectedCallCount: 1, expectedRequestsPerCall: 2);
        await Assert.That(disclosureService.Calls.Single().Select(request => request.EventLocationId).Distinct().Count())
            .IsEqualTo(2);
    }

    [Test]
    public async Task Cancellation_StopsBeforePublicLocationMaterialization()
    {
        var repository = Substitute.For<IEventSessionRepository>();
        var disclosureService = new RecordingDisclosureService();
        EventSession session = CreateSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        repository.GetPublicSessionWithDetailsAsync(session.Id, Arg.Any<CancellationToken>()).Returns(session);
        var handler = new GetEventSessionDetailsRequestHandler(repository, disclosureService);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.That(async () => await handler.QueryAsync(
                new GetEventSessionDetailsRequest { Id = session.Id },
                cancellation.Token))
            .Throws<OperationCanceledException>();
        await Assert.That(disclosureService.Calls).IsEmpty();
    }

    private static EventSession CreateSession(
        Guid tenantId,
        Guid eventId,
        Guid roomId,
        EventLocation? eventLocation = null)
    {
        var session = new EventSession
        {
            Id = Guid.Parse("01900000-0000-7000-8000-000000000011"),
            EventId = eventId,
            TenantId = tenantId,
            Event = null!,
            Tenant = null!,
            Title = "Public session"
        };
        session.StartTime = new DateTimeOffset(2026, 7, 20, 9, 0, 0, TimeSpan.Zero);
        session.EndTime = session.StartTime.Value.AddHours(1);
        session.ReprojectLocalTimes("UTC", new EventScheduleProjectionCalculator());
        eventLocation ??= EventLocation.CreatePhysical(
            tenantId,
            eventId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            DateTime.UtcNow);
        session.AssignEventLocation(eventLocation);
        session.Location = PrivateLocation();
        session.RoomId = roomId;
        session.Room = new LocationRoom { Name = "Private room canary", Location = session.Location, Tenant = null! };
        return session;
    }

    private static EventSessionGroup CreateSessionGroup(Guid tenantId, Guid eventId, Guid roomId)
    {
        var group = new EventSessionGroup
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            Event = null!,
            Name = "Public section",
            TenantId = tenantId,
            Tenant = null!,
            IsPublished = true
        };
        group.AssignEventLocation(EventLocation.CreatePhysical(
            tenantId,
            eventId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            DateTime.UtcNow));
        group.Location = PrivateLocation();
        group.RoomId = roomId;
        group.Room = new LocationRoom { Name = "Private room canary", Location = group.Location, Tenant = null! };
        return group;
    }

    private static EventAgendaItem CreateEventAgendaItem(
        Guid tenantId,
        Guid eventId,
        Guid roomId,
        EventLocation? eventLocation = null)
    {
        var item = new EventAgendaItem
        {
            Id = Guid.Parse("01900000-0000-7000-8000-000000000013"),
            EventId = eventId,
            TenantId = tenantId,
            Event = null!,
            Tenant = null!,
            Title = "Event agenda"
        };
        item.StartTime = new DateTimeOffset(2026, 7, 20, 10, 30, 0, TimeSpan.Zero);
        item.EndTime = item.StartTime.AddMinutes(30);
        item.ReprojectLocalTimes("UTC", new EventScheduleProjectionCalculator());
        eventLocation ??= EventLocation.CreatePhysical(
            tenantId,
            eventId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            DateTime.UtcNow);
        item.AssignEventLocation(eventLocation);
        item.RoomId = roomId;
        return item;
    }

    private static EventSessionAgendaItem CreateSessionAgendaItem(Guid tenantId, Guid eventId)
    {
        EventSession session = CreateSession(tenantId, eventId, Guid.NewGuid());
        var item = new EventSessionAgendaItem
        {
            Id = Guid.Parse("01900000-0000-7000-8000-000000000012"),
            EventSessionId = session.Id,
            EventSession = session,
            TenantId = tenantId,
            Tenant = null!,
            Title = "Session agenda",
            StartTime = new DateTimeOffset(2026, 7, 20, 9, 0, 0, TimeSpan.Zero),
            EndTime = new DateTimeOffset(2026, 7, 20, 9, 30, 0, TimeSpan.Zero)
        };
        item.AssignEventLocation(session.EventLocation!);
        item.Location = PrivateLocation();
        return item;
    }

    private static Location PrivateLocation()
    {
        var location = new Location
        {
            FullName = "Private venue canary",
            City = "Private city canary",
            Country = "Private country canary",
            Tenant = null!
        };
        location.SetManualAddress("Private address canary", "1000");
        return location;
    }

    private static Explore.Domain.Event CreatePublicEvent(Guid tenantId, Guid eventId)
    {
        Explore.Domain.Event parentEvent = DataBuilder.EventWithStatus(EventStatusEnum.Published).Generate();
        parentEvent.Id = eventId;
        parentEvent.TenantId = tenantId;
        parentEvent.Title = "Public event";
        parentEvent.VisibilityTypeId = (int)VisibilityTypeEnum.Public;
        parentEvent.Timezone = "UTC";
        parentEvent.EventTimeZoneId = "UTC";
        return parentEvent;
    }

    private static async Task AssertPublicLocationAsync(
        Explore.Application.DTOs.Location.EventLocationPublicDto? eventLocation,
        Guid expectedEventLocationId,
        bool expectRoom)
    {
        await Assert.That(eventLocation).IsNotNull();
        await Assert.That(eventLocation!.EventLocationId).IsEqualTo(expectedEventLocationId);
        await Assert.That(eventLocation.State).IsEqualTo(EventLocationDisclosureState.Available);
        await Assert.That(eventLocation.Fields?.VenueName).IsEqualTo(PublicVenueName);
        await Assert.That(eventLocation.Fields?.RoomName).IsEqualTo(expectRoom ? PublicRoomName : null);
    }

    private static async Task AssertPublicCallsAsync(
        RecordingDisclosureService disclosureService,
        int expectedCallCount,
        int expectedRequestsPerCall)
    {
        await Assert.That(disclosureService.Calls.Count).IsEqualTo(expectedCallCount);
        await Assert.That(disclosureService.Calls.All(call => call.Count == expectedRequestsPerCall)).IsTrue();
        await Assert.That(disclosureService.Calls
            .SelectMany(call => call)
            .All(request => request.Purpose == EventLocationDisclosurePurpose.Public
                && request.RequesterUserId is null
                && request.TenantId != Guid.Empty
                && request.EventId != Guid.Empty
                && request.EventLocationId != Guid.Empty)).IsTrue();
    }

    private sealed class RecordingDisclosureService : IEventLocationDisclosureService
    {
        public List<IReadOnlyList<EventLocationDisclosureRequest>> Calls { get; } = [];

        public Task<IReadOnlyDictionary<Guid, EventLocationDisclosureResult>> ResolveManyAsync(
            IReadOnlyCollection<EventLocationDisclosureRequest> requests,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, EventLocationDisclosureResult>> ResolvePublicProgramAsync(
            IReadOnlyCollection<EventLocationDisclosureRequest> requests,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EventLocationDisclosureRequest[] requestArray = requests.ToArray();
            Calls.Add(requestArray);
            IReadOnlyDictionary<Guid, EventLocationDisclosureResult> results = requestArray
                .GroupBy(request => request.EventLocationId)
                .ToDictionary(
                    group => group.Key,
                    group =>
                    {
                        Guid?[] roomIds = group.Select(request => request.RoomId).Distinct().ToArray();
                        string? roomName = roomIds.Length == 1 && roomIds[0].HasValue
                            ? PublicRoomName
                            : null;
                        return EventLocationDisclosureResult.Public(
                            group.Key,
                            EventLocationDisclosureState.Available,
                            new EventLocationDisclosureValues(
                                City: "Brussels",
                                VenueName: PublicVenueName,
                                RoomName: roomName));
                    });
            return Task.FromResult(results);
        }
    }
}
