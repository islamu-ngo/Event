# Exemplar: Controller

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** platform-api
> **Last Verified:** 2026-12-05
> **Source Anchors:** `src/Explore.API/Controllers/ModerationNoticeStatusController.cs`, `src/Explore.API/Controllers/EventControllerBase.cs`, `src/Explore.API/Extensions/RateLimitingExtensions.cs`

Upholds `INV-API-001`, `INV-API-002`, `INV-AUTH-001`, `INV-AUTH-002`, `INV-ROUTE-001`, `INV-WIRE-001`,
`INV-FAILURE-001`, `INV-ERROR-001`, `INV-LIMIT-001`. Rule: [`api-controllers.md`](../../../.agents/rules/api-controllers.md).

```csharp
namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[ApiController]
[Route("api/events/{eventId:guid}/sessions")]               // explicit capability route; never api/[controller]
[EndpointClassification(EndpointClass.Authenticated)]
[EnableRateLimiting(RateLimitingExtensions.AuthenticatedPolicy)] // registered constant; never a literal
[Produces(HateoasConstants.JsonMediaType, HateoasConstants.HalJsonMediaType)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class EventSessionsController(
    IQueryHandler<GetEventSessionQuery, EventSessionDto?> read,                  // constructor dependencies only
    ICommandHandler<RenameEventSessionCommand, BaseCommandResponse<Guid>> rename,
    IResourceAssembler<EventSessionDto, EventSessionListDto> assembler) : EventControllerBase
{
    // One declared, immutable failure policy per capability; never a switch over FailureCode.
    private static readonly CommandFailurePolicy Failures = CommandFailurePolicy
        .ValidatedBy(new("session", "Invalid session", "The session request is invalid."))
        .NotFound(new("Session not found", "The session does not exist."), FailureCodes.NotFound)
        .Conflict("Conflict", "The session changed since it was read.", FailureCodes.ConcurrencyConflict);

    /// <summary>Reads one session as HAL.</summary>
    [AllowAnonymous]                                                              // reads may be anonymous
    [HttpGet("{sessionId:guid}", Name = RouteNames.GetEventSession)]
    [EndpointSummary("Read one event session")]
    [ProducesResponseType<HalResource<EventSessionDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult> Get(Guid eventId, Guid sessionId, CancellationToken cancellationToken)
    {
        EventSessionDto? session = await read.QueryAsync(new(eventId, sessionId), cancellationToken);
        return session is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Session not found")   // ProblemDetails, never a bare 404
            : Ok(await assembler.ToResource(session, HttpContext));
    }

    /// <summary>Renames a session; identity comes from the principal, never the body.</summary>
    [Authorize]                                                                   // writes are authorized
    [HttpPatch("{sessionId:guid}/name", Name = RouteNames.RenameEventSession)]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [EndpointSummary("Rename an event session")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]                        // no envelope, no bool
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> Rename(
        Guid eventId, Guid sessionId, [FromBody] RenameEventSessionRequest request, CancellationToken cancellationToken)
    {
        BaseCommandResponse<Guid> result = await rename.ExecuteAsync(
            request.ToCommand(eventId, sessionId, RequiredUserId), cancellationToken);
        return Failures.Map(this, result, () => NoContent());
    }
}
```

## Why this shape

| Choice | Instead of | Invariant |
|---|---|---|
| Explicit template plus `RouteNames` constant | `[Route("api/[controller]")]` | `INV-ROUTE-001` |
| `204 No Content` or a HAL resource | `ActionResult<BaseCommandResponse<Guid>>`, `ActionResult<bool>` | `INV-WIRE-001` |
| `CommandFailurePolicy.Map` | `switch (result.FailureCode)` | `INV-FAILURE-001`, `INV-ERROR-001` |
| `RequiredUserId` from `EventControllerBase` | Reading claims or `HttpContext.RequestServices` | `INV-AUTH-002`, `INV-API-001` |
| `RateLimitingExtensions.*Policy` | `[EnableRateLimiting("write")]` | `INV-LIMIT-001` |
| One concrete controller per capability | `CrudControllerBase<...>` | `INV-API-002` |

The command handler keeps its internal `BaseCommandResponse<T>`; it never leaves the controller. Before adding the
operation, search [`API_CONTRACT_INVENTORY.md`](../API_CONTRACT_INVENTORY.md) for an existing capability.
