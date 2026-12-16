using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Domain.ValueObjects;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using static Explore.Persistence.Database.ProviderPrimitives.PublicEventDiscoveryProviderOperations;

namespace Explore.Persistence.Database.ProviderPrimitives;

internal static class PublicProgramLocationQuery
{
    internal static async Task<(IReadOnlyList<EventLocation> Placements, IReadOnlyList<LocationRoom> Rooms,
        IReadOnlyDictionary<Guid, LocationDisclosureSourcePresence> Sources)> ReadAsync(
        ExploreDbContext context, PublicEventDiscoveryReadBinding binding,
        IReadOnlyCollection<(Guid EventId, Guid EventLocationId, Guid? RoomId)> placements, CancellationToken cancellationToken)
    {
        var reader = new PublicEventProjectionReader(context, binding);
        var requested = placements.ToArray();
        var rows = await reader.ReadAsync(() =>
        {
            var tenantId = context.TenantFilterTenantId!.Value;
            string function = PostgresPublicEventDetailContract.ProgramFunctionSql(context);
            string sql = $"SELECT * FROM {function}({{0}}, {{1}}, {{2}}, {{3}})";
            return context.Database.SqlQueryRaw<PublishedPlacement>(sql, tenantId,
                    Identifiers("event_ids", requested.Select(item => item.EventId).ToArray()),
                    Identifiers("placement_ids", requested.Select(item => item.EventLocationId).ToArray()),
                    Identifiers("room_ids", requested.Select(item => item.RoomId).ToArray()))
                .AsNoTracking().Where(row => row.TenantId == tenantId).ToListAsync(cancellationToken);
        }, cancellationToken);

        var locations = rows.Select(row => MaterializePlacement(context, row)).ToArray();
        var rooms = rows.Where(row => row.RoomId.HasValue).DistinctBy(row => row.RoomId)
            .Select(row => MaterializeProjection<LocationRoom>(context, new()
            {
                [nameof(LocationRoom.Id)] = row.RoomId,
                [nameof(LocationRoom.LocationId)] = row.LocationId,
                [nameof(LocationRoom.TenantId)] = row.TenantId,
                [nameof(LocationRoom.Name)] = row.RoomName
            })).ToArray();
        var sources = rows.Where(row => row.LocationKindId.HasValue)
            .ToDictionary(row => row.PlacementId, row => new LocationDisclosureSourcePresence
            {
                OwnerPresent = row.OwnerPresent,
                OwnerNonempty = row.OwnerNonempty,
                PiiPresent = row.PiiPresent,
                AddressPresent = row.AddressPresent,
                PostcodePresent = row.PostcodePresent
            });
        return (locations, rooms, sources);
    }

    private static NpgsqlParameter Identifiers(string name, Array values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = values };

    private static EventLocation MaterializePlacement(ExploreDbContext context, PublishedPlacement row)
    {
        var placement = MaterializeProjection<EventLocation>(context, new()
        {
            [nameof(EventLocation.Id)] = row.PlacementId,
            [nameof(EventLocation.EventId)] = row.EventId,
            [nameof(EventLocation.TenantId)] = row.TenantId,
            [nameof(EventLocation.LocationId)] = row.LocationId,
            [nameof(EventLocation.CreatedAt)] = row.CreatedAt,
            [nameof(EventLocation.PolicyVersion)] = row.PolicyVersion,
            [nameof(EventLocation.NeedsPrivacyReview)] = row.NeedsPrivacyReview,
            [nameof(EventLocation.IsToBeAnnounced)] = row.IsToBeAnnounced,
            [nameof(EventLocation.FullDetailsAudienceId)] = row.FullDetailsAudienceId,
            [nameof(EventLocation.RevealFullDetailsFromUtc)] = row.RevealFullDetailsFromUtc,
            [nameof(EventLocation.ShowVenueName)] = row.ShowVenueName,
            [nameof(EventLocation.ShowCity)] = row.ShowCity,
            [nameof(EventLocation.ShowCountry)] = row.ShowCountry,
            [nameof(EventLocation.ShowRoomName)] = row.ShowRoomName,
            [nameof(EventLocation.ShowStreetAddress)] = row.ShowStreetAddress,
            [nameof(EventLocation.ShowPostcode)] = row.ShowPostcode,
            [nameof(EventLocation.ShowCoordinates)] = row.ShowCoordinates
        });
        if (row.LocationKindId is null) return placement;
        var location = MaterializeProjection<Location>(context, new()
        {
            [nameof(Location.Id)] = row.LocationId,
            [nameof(Location.TenantId)] = row.TenantId,
            [nameof(Location.LocationKindId)] = row.LocationKindId,
            [nameof(Location.LocationPrivacyStateId)] = row.LocationPrivacyStateId,
            [nameof(Location.PiiErasedAtUtc)] = row.PiiErasedAtUtc,
            [nameof(Location.PiiErasureReason)] = (LocationPrivacyErasureReasonEnum?)row.PiiErasureReason,
            [nameof(Location.FullName)] = row.FullName,
            [nameof(Location.Country)] = row.Country,
            [nameof(Location.City)] = row.City
        });
        if (row.PiiPresent && !row.OwnerPresent && row.LocationKindId != (int)LocationKindEnum.PrivateHome
            && row.LocationPrivacyStateId == (int)LocationPrivacyStateEnum.Active)
        {
            var address = MaterializeProjection<LocationPii>(context, new()
            {
                [nameof(LocationPii.LocationId)] = row.LocationId,
                [nameof(LocationPii.Address)] = row.StreetAddress,
                [nameof(LocationPii.Postcode)] = row.Postcode,
                [nameof(LocationPii.Latitude)] = row.Latitude,
                [nameof(LocationPii.Longitude)] = row.Longitude
            });
            Attach(location, nameof(Location.Pii), address);
        }
        Attach(placement, nameof(EventLocation.Location), location);
        return placement;

        void Attach(object owner, string navigation, object value) =>
            context.Model.FindEntityType(owner.GetType())!.FindNavigation(navigation)!.PropertyInfo!.SetValue(owner, value);
    }

    private sealed class PublishedPlacement
    {
        public Guid PlacementId { get; init; }
        public Guid EventId { get; init; }
        public Guid TenantId { get; init; }
        public Guid? LocationId { get; init; }
        public DateTime CreatedAt { get; init; }
        public int PolicyVersion { get; init; }
        public bool NeedsPrivacyReview { get; init; }
        public bool IsToBeAnnounced { get; init; }
        public int FullDetailsAudienceId { get; init; }
        public DateTime? RevealFullDetailsFromUtc { get; init; }
        public bool ShowCountry { get; init; }
        public bool ShowCity { get; init; }
        public bool ShowVenueName { get; init; }
        public bool ShowRoomName { get; init; }
        public bool ShowStreetAddress { get; init; }
        public bool ShowPostcode { get; init; }
        public bool ShowCoordinates { get; init; }
        public int? LocationKindId { get; init; }
        public int? LocationPrivacyStateId { get; init; }
        public DateTime? PiiErasedAtUtc { get; init; }
        public int? PiiErasureReason { get; init; }
        public string? FullName { get; init; }
        public string? Country { get; init; }
        public string? City { get; init; }
        public bool OwnerPresent { get; init; }
        public bool OwnerNonempty { get; init; }
        public bool PiiPresent { get; init; }
        public bool AddressPresent { get; init; }
        public bool PostcodePresent { get; init; }
        public string? StreetAddress { get; init; }
        public string? Postcode { get; init; }
        public double? Latitude { get; init; }
        public double? Longitude { get; init; }
        public Guid? RoomId { get; init; }
        public string? RoomName { get; init; }
    }
}
