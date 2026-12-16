using Explore.Domain;
using Explore.Domain.Enums;

namespace Explore.Persistence.Security;

public static partial class PostgresPublicEventDetailContract
{
    private const string ProgramResult = "TABLE(placement_id uuid, tenant_id uuid, event_id uuid, location_id uuid, " +
        "created_at timestamp with time zone, policy_version integer, needs_privacy_review boolean, is_to_be_announced boolean, " +
        "full_details_audience_id integer, reveal_full_details_from_utc timestamp with time zone, show_country boolean, " +
        "show_city boolean, show_venue_name boolean, show_room_name boolean, show_street_address boolean, " +
        "show_postcode boolean, show_coordinates boolean, location_kind_id integer, location_privacy_state_id integer, " +
        "pii_erased_at_utc timestamp with time zone, pii_erasure_reason integer, full_name text, country text, city text, " +
        "owner_present boolean, owner_nonempty boolean, pii_present boolean, address_present boolean, postcode_present boolean, " +
        "street_address text, postcode text, latitude double precision, longitude double precision, room_id uuid, room_name text)";

    // A public database projection must not transfer a private home's address or owner to Runtime.
    // These are disclosure inputs. The C# evaluator applies the actual policy and release time.
    private static string ProgramLocations(SourceSql sql)
    {
        string owner = sql.Column<Location>("venue", "OwnerUserId");
        string kind = sql.Column<Location>("venue", "LocationKindId");
        string active = $"{sql.Column<Location>("venue", "LocationPrivacyStateId")} = {(int)LocationPrivacyStateEnum.Active}";
        string isActivePublicVenue = $"{kind} <> {(int)LocationKindEnum.PrivateHome} AND {owner} IS NULL AND {active}";
        string DisclosedColumn<T>(string alias, string field, string flag) =>
            $"CASE WHEN {isActivePublicVenue} AND NOT {sql.Column<EventLocation>("placement", "NeedsPrivacyReview")} " +
            $"AND {sql.Column<EventLocation>("placement", flag)} THEN {sql.Column<T>(alias, field)} END";
        // Match String.IsNullOrWhiteSpace without sending suppressed text to Runtime.
        string HasAddressField(string field) =>
            $"COALESCE({NotBlank(sql.Column<LocationPii>("address", field))}, false)";
        string PublishedPlacementExists<T>(string alias, string published) => $"""
            EXISTS (SELECT 1 FROM {sql.Table<T>()} {alias}
                WHERE {published}
                    AND {sql.Column<T>(alias, "EventLocationId")} = requested.placement_id
                    AND (requested.room_id IS NULL OR {sql.Column<T>(alias, "RoomId")} = requested.room_id))
            """;
        return $"""
            SELECT {sql.Column<EventLocation>("placement", "Id")}, {sql.Column<EventLocation>("placement", "TenantId")},
                {sql.Column<EventLocation>("placement", "EventId")}, {sql.Column<EventLocation>("placement", "LocationId")},
                {sql.Column<EventLocation>("placement", "CreatedAt")}, {sql.Column<EventLocation>("placement", "PolicyVersion")},
                {sql.Column<EventLocation>("placement", "NeedsPrivacyReview")}, {sql.Column<EventLocation>("placement", "IsToBeAnnounced")},
                {sql.Column<EventLocation>("placement", "FullDetailsAudienceId")}, {sql.Column<EventLocation>("placement", "RevealFullDetailsFromUtc")},
                {sql.Column<EventLocation>("placement", "ShowCountry")}, {sql.Column<EventLocation>("placement", "ShowCity")},
                {sql.Column<EventLocation>("placement", "ShowVenueName")}, {sql.Column<EventLocation>("placement", "ShowRoomName")},
                {sql.Column<EventLocation>("placement", "ShowStreetAddress")}, {sql.Column<EventLocation>("placement", "ShowPostcode")},
                {sql.Column<EventLocation>("placement", "ShowCoordinates")},
                {kind}, {sql.Column<Location>("venue", "LocationPrivacyStateId")}, {sql.Column<Location>("venue", "PiiErasedAtUtc")},
                {sql.Column<Location>("venue", "PiiErasureReason")}, {DisclosedColumn<Location>("venue", "FullName", "ShowVenueName")}::text,
                {DisclosedColumn<Location>("venue", "Country", "ShowCountry")}::text, {DisclosedColumn<Location>("venue", "City", "ShowCity")}::text,
                {owner} IS NOT NULL, {owner} IS NOT NULL AND {owner} <> '00000000-0000-0000-0000-000000000000'::uuid,
                {sql.Column<LocationPii>("address", "LocationId")} IS NOT NULL, {HasAddressField("Address")}, {HasAddressField("Postcode")},
                {DisclosedColumn<LocationPii>("address", "Address", "ShowStreetAddress")}::text,
                {DisclosedColumn<LocationPii>("address", "Postcode", "ShowPostcode")}::text,
                {DisclosedColumn<LocationPii>("address", "Latitude", "ShowCoordinates")},
                {DisclosedColumn<LocationPii>("address", "Longitude", "ShowCoordinates")},
                {sql.Column<LocationRoom>("room", "Id")}, {DisclosedColumn<LocationRoom>("room", "Name", "ShowRoomName")}::text
            FROM unnest(p_event_ids, p_placement_ids, p_room_ids) requested(event_id, placement_id, room_id)
            JOIN {sql.Table<Event>()} e ON {sql.Column<Event>("e", "Id")} = requested.event_id
            JOIN {sql.Table<EventLocation>()} placement ON {sql.Column<EventLocation>("placement", "Id")} = requested.placement_id
                AND {sql.Column<EventLocation>("placement", "EventId")} = requested.event_id AND {sql.Live<EventLocation>("placement")}
            LEFT JOIN {sql.Table<Location>()} venue ON {sql.Column<Location>("venue", "Id")} = {sql.Column<EventLocation>("placement", "LocationId")}
                AND {sql.Live<Location>("venue")}
            LEFT JOIN {sql.Table<LocationPii>()} address ON {sql.Column<LocationPii>("address", "LocationId")} = {sql.Column<Location>("venue", "Id")}
            LEFT JOIN {sql.Table<LocationRoom>()} room ON {sql.Column<LocationRoom>("room", "Id")} = requested.room_id
                AND {sql.Column<LocationRoom>("room", "LocationId")} = {sql.Column<Location>("venue", "Id")} AND {sql.Live<LocationRoom>("room")}
            WHERE {Eligible(sql)}
                AND (requested.room_id IS NULL OR {sql.Column<LocationRoom>("room", "Id")} IS NOT NULL)
                AND ({PublishedPlacementExists<EventSession>("program_session", PublishedSession(sql))}
                    OR {PublishedPlacementExists<EventSessionGroup>("session_group", PublishedGroup(sql))}
                    OR {PublishedPlacementExists<EventAgendaItem>("agenda_item", PublishedAgendaItem(sql))}
                    OR (requested.room_id IS NULL AND EXISTS (
                        SELECT 1 FROM {sql.Table<EventSessionAgendaItem>()} item
                        JOIN {sql.Table<EventSession>()} program_session
                            ON {sql.Column<EventSession>("program_session", "Id")} = {sql.Column<EventSessionAgendaItem>("item", "EventSessionId")}
                        WHERE {sql.Live<EventSessionAgendaItem>("item")} AND {PublishedSession(sql)}
                            AND {sql.Column<EventSessionAgendaItem>("item", "EventLocationId")} = requested.placement_id)))
            """;
    }
}
