using System.Text.Json;
using Explore.Domain;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Explore.Persistence.Database.ProviderPrimitives;

/// <summary>Composes LINQ over the published rows that Runtime is allowed to see.</summary>
internal sealed class PublicEventTagQuery(ExploreDbContext context, PublicEventDiscoveryReadBinding binding)
{
    private readonly PublicEventProjectionReader _reader = new(context, binding);

    public Task<List<EventTags>> ListAsync(CancellationToken cancellationToken) =>
        _reader.ReadAsync(() => Assignments().OrderBy(assignment => assignment.Id).ToListAsync(cancellationToken), cancellationToken);

    public Task<EventTags?> FindAsync(Guid assignmentId, CancellationToken cancellationToken) =>
        _reader.ReadAsync(() => Assignments().SingleOrDefaultAsync(assignment => assignment.Id == assignmentId, cancellationToken),
            cancellationToken);

    public Task<List<Tag>> TagsForEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        _reader.ReadAsync(() => PublishedRows().Where(row => row.EventId == eventId)
            .OrderBy(row => row.AssignmentId)
            .Select(row => new Tag
            {
                Id = row.TagId,
                TenantId = row.TenantId,
                Tenant = null!,
                FullName = row.FullName,
                MasterCode = row.MasterCode
            }).ToListAsync(cancellationToken), cancellationToken);

    public async Task<List<Event>> EventsForTagAsync(Guid tagId, CancellationToken cancellationToken)
    {
        var details = await _reader.ReadAsync(() => PublishedRows(tagId).Where(row => row.TagId == tagId)
            .OrderBy(row => row.AssignmentId).Select(row => row.EventDetails).ToListAsync(cancellationToken), cancellationToken);
        return details.Select(payload =>
        {
            using var document = JsonDocument.Parse(payload ?? throw new InvalidOperationException("public_event_detail_missing"));
            return PostgresPublicEventDetailContract.Materialize(context, document.RootElement);
        }).ToList();
    }

    private IQueryable<EventTags> Assignments() => PublishedRows().Select(row => new EventTags
    {
        Id = row.AssignmentId,
        TenantId = row.TenantId,
        EventId = row.EventId,
        TagId = row.TagId,
        ConcurrencyStamp = row.ConcurrencyStamp,
        Event = null!,
        Tenant = null!,
        Tag = null!
    });

    private IQueryable<PublishedTag> PublishedRows(Guid? tagId = null)
    {
        Guid tenantId = context.TenantFilterTenantId!.Value;
        string projection = PostgresPublicEventDetailContract.TagFunctionSql(context);
        string query = $"SELECT * FROM {projection}({{0}}, {{1}})";
        var selector = new NpgsqlParameter("tag_id", NpgsqlDbType.Uuid) { Value = (object?)tagId ?? DBNull.Value };
        return context.Database.SqlQueryRaw<PublishedTag>(query, tenantId, selector)
            .AsNoTracking().Where(row => row.TenantId == tenantId);
    }

    private sealed class PublishedTag
    {
        public Guid AssignmentId { get; init; }
        public Guid TenantId { get; init; }
        public Guid EventId { get; init; }
        public Guid TagId { get; init; }
        public Guid ConcurrencyStamp { get; init; }
        public required string FullName { get; init; }
        public required string MasterCode { get; init; }
        public string? EventDetails { get; init; }
    }
}
