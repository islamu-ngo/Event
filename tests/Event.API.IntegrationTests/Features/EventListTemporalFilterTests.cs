using System.Net;
using System.Text.Json;
using Event.Api.IntegrationTests.Builders;
using Event.Api.IntegrationTests.Fixtures;
using Event.Api.IntegrationTests.Seeds;
using Event.Testing.Persistence;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.Services.Scheduling;
using Explore.Domain.ValueObjects;
using Explore.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TUnit.Assertions;
using TUnit.Core;

namespace Event.Api.IntegrationTests.Features;

public sealed class EventListTemporalFilterTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = TestDatabase.ClockStart;
    private readonly TemporalHost _factory = new();
    private readonly HttpClient _client;

    public EventListTemporalFilterTests() => _client = _factory.CreateClient();

    private sealed class TemporalHost : CustomWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Database.Time);
            });
        }

        internal Task<ExploreDbContext> CreateContextAsync() =>
            Database.CreateTenantContextAsync(PlatformDefaults.DefaultTenantId);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Test]
    public async Task GetEvents_DefaultRequest_ExcludesPastEvents()
    {
        await SeedEventsAsync(PastSession(), UpcomingSession());

        var titles = await FetchEventTitlesAsync("/api/event");

        await Assert.That(titles.Count).IsEqualTo(1);
        await Assert.That(titles[0]).IsEqualTo("Upcoming Next Week");
    }

    [Test]
    public async Task GetEvents_ViewUpcomingAndOngoing_BlazorDefault_ExcludesPastEvents()
    {
        await SeedEventsAsync(PastSession(), UpcomingSession());

        var titles = await FetchEventTitlesAsync("/api/event?view=UpcomingAndOngoing");

        await Assert.That(titles.Count).IsEqualTo(1);
        await Assert.That(titles[0]).IsEqualTo("Upcoming Next Week");
    }

    [Test]
    public async Task GetEvents_ViewUpcomingAndOngoing_IncludesOngoingEvents()
    {
        await SeedEventsAsync(PastSession(), OngoingSession(), UpcomingSession());

        var titles = await FetchEventTitlesAsync("/api/event?view=UpcomingAndOngoing");

        await Assert.That(titles.Count).IsEqualTo(2);
        await Assert.That(titles).Contains("Ongoing Now");
        await Assert.That(titles).Contains("Upcoming Next Week");
    }

    [Test]
    public async Task GetEvents_ViewPast_ReturnsOnlyPastEvents()
    {
        await SeedEventsAsync(PastSession(), UpcomingSession());

        var titles = await FetchEventTitlesAsync("/api/event?view=Past");

        await Assert.That(titles.Count).IsEqualTo(1);
        await Assert.That(titles[0]).IsEqualTo("Past Days Ago");
    }

    [Test]
    public async Task GetEvents_ViewAll_ReturnsAllPublishedEvents()
    {
        await SeedEventsAsync(PastSession(), UpcomingSession());

        var titles = await FetchEventTitlesAsync("/api/event?view=All");

        await Assert.That(titles.Count).IsEqualTo(2);
    }

    [Test]
    public async Task GetEvents_WithExplicitDateRange_BypassesTemporalFilter_AndReturnsPastEvents()
    {
        await SeedEventsAsync(PastSessionDaysAgo(10));

        var dateFrom = DateOnly.FromDateTime(Now.UtcDateTime.AddDays(-30));
        var dateTo = DateOnly.FromDateTime(Now.UtcDateTime.AddDays(-1));
        var url = $"/api/event?dateFrom={dateFrom:O}&dateTo={dateTo:O}";

        var titles = await FetchEventTitlesAsync(url);

        await Assert.That(titles).Contains("Past Days Ago");
    }

    private static (string Title, DateTimeOffset Start, DateTimeOffset End) PastSession() =>
        ("Past Days Ago", Now.AddDays(-3), Now.AddDays(-3).AddHours(2));

    private static (string Title, DateTimeOffset Start, DateTimeOffset End) PastSessionDaysAgo(int days) =>
        ("Past Days Ago", Now.AddDays(-days), Now.AddDays(-days).AddHours(2));

    private static (string Title, DateTimeOffset Start, DateTimeOffset End) OngoingSession() =>
        ("Ongoing Now", Now.AddHours(-1), Now.AddHours(2));

    private static (string Title, DateTimeOffset Start, DateTimeOffset End) UpcomingSession() =>
        ("Upcoming Next Week", Now.AddDays(7), Now.AddDays(7).AddHours(2));

    private async Task SeedEventsAsync(params (string Title, DateTimeOffset Start, DateTimeOffset End)[] sessions)
    {
        await using var dbContext = await _factory.CreateContextAsync();
        var owner = await TenantScenarioSeed.SeedActiveTenantWithUserAsync(dbContext);
        foreach (var session in sessions)
        {
            var ev = new EventBuilder()
                .WithTitle(session.Title)
                .WithActorId(owner.ActorId)
                .WithTenantId(owner.TenantId)
                .WithStatus(EventStatusEnum.Published)
                .WithVisibility(VisibilityTypeEnum.Public)
                .WithSessionDates(
                    DateOnly.FromDateTime(session.Start.UtcDateTime),
                    DateOnly.FromDateTime(session.End.UtcDateTime))
                .Build();
            var es = CreateSession(owner.TenantId, ev, session.Start, session.End);
            ev.Sessions.Add(es);
            ev.RecalculateScheduleSummaryFromSessions();
            dbContext.Events.Add(ev);
        }

        await dbContext.SaveChangesAsync();
    }

    private async Task<List<string>> FetchEventTitlesAsync(string url)
    {
        using var response = await _client.GetAsync(url);
        var content = await response.Content.ReadAsStringAsync();
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"GET {url} returned {response.StatusCode}. Body: {content}");
        }

        using var json = JsonDocument.Parse(content);
        return json.RootElement
            .GetProperty("_embedded")
            .GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("event").GetProperty("title").GetString() ?? string.Empty)
            .ToList();
    }

    private static EventSession CreateSession(
        Guid tenantId,
        Explore.Domain.Event @event,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt)
    {
        var session = new EventSession(EventSessionStatusEnum.Published)
        {
            Id = Guid.CreateVersion7(),
            EventId = @event.Id,
            Event = @event,
            TenantId = tenantId,
            Tenant = null!,
            LocationId = null,
            Location = null!,
            EventSessionKindId = (int)EventSessionKindEnum.Talk,
            RegistrationModeId = 1,
            Title = @event.Title,
            SortOrder = 1,
            ConcurrencyStamp = Guid.CreateVersion7()
        };
        session.Reschedule(UtcInstantRange.Create(startsAt, endsAt), "UTC", new EventScheduleProjectionCalculator());
        return session;
    }
}
