using Explore.Domain;

namespace Explore.Persistence.Security;

public static partial class PostgresPublicEventDetailContract
{
    private const string TagRoutine = "public_event_tags";
    private const string TagSignature = "uuid,uuid";
    private const string TagResult = "TABLE(assignment_id uuid, tenant_id uuid, event_id uuid, tag_id uuid, " +
        "concurrency_stamp uuid, full_name text, master_code text, event_details text)";

    internal static string TagFunctionSql(ExploreDbContext context) => new HumanPrincipalSourceSql(context).Name(TagRoutine);

    // Runtime has no access to the underlying tags or private parents. This read-only
    // projection exposes public relationships, with the existing detail projection
    // included only for an event list requested by a specific tag.
    private static string TagQuerySql(SourceSql sql) => $"""
        SELECT {sql.Column<EventTags>("assignment", "Id")}, {sql.Column<EventTags>("assignment", "TenantId")},
            {sql.Column<EventTags>("assignment", "EventId")}, {sql.Column<EventTags>("assignment", "TagId")},
            {sql.Column<EventTags>("assignment", "ConcurrencyStamp")},
            {sql.Column<Tag>("tag", "FullName")}::text, {sql.Column<Tag>("tag", "MasterCode")}::text,
            CASE WHEN p_tag_id IS NOT NULL THEN ({Projection(sql)})::text END
        FROM {sql.Table<EventTags>()} assignment
        JOIN {sql.Table<Event>()} e ON {sql.Column<Event>("e", "Id")} = {sql.Column<EventTags>("assignment", "EventId")}
        JOIN {sql.Table<Tag>()} tag ON {sql.Column<Tag>("tag", "Id")} = {sql.Column<EventTags>("assignment", "TagId")}
        WHERE {sql.Live<EventTags>("assignment")} AND {sql.Live<Tag>("tag")} AND {Eligible(sql)}
            AND (p_tag_id IS NULL OR {sql.Column<EventTags>("assignment", "TagId")} = p_tag_id)
        """;
}
