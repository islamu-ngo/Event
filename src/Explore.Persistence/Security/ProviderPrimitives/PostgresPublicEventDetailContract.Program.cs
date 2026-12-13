using System.Text.Json;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.Database.ProviderPrimitives;

namespace Explore.Persistence.Security;

public static partial class PostgresPublicEventDetailContract
{
    // Program eligibility intentionally retains the existing closed-session rule,
    // not discovery's broader explicit open-ended occurrence rule.
    private static string ProgramSessions(SourceSql sql)
    {
        string SessionColumn(string property) => sql.Column<EventSession>("program_session", property);
        string aspect = $"""
            (SELECT {sql.Projection<EventSessionIslamicAspect>("islamic_aspect", "EventSessionId", "StartTimeType",
                "ReferencePrayer", "OffsetMinutes", "EndReferencePrayer", "EndOffsetMinutes",
                "RequiresWudu", "RitualRequirementsJson")}
                FROM {sql.Table<EventSessionIslamicAspect>()} islamic_aspect
                WHERE {sql.Column<EventSessionIslamicAspect>("islamic_aspect", "EventSessionId")} = {SessionColumn("Id")})
            """;
        string assignments = $"""
            COALESCE((SELECT pg_catalog.jsonb_agg(
                {sql.Projection<EventSessionGroupSession>("group_assignment", "Id", "TenantId", "EventId",
                    "EventSessionId", "EventSessionGroupId", "IsPrimary", "SortOrder")})
                FROM {sql.Table<EventSessionGroupSession>()} group_assignment
                JOIN {sql.Table<EventSessionGroup>()} session_group
                    ON {sql.Column<EventSessionGroup>("session_group", "Id")} = {sql.Column<EventSessionGroupSession>("group_assignment", "EventSessionGroupId")}
                WHERE {sql.Live<EventSessionGroupSession>("group_assignment")} AND {sql.Live<EventSessionGroup>("session_group")}
                    AND {sql.Column<EventSessionGroupSession>("group_assignment", "EventId")} = {SessionColumn("EventId")}
                    AND {sql.Column<EventSessionGroupSession>("group_assignment", "EventSessionId")} = {SessionColumn("Id")}
                    AND {sql.Column<EventSessionGroup>("session_group", "EventId")} = {SessionColumn("EventId")}
                    AND {sql.Column<EventSessionGroup>("session_group", "IsPublished")}), '[]'::jsonb)
            """;
        return $"""
            COALESCE((SELECT pg_catalog.jsonb_agg(
                {sql.Projection<EventSession>("program_session", "Id", "TenantId", "EventId", "EventDayId",
                    "ConcurrencyStamp", "Title", "Description", "Slug", "StartTime", "EndTime", "EndTimeType",
                    "LocalStartDate", "LocalEndDate", "LocalStartTime", "LocalEndTime",
                    "LocalStartMinuteOfDay", "LocalEndMinuteOfDay", "SortOrder", "EventSessionKindId",
                    "EventSessionStatusId", "RegistrationModeId", "MaxAudienceAttendees", "CurrentAudienceAttendees",
                    "EventLocationId", "RoomId", "FeaturedImageId")}
                || pg_catalog.jsonb_build_object(
                    {Lookup<EventSessionKind>(sql, "EventSessionKind", SessionColumn("EventSessionKindId"))},
                    {Lookup<RegistrationMode>(sql, "RegistrationMode", SessionColumn("RegistrationModeId"))},
                    'IslamicAspect',{aspect}, 'SessionGroups',{assignments})
                ORDER BY {SessionColumn("StartTime")}, {SessionColumn("Id")})
                FROM {sql.Table<EventSession>()} program_session
                WHERE {PublishedSession(sql)}), '[]'::jsonb)
            """;
    }

    private static string PublishedSession(SourceSql sql) => $"""
        {sql.Live<EventSession>("program_session")} AND {sql.Column<EventSession>("program_session", "EventId")} = {sql.Column<Event>("e", "Id")}
        AND {sql.Column<EventSession>("program_session", "EventSessionStatusId")} = {(int)EventSessionStatusEnum.Published}
        AND {sql.Column<EventSession>("program_session", "StartTime")} IS NOT NULL AND {sql.Column<EventSession>("program_session", "EndTime")} IS NOT NULL
        AND {PublishedProgramDay(sql, sql.Column<EventSession>("program_session", "EventDayId"), sql.Column<EventSession>("program_session", "EventId"))}
        """;

    private static string PublishedGroup(SourceSql sql) => $"""
        {sql.Live<EventSessionGroup>("session_group")}
        AND {sql.Column<EventSessionGroup>("session_group", "EventId")} = {sql.Column<Event>("e", "Id")}
        AND {sql.Column<EventSessionGroup>("session_group", "IsPublished")}
        """;

    private static string PublishedAgendaItem(SourceSql sql) => $"""
        {sql.Live<EventAgendaItem>("agenda_item")}
        AND {sql.Column<EventAgendaItem>("agenda_item", "EventId")} = {sql.Column<Event>("e", "Id")}
        AND {PublishedProgramDay(sql, sql.Column<EventAgendaItem>("agenda_item", "EventDayId"), sql.Column<EventAgendaItem>("agenda_item", "EventId"))}
        """;

    private static string PublishedProgramDay(SourceSql sql, string dayId, string eventId) => $"""
        ({dayId} IS NULL OR EXISTS (SELECT 1 FROM {sql.Table<EventDay>()} program_day
            WHERE {sql.Live<EventDay>("program_day")} AND {sql.Column<EventDay>("program_day", "Id")} = {dayId}
                AND {sql.Column<EventDay>("program_day", "EventId")} = {eventId}
                AND {sql.Column<EventDay>("program_day", "IsPublished")}))
        """;

    private static string ProgramGroups(SourceSql sql) => $"""
        COALESCE((SELECT pg_catalog.jsonb_agg(
            {sql.Projection<EventSessionGroup>("session_group", "Id", "TenantId", "EventId", "Name", "Slug", "Description",
                "Color", "SortOrder", "IsPublished", "EventLocationId", "RoomId")}
            ORDER BY {sql.Column<EventSessionGroup>("session_group", "SortOrder")}, {sql.Column<EventSessionGroup>("session_group", "Name")})
            FROM {sql.Table<EventSessionGroup>()} session_group WHERE {PublishedGroup(sql)}), '[]'::jsonb)
        """;

    private static string ProgramAgenda(SourceSql sql) => $"""
        COALESCE((SELECT pg_catalog.jsonb_agg(
            {sql.Projection<EventAgendaItem>("agenda_item", "Id", "TenantId", "EventId", "EventDayId", "Title", "Description",
                "StartTime", "EndTime", "LocalStartDate", "LocalEndDate", "LocalStartTime", "LocalEndTime",
                "SortOrder", "EventLocationId", "RoomId", "KindId")}
            ORDER BY {sql.Column<EventAgendaItem>("agenda_item", "SortOrder")}, {sql.Column<EventAgendaItem>("agenda_item", "StartTime")})
            FROM {sql.Table<EventAgendaItem>()} agenda_item WHERE {PublishedAgendaItem(sql)}), '[]'::jsonb)
        """;

    private static void MaterializeProgram(ExploreDbContext context, Event parent, JsonElement row)
    {
        var groups = row.GetProperty("SessionGroups").EnumerateArray().Select(value =>
            PublicEventDiscoveryProviderOperations.Materialize<EventSessionGroup>(context, value)).ToDictionary(group => group.Id);
        foreach (var group in groups.Values)
        {
            group.Event = parent;
            parent.SessionGroups.Add(group);
        }
        foreach (var value in row.GetProperty("Sessions").EnumerateArray())
        {
            var session = PublicEventDiscoveryProviderOperations.Materialize<EventSession>(context, value);
            session.Event = parent;
            session.EventSessionKind = Optional<EventSessionKind>(value, "EventSessionKind");
            session.RegistrationMode = Optional<RegistrationMode>(value, "RegistrationMode");
            session.IslamicAspect = Optional<EventSessionIslamicAspect>(value, "IslamicAspect");
            foreach (var assignmentValue in value.GetProperty("SessionGroups").EnumerateArray())
            {
                var assignment = PublicEventDiscoveryProviderOperations.Materialize<EventSessionGroupSession>(context, assignmentValue);
                assignment.Event = parent;
                assignment.EventSession = session;
                assignment.EventSessionGroup = groups[assignment.EventSessionGroupId];
                session.SessionGroups.Add(assignment);
                assignment.EventSessionGroup.Sessions.Add(assignment);
            }
            parent.Sessions.Add(session);
        }
        foreach (var value in row.GetProperty("AgendaItems").EnumerateArray())
        {
            var item = PublicEventDiscoveryProviderOperations.Materialize<EventAgendaItem>(context, value);
            item.Event = parent;
            parent.AgendaItems.Add(item);
        }

        T? Optional<T>(JsonElement value, string property) where T : class =>
            value.GetProperty(property) is { ValueKind: not JsonValueKind.Null } nested
                ? PublicEventDiscoveryProviderOperations.Materialize<T>(context, nested) : null;
    }
}
