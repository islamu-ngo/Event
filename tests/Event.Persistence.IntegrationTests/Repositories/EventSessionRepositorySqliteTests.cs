using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Domain.Services.Scheduling;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.QueryFilters;
using Microsoft.EntityFrameworkCore;
using TUnit.Assertions;
using TUnit.Core;
using DomainEvent = Explore.Domain.Event;

namespace Event.Persistence.IntegrationTests.Repositories;

public sealed class EventSessionRepositorySqliteTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task GetSessionsByEvent_OnSqlite_ReturnsStartTimeAscending()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
        var (@event, _) = await SeedEventAsync(database, context, tenantId);
        DateTimeOffset later = new(2026, 8, 15, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset earlier = new(2026, 8, 15, 9, 0, 0, TimeSpan.Zero);
        context.EventSessions.AddRange(
            CreateSession(@event, "Later", later),
            CreateSession(@event, "Earlier", earlier));
        await context.SaveChangesAsync();

        var repository = new EventSessionRepository(context, new Microsoft.AspNetCore.Http.HttpContextAccessor());
        List<EventSession> sessions = await repository.GetSessionsByEvent(@event.Id);

        await Assert.That(sessions).Count().IsEqualTo(2);
        await Assert.That(sessions[0].StartTime).IsEqualTo(earlier);
        await Assert.That(sessions[1].StartTime).IsEqualTo(later);
    }

    [Test]
    public async Task GetPublicSessionsByEvent_OnSqlite_OrdersByAbsoluteStartTime()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
        var (@event, _) = await SeedEventAsync(database, context, tenantId, EventStatusEnum.Published);
        DateTimeOffset earlier = new(2026, 8, 15, 10, 0, 0, TimeSpan.FromHours(2));
        DateTimeOffset later = new(2026, 8, 15, 9, 0, 0, TimeSpan.Zero);
        var laterSession = CreateSession(@event, "Later instant", later);
        var earlierSession = CreateSession(@event, "Earlier instant", earlier);
        context.EventSessions.AddRange(laterSession, earlierSession);
        await context.SaveChangesAsync();

        var sessions = await new EventSessionRepository(context, new Microsoft.AspNetCore.Http.HttpContextAccessor())
            .GetPublicSessionsByEventAsync(@event.Id, CancellationToken.None);

        await Assert.That(sessions.Select(session => session.Id))
            .IsEquivalentTo([earlierSession.Id, laterSession.Id]);
        await Assert.That(sessions[0].Id).IsEqualTo(earlierSession.Id);
        await Assert.That(sessions[1].Id).IsEqualTo(laterSession.Id);
    }

    [Test]
    public async Task MoveToEventAsync_OnPrefixedSqlite_UsesMappedSessionTable()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
        MoveGraph graph = await SeedMoveGraphAsync(database, context, tenantId);
        await using var transaction = await context.Database.BeginTransactionAsync();

        await new EventSessionRepository(context, new Microsoft.AspNetCore.Http.HttpContextAccessor()).MoveToEventAsync(
            graph.Session,
            graph.TargetEvent.Id,
            graph.TargetPlacement,
            roomId: null,
            CancellationToken.None);
        await transaction.CommitAsync();

        context.ChangeTracker.Clear();
        EventSession moved = await context.EventSessions.SingleAsync(item => item.Id == graph.Session.Id);
        await Assert.That(moved.EventId).IsEqualTo(graph.TargetEvent.Id);
        await Assert.That(moved.EventLocationId).IsEqualTo(graph.TargetPlacement.Id);
        await Assert.That(moved.LocationId).IsEqualTo(graph.Location.Id);
        await Assert.That(moved.EventDayId).IsNull();
    }

    [Test]
    public async Task MoveToEventAsync_OnPrefixedSqlite_UsesMappedAgendaTable()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
        MoveGraph graph = await SeedMoveGraphAsync(database, context, tenantId);
        await using var transaction = await context.Database.BeginTransactionAsync();

        await new EventAgendaItemRepository(context, new Microsoft.AspNetCore.Http.HttpContextAccessor()).MoveToEventAsync(
            graph.AgendaItem,
            graph.TargetEvent.Id,
            graph.TargetPlacement,
            roomId: null,
            CancellationToken.None);
        await transaction.CommitAsync();

        context.ChangeTracker.Clear();
        EventAgendaItem moved = await context.EventAgendaItems.SingleAsync(item => item.Id == graph.AgendaItem.Id);
        await Assert.That(moved.EventId).IsEqualTo(graph.TargetEvent.Id);
        await Assert.That(moved.EventLocationId).IsEqualTo(graph.TargetPlacement.Id);
        await Assert.That(moved.LocationId).IsEqualTo(graph.Location.Id);
        await Assert.That(moved.EventDayId).IsNull();
    }

    [Test]
    public async Task MoveSessionToEvent_WhenAmbientTenantDiffers_RejectsTheMove()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext ownerContext = await database.CreateTenantContextAsync(tenantId);
        MoveGraph graph = await SeedMoveGraphAsync(database, ownerContext, tenantId);
        ownerContext.ChangeTracker.Clear();

        await using ExploreDbContext foreignContext = await database.CreateTenantContextAsync(Guid.CreateVersion7());
        await using var transaction = await foreignContext.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EventSessionRepository(foreignContext, new Microsoft.AspNetCore.Http.HttpContextAccessor()).MoveToEventAsync(
                graph.Session,
                graph.TargetEvent.Id,
                graph.TargetPlacement,
                roomId: null,
                CancellationToken.None));

        await transaction.RollbackAsync();
        EventSession unchanged = await ownerContext.EventSessions.SingleAsync(item => item.Id == graph.Session.Id);
        await Assert.That(unchanged.EventId).IsNotEqualTo(graph.TargetEvent.Id);
        await Assert.That(unchanged.EventLocationId).IsNotEqualTo(graph.TargetPlacement.Id);
    }

    [Test]
    public async Task MoveAgendaItemToEvent_WhenAmbientTenantDiffers_RejectsTheMove()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext ownerContext = await database.CreateTenantContextAsync(tenantId);
        MoveGraph graph = await SeedMoveGraphAsync(database, ownerContext, tenantId);
        ownerContext.ChangeTracker.Clear();

        await using ExploreDbContext foreignContext = await database.CreateTenantContextAsync(Guid.CreateVersion7());
        await using var transaction = await foreignContext.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EventAgendaItemRepository(foreignContext, new Microsoft.AspNetCore.Http.HttpContextAccessor()).MoveToEventAsync(
                graph.AgendaItem,
                graph.TargetEvent.Id,
                graph.TargetPlacement,
                roomId: null,
                CancellationToken.None));

        await transaction.RollbackAsync();
        EventAgendaItem unchanged = await ownerContext.EventAgendaItems.SingleAsync(item => item.Id == graph.AgendaItem.Id);
        await Assert.That(unchanged.EventId).IsNotEqualTo(graph.TargetEvent.Id);
        await Assert.That(unchanged.EventLocationId).IsNotEqualTo(graph.TargetPlacement.Id);
    }

    [Test]
    public async Task MoveSessionToEvent_WhenSoftDeleted_RejectsTheMove()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
        MoveGraph graph = await SeedMoveGraphAsync(database, context, tenantId);
        await context.EventSessions
            .Where(item => item.Id == graph.Session.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IsDeleted, true));
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EventSessionRepository(context, new Microsoft.AspNetCore.Http.HttpContextAccessor()).MoveToEventAsync(
                graph.Session,
                graph.TargetEvent.Id,
                graph.TargetPlacement,
                roomId: null,
                CancellationToken.None));

        await transaction.RollbackAsync();
        EventSession unchanged = await context.EventSessions
            .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .SingleAsync(item => item.Id == graph.Session.Id);
        await Assert.That(unchanged.EventId).IsNotEqualTo(graph.TargetEvent.Id);
        await Assert.That(unchanged.IsDeleted).IsTrue();
    }

    [Test]
    public async Task MoveAgendaItemToEvent_WhenSoftDeleted_RejectsTheMove()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using ExploreDbContext context = await database.CreateTenantContextAsync(tenantId);
        MoveGraph graph = await SeedMoveGraphAsync(database, context, tenantId);
        await context.EventAgendaItems
            .Where(item => item.Id == graph.AgendaItem.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IsDeleted, true));
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EventAgendaItemRepository(context, new Microsoft.AspNetCore.Http.HttpContextAccessor()).MoveToEventAsync(
                graph.AgendaItem,
                graph.TargetEvent.Id,
                graph.TargetPlacement,
                roomId: null,
                CancellationToken.None));

        await transaction.RollbackAsync();
        EventAgendaItem unchanged = await context.EventAgendaItems
            .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .SingleAsync(item => item.Id == graph.AgendaItem.Id);
        await Assert.That(unchanged.EventId).IsNotEqualTo(graph.TargetEvent.Id);
        await Assert.That(unchanged.IsDeleted).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AgendaByEvent_OnSqlite_PreservesSortPriorityInstantChronologyAndVisibility(bool publicOnly)
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid tenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using var context = await database.CreateTenantContextAsync(tenantId);
        var (parent, _) = await SeedEventAsync(database, context, tenantId, EventStatusEnum.Published);
        var hiddenDay = new EventDay
        {
            Id = Guid.CreateVersion7(),
            EventId = parent.Id,
            Event = parent,
            TenantId = tenantId,
            Tenant = null!,
            LocalDate = new DateOnly(2026, 8, 15),
            IsPublished = false
        };
        var later = AgendaItem(parent, "Later instant", 1, new DateTimeOffset(2026, 8, 15, 9, 0, 0, TimeSpan.Zero));
        var earlier = AgendaItem(parent, "Earlier instant", 1, new DateTimeOffset(2026, 8, 15, 10, 0, 0, TimeSpan.FromHours(2)));
        var priority = AgendaItem(parent, "Priority before chronology", 0, new DateTimeOffset(2026, 8, 15, 14, 0, 0, TimeSpan.Zero));
        var unpublishedDayItem = AgendaItem(parent, "Unpublished day", 2, earlier.StartTime);
        unpublishedDayItem.EventDayId = hiddenDay.Id;
        unpublishedDayItem.EventDay = hiddenDay;
        var deleted = AgendaItem(parent, "Deleted", -1, earlier.StartTime);
        deleted.IsDeleted = true;
        context.AddRange(hiddenDay, later, unpublishedDayItem, deleted, earlier, priority);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var repository = new EventAgendaItemRepository(context, new Microsoft.AspNetCore.Http.HttpContextAccessor());
        Func<Guid, CancellationToken, Task<List<EventAgendaItem>>> read = publicOnly
            ? repository.GetPublicByEventAsync : repository.GetByEventAsync;
        var items = await read(parent.Id, CancellationToken.None);
        Guid[] expected = publicOnly
            ? [priority.Id, earlier.Id, later.Id]
            : [priority.Id, earlier.Id, later.Id, unpublishedDayItem.Id];
        await Assert.That(items.Select(item => item.Id).SequenceEqual(expected)).IsTrue();
        await Assert.That(context.ChangeTracker.Entries<EventAgendaItem>()).IsEmpty();
        await Assert.That(await read(Guid.CreateVersion7(), CancellationToken.None)).IsEmpty();

        await using var foreignContext = await database.CreateTenantContextAsync(Guid.CreateVersion7());
        var foreignRepository = new EventAgendaItemRepository(foreignContext, new Microsoft.AspNetCore.Http.HttpContextAccessor());
        var foreignItems = publicOnly
            ? await foreignRepository.GetPublicByEventAsync(parent.Id, CancellationToken.None)
            : await foreignRepository.GetByEventAsync(parent.Id, CancellationToken.None);
        await Assert.That(foreignItems).IsEmpty();
    }

    private static EventAgendaItem AgendaItem(DomainEvent parent, string title, int order, DateTimeOffset start)
    {
        var item = new EventAgendaItem
        {
            Id = Guid.CreateVersion7(),
            EventId = parent.Id,
            Event = parent,
            TenantId = parent.TenantId,
            Tenant = null!,
            Title = title,
            SortOrder = order,
            StartTime = start,
            EndTime = start.AddMinutes(30)
        };
        item.ReprojectLocalTimes("UTC", new EventScheduleProjectionCalculator());
        return item;
    }


    private static async Task<(DomainEvent Event, Guid UserId)> SeedEventAsync(
        TestDatabase database, ExploreDbContext context, Guid tenantId, EventStatusEnum status = EventStatusEnum.Draft)
    {
        var user = await new UserBuilder().WithName("Session", "Owner").SaveAsync(database);
        var actor = new Actor
        {
            Id = Guid.CreateVersion7(),
            Pii = new ActorPii { DisplayName = "Session SQLite Actor" },
            ActorTypeId = (int)ActorTypeEnum.User,
            ActorType = null!,
            UserId = user.Id,
            CreatedAt = database.Time.GetUtcNow().UtcDateTime
        };
        await using (var global = await database.CreateGlobalContextAsync())
        {
            global.Actors.Add(actor);
            await global.SaveChangesAsync();
        }
        var @event = new DomainEvent(status)
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Tenant = null!,
            Title = "Session SQLite Event",
            EventProvenanceTypeId = (int)EventProvenanceTypeEnum.OrganizerCreated,
            ActorId = actor.Id,
            Actor = null!,
            OrganizerActorId = actor.Id,
            EventTypeId = 1,
            AudienceGenderId = 1,
            AudienceAgeId = 1,
            VisibilityTypeId = 1,
            VisibilityType = null!,
            EventStatus = null!,
            EventFormatId = 1,
            EventFormat = null!,
            TotalViews = 0,
            ConcurrencyStamp = Guid.CreateVersion7()
        };
        context.Events.Add(@event);
        if (status == EventStatusEnum.Published)
        {
            context.TenantUsers.Add(new TenantUser
            {
                TenantId = tenantId,
                Tenant = null!,
                UserId = user.Id,
                User = null!,
                ActorId = actor.Id,
                StatusId = (int)TenantUserStatusEnum.Active
            });
        }
        await context.SaveChangesAsync();
        return (@event, user.Id);
    }

    private static async Task<MoveGraph> SeedMoveGraphAsync(TestDatabase database, ExploreDbContext context, Guid tenantId)
    {
        var (sourceEvent, actorUserId) = await SeedEventAsync(database, context, tenantId);
        var targetEvent = new DomainEvent(EventStatusEnum.Draft)
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Tenant = null!,
            Title = "Target Session SQLite Event",
            EventProvenanceTypeId = (int)EventProvenanceTypeEnum.OrganizerCreated,
            ActorId = sourceEvent.ActorId,
            Actor = null!,
            OrganizerActorId = sourceEvent.OrganizerActorId,
            EventTypeId = 1,
            AudienceGenderId = 1,
            AudienceAgeId = 1,
            VisibilityTypeId = 1,
            VisibilityType = null!,
            EventStatus = null!,
            EventFormatId = 1,
            EventFormat = null!,
            TotalViews = 0,
            ConcurrencyStamp = Guid.CreateVersion7()
        };
        var location = new Location
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Tenant = null!,
            FullName = "Prefixed SQLite Venue",
            Country = "BE",
            City = "Brussels"
        };
        var createdAtUtc = new DateTime(2026, 8, 16, 8, 0, 0, DateTimeKind.Utc);
        EventLocation sourcePlacement = EventLocation.CreatePhysical(
            tenantId,
            sourceEvent.Id,
            location.Id,
            actorUserId,
            createdAtUtc);
        EventLocation targetPlacement = EventLocation.CreatePhysical(
            tenantId,
            targetEvent.Id,
            location.Id,
            actorUserId,
            createdAtUtc);
        EventSession session = CreateSession(
            sourceEvent,
            "Session move uses mapped table",
            new DateTimeOffset(2026, 8, 16, 9, 0, 0, TimeSpan.Zero));
        session.AssignEventLocation(sourcePlacement);
        var agendaItem = new EventAgendaItem
        {
            Id = Guid.CreateVersion7(),
            EventId = sourceEvent.Id,
            Event = null!,
            TenantId = tenantId,
            Tenant = null!,
            Title = "Agenda move uses mapped table",
            StartTime = new DateTimeOffset(2026, 8, 16, 10, 0, 0, TimeSpan.Zero),
            EndTime = new DateTimeOffset(2026, 8, 16, 10, 30, 0, TimeSpan.Zero),
            SortOrder = 1
        };
        agendaItem.ReprojectLocalTimes("UTC", new EventScheduleProjectionCalculator());
        agendaItem.AssignEventLocation(sourcePlacement);
        context.AddRange(targetEvent, location, sourcePlacement, targetPlacement, session, agendaItem);
        await context.SaveChangesAsync();
        return new MoveGraph(targetEvent, location, targetPlacement, session, agendaItem);
    }

    private static EventSession CreateSession(DomainEvent @event, string title, DateTimeOffset startTime) => new(EventSessionStatusEnum.Published)
    {
        Id = Guid.CreateVersion7(),
        EventId = @event.Id,
        Event = null!,
        TenantId = @event.TenantId,
        Tenant = null!,
        Title = title,
        StartTime = startTime,
        EndTime = startTime.AddHours(1),
        RegistrationModeId = (int)RegistrationModeEnum.Open,
        ConcurrencyStamp = Guid.CreateVersion7()
    };

    private sealed record MoveGraph(
        DomainEvent TargetEvent,
        Location Location,
        EventLocation TargetPlacement,
        EventSession Session,
        EventAgendaItem AgendaItem);
}
