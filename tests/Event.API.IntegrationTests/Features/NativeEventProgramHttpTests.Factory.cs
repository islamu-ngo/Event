using System.Net;
using System.Text.Json;
using Event.Persistence.IntegrationTests.Fixtures;
using Event.Api.IntegrationTests.Builders;
using Event.Api.IntegrationTests.Fixtures;
using Event.Api.IntegrationTests.Seeds;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Domain.Services.Scheduling;
using Explore.Domain.ValueObjects;
using Explore.Persistence;
using Explore.Persistence.Privacy.ErasureAuthority;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Api.IntegrationTests.Features;

public sealed partial class NativeEventProgramHttpTests
{
    private sealed class ProgramFactory : SignedHumanWebApplicationFactory
    {
        private readonly IInterceptor? _creationGraphInterceptor;
        private readonly RequestFailureMetadata _failure = new();

        private ProgramFactory(PostgreSqlContainerFixture? postgres, IInterceptor? creationGraphInterceptor)
            : base(postgres)
        {
            _creationGraphInterceptor = creationGraphInterceptor;
            AdditionalConfiguration["Authorization:Provider"] = "local";
        }

        public Guid OwnerId { get; private set; }
        public Guid? OrganizationId { get; private set; }
        public Guid OutsiderId { get; private set; }
        public Guid PublicId { get; private set; }
        public Guid PrivateId { get; private set; }
        public Guid DraftId { get; private set; }
        public Guid DeletedId { get; private set; }
        public Guid ForeignId { get; private set; }
        public Guid GroupId { get; private set; }
        public Guid LocationId { get; private set; }
        public Guid ForeignLocationId { get; private set; }
        public Guid ForeignRoomId { get; private set; }

        public static async Task<ProgramFactory> CreateAsync(
            PostgreSqlContainerFixture? postgres = null, int publicItemCount = 2, DateTime? revealFullDetailsFromUtc = null,
            IInterceptor? creationGraphInterceptor = null, bool organizerPublisher = false)
        {
            var factory = new ProgramFactory(postgres, creationGraphInterceptor);
            try
            {
                if (postgres is not null)
                    await postgres.ResetAsync();
                await using var seed = await factory.CreateSeedContextAsync();
                DateTime grantedAt = factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime.AddDays(-1);
                TenantScenarioSeed.TenantScenarioResult owner;
                if (organizerPublisher)
                {
                    var publisher = await TenantScenarioSeed.SeedActiveTenantWithOrganizationPublisherAsync(seed);
                    factory.OrganizationId = publisher.OrganizationId;
                    owner = new(publisher.TenantId, publisher.UserId, publisher.ActorId);
                }
                else
                {
                    owner = await TenantScenarioSeed.SeedActiveTenantWithUserAsync(seed);
                }
                var outsider = await TenantScenarioSeed.SeedActiveTenantWithUserAsync(seed);
                var foreign = await TenantScenarioSeed.SeedSecondaryTenantWithUserAsync(seed);
                factory.BindAccounts(seed, owner.UserId, outsider.UserId);
                await seed.SaveChangesAsync();
                await using var context = await factory.CreateSeedContextAsync(owner.TenantId);
                factory.OwnerId = owner.UserId;
                factory.OutsiderId = outsider.UserId;
                var published = Parent(owner, EventStatusEnum.Published, VisibilityTypeEnum.Public);
                var privateEvent = Parent(owner, EventStatusEnum.Published, VisibilityTypeEnum.Private);
                var draft = Parent(owner, EventStatusEnum.Draft, VisibilityTypeEnum.Public);
                var deleted = Parent(owner, EventStatusEnum.Published, VisibilityTypeEnum.Public);
                foreach (var parent in new[] { published, privateEvent, draft, deleted })
                {
                    context.Events.Add(parent);
                    context.EventRoleAssignments.Add(EventRoleAssignment.Create(owner.TenantId, parent.Id, owner.UserId,
                        (int)RoleEnum.EventOwner, EventRoleAssignmentStatus.Active, grantedAt, null, owner.UserId));
                    context.EventSessions.Add(Session(parent, "Managed draft item", EventSessionStatusEnum.Draft));
                }
                var location = new Location
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = owner.TenantId,
                    Tenant = null!,
                    FullName = "Approved venue",
                    City = "Hidden city",
                    Country = "Hidden country",
                    Timezone = "Europe/Brussels"
                };
                location.ClassifyAs(LocationKindEnum.CommercialVenue);
                location.SetManualAddress("Hidden street", "Hidden postcode");
                context.Locations.Add(location);
                var placement = EventLocation.CreatePhysical(owner.TenantId, published.Id, location.Id, owner.UserId,
                    new DateTime(2026, 7, 1, 8, 30, 0, DateTimeKind.Utc));
                context.EventLocations.Add(placement);
                context.EventLocationDisclosureAudits.Add(placement.CreateInitialDisclosureAudit());
                context.EventLocationDisclosureAudits.Add(placement.ChangeDisclosurePolicy(
                    EventLocationDisclosureFields.VenueName, LocationDisclosureAudienceEnum.Never, revealFullDetailsFromUtc,
                    placement.PolicyVersion, owner.UserId, EventLocationDisclosureAuditReasonEnum.OrganizerPolicyChange,
                    new DateTime(2026, 7, 2, 8, 30, 0, DateTimeKind.Utc),
                    needsPrivacyReview: false));
                var group = Group(published, "Published track", true, 1);
                group.AssignEventLocation(placement);
                var hiddenGroup = Group(published, "Draft track", false, 0);
                var deletedGroup = Group(published, "Deleted track", true, -1);
                deletedGroup.IsDeleted = true;
                context.EventSessionGroups.AddRange(group, hiddenGroup, deletedGroup);
                for (var index = 0; index < publicItemCount; index++)
                {
                    var session = Session(published, $"Public item {index:D3}", EventSessionStatusEnum.Published);
                    session.AssignEventLocation(placement);
                    context.EventSessions.Add(session);
                    // Primary selection beats a lower-order non-primary assignment.
                    context.EventSessionGroupSessions.Add(Assignment(published, session, group, true, publicItemCount - index));
                    context.EventSessionGroupSessions.Add(Assignment(published, session, hiddenGroup, false, 0));
                }
                var unassigned = Session(published, "Unassigned public item", EventSessionStatusEnum.Published);
                context.EventSessions.Add(unassigned);
                context.EventSessionGroupSessions.Add(Assignment(published, unassigned, deletedGroup, true, 0));
                var deletedSession = Session(published, "Deleted item", EventSessionStatusEnum.Published);
                deletedSession.IsDeleted = true;
                context.EventSessions.Add(deletedSession);
                var draftGroupSession = Session(published, "Draft-group public item", EventSessionStatusEnum.Published);
                context.EventSessions.Add(draftGroupSession);
                context.EventSessionGroupSessions.Add(Assignment(published, draftGroupSession, hiddenGroup, true, 1));
                var agenda = new EventAgendaItem
                {
                    Id = Guid.CreateVersion7(),
                    EventId = published.Id,
                    Event = published,
                    TenantId = owner.TenantId,
                    Tenant = null!,
                    Title = "Outside-window agenda"
                };
                agenda.Reschedule(UtcInstantRange.Create(new DateTimeOffset(2026, 7, 22, 9, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 7, 22, 10, 0, 0, TimeSpan.Zero)), "Europe/Brussels", new EventScheduleProjectionCalculator());
                context.EventAgendaItems.Add(agenda);
                published.RecalculateScheduleSummaryFromSessions();
                await context.SaveChangesAsync();
                deleted.IsDeleted = true;
                await context.SaveChangesAsync();
                await using var other = await factory.CreateSeedContextAsync(foreign.TenantId);
                var foreignEvent = Parent(foreign, EventStatusEnum.Published, VisibilityTypeEnum.Public);
                other.Events.Add(foreignEvent);
                other.EventSessions.Add(Session(foreignEvent, "Foreign item", EventSessionStatusEnum.Published));
                var foreignLocation = new Location
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = foreign.TenantId,
                    Tenant = null!,
                    FullName = "Foreign tenant venue",
                    City = "Foreign city",
                    Country = "Foreign country",
                    Timezone = "Europe/Brussels"
                };
                foreignLocation.ClassifyAs(LocationKindEnum.CommercialVenue);
                foreignLocation.SetManualAddress("Foreign street", "Foreign postcode");
                other.Locations.Add(foreignLocation);
                var foreignRoom = new LocationRoom
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = foreign.TenantId,
                    Tenant = null!,
                    LocationId = foreignLocation.Id,
                    Location = foreignLocation,
                    Name = "Foreign tenant room",
                    Slug = $"foreign-room-{Guid.CreateVersion7():N}"
                };
                other.LocationRooms.Add(foreignRoom);
                await other.SaveChangesAsync();
                factory.PublicId = published.Id;
                factory.PrivateId = privateEvent.Id;
                factory.DraftId = draft.Id;
                factory.DeletedId = deleted.Id;
                factory.ForeignId = foreignEvent.Id;
                factory.GroupId = group.Id;
                factory.LocationId = location.Id;
                factory.ForeignLocationId = foreignLocation.Id;
                factory.ForeignRoomId = foreignRoom.Id;
                return factory;
            }
            catch
            {
                await factory.DisposeAsync();
                throw;
            }
        }

        private static Explore.Domain.Event Parent(TenantScenarioSeed.TenantScenarioResult owner, EventStatusEnum status, VisibilityTypeEnum visibility)
        {
            var parent = new EventBuilder().WithActorId(owner.ActorId).WithTenantId(owner.TenantId)
                .WithStatus(status).WithVisibility(visibility)
                .WithSessionDates(new DateOnly(2026, 7, 21), new DateOnly(2026, 7, 21)).Build();
            parent.ApplyScheduleTimeZone("Europe/Brussels", new EventScheduleProjectionCalculator());
            return parent;
        }

        private static EventSession Session(Explore.Domain.Event parent, string title, EventSessionStatusEnum status)
        {
            var session = new EventSession(status)
            {
                Id = Guid.CreateVersion7(),
                EventId = parent.Id,
                Event = parent,
                TenantId = parent.TenantId,
                Tenant = null!,
                Title = title
            };
            session.Reschedule(UtcInstantRange.Create(new DateTimeOffset(2026, 7, 20, 23, 30, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 7, 21, 0, 30, 0, TimeSpan.Zero)), "Europe/Brussels", new EventScheduleProjectionCalculator());
            return session;
        }

        private static EventSessionGroup Group(Explore.Domain.Event parent, string name, bool published, int order) => new()
        {
            Id = Guid.CreateVersion7(),
            EventId = parent.Id,
            Event = parent,
            TenantId = parent.TenantId,
            Tenant = null!,
            Name = name,
            IsPublished = published,
            SortOrder = order
        };

        private static EventSessionGroupSession Assignment(Explore.Domain.Event parent, EventSession session, EventSessionGroup group, bool primary, int order) => new()
        {
            Id = Guid.CreateVersion7(),
            EventId = parent.Id,
            Event = parent,
            TenantId = parent.TenantId,
            Tenant = null!,
            EventSessionId = session.Id,
            EventSession = session,
            EventSessionGroupId = group.Id,
            EventSessionGroup = group,
            IsPrimary = primary,
            SortOrder = order
        };

        internal async Task<JsonElement> SummaryAsync(HttpClient client, string route)
        {
            using var response = await client.GetAsync(route);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK).Because(_failure.Metadata);
            return await JsonAsync(response);
        }

        public HttpClient Client(Guid userId)
        {
            var client = CreateClient();
            Authenticate(client, userId);
            return client;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.Insert(0, ServiceDescriptor.Singleton<IExceptionHandler>(_failure));
                if (_creationGraphInterceptor is null) return;
                services.ConfigureDbContext<ExploreDbContext>(
                    options => options.AddInterceptors(_creationGraphInterceptor), ServiceLifetime.Singleton);
                if (_creationGraphInterceptor is CreationGraphCommitFailure commit)
                    services.ConfigureDbContext<EmbeddedPrivacyErasureAuthorityDbContext>(
                        options => options.AddInterceptors(commit), ServiceLifetime.Singleton);
            });
        }
    }
}
