# Exemplar: Query Parameters, Filters and Paging

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** platform-api
> **Last Verified:** 2026-12-05
> **Source Anchors:** `src/Explore.Application/Specifications/Events/EventQuerySpecification.cs`, `src/Explore.API/Controllers/AdmissionCheckInController.cs`

Upholds `INV-QUERY-001`, `INV-FILTER-001`, `INV-WIRE-002`, `INV-CACHE-001`. Rule:
[`wire-contracts.md`](../../../.agents/rules/wire-contracts.md).

```csharp
// Controller: bind explicit, validated, camelCase parameters; reuse the existing paging grammar.
[AllowAnonymous]
[HttpGet(Name = RouteNames.ListEventSessions)]
[EndpointSummary("List the sessions of an event")]
[ProducesResponseType<HalResource<EventSessionListDto>>(StatusCodes.Status200OK)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
public async Task<ActionResult> List(
    Guid eventId,
    [FromQuery(Name = "cursor"), StringLength(64)] string? cursor,
    [FromQuery(Name = "pageSize"), Range(1, EventSessionQuery.MaximumPageSize)] int pageSize = EventSessionQuery.DefaultPageSize,
    [FromQuery(Name = "track")] string? track = null,
    CancellationToken cancellationToken = default)
{
    PaginatedResult<EventSessionListDto> page = await list.QueryAsync(new(eventId, cursor, pageSize, track), cancellationToken);
    return Ok(await assembler.ToCollectionResource(page, RouteNames.ListEventSessions, new { eventId, track }, HttpContext));
}

// Application: the specification is immutable; every With* returns a new instance.
public sealed class EventSessionQuerySpecification
{
    public string? Track { get; private init; }
    public int PageSize { get; private init; } = EventSessionQuery.DefaultPageSize;

    public EventSessionQuerySpecification WithTrack(string? track) => new() { Track = track, PageSize = PageSize };
    public EventSessionQuerySpecification WithPageSize(int pageSize) => new() { Track = Track, PageSize = pageSize };
}
```

## Rules

| Correct | Wrong | Invariant |
|---|---|---|
| `private init` members and `With*` returning new instances | `spec.Track = track` on a shared instance | `INV-QUERY-001` |
| A filter for a disabled module returns a `400` ProblemDetails naming the filter | Silently ignoring the filter and returning unfiltered data | `INV-FILTER-001` |
| The repository's existing cursor or page grammar | Adding `skip`/`take` beside `cursor`/`pageSize` | `INV-WIRE-002`, `INV-SEAM-003` |
| Cache keys vary by tenant, enabled modules and every query input | A list cache keyed by path only | `INV-CACHE-001` |
| camelCase parameter names | `?PageSize=` or `?Track=` | `INV-WIRE-002` |
