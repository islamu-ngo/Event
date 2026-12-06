using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.Application.DTOs.EventSessionKind;
using Explore.Application.Features.EventSessionKinds.Requests.Queries;
using Explore.Application.Contracts.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/[controller]")]
[ApiController]
[EndpointClassification(EndpointClass.Public)]
[ApiSupport(ApiSupportLevel.Core, ApiAudience.Public, ApiContractOwners.PlatformApi)]
public class EventSessionKindController(
    IQueryHandler<GetEventSessionKindListRequest, List<EventSessionKindListDto>> eventSessionKinds) : ControllerBase
{

    // GET: api/eventsessionkind
    [HttpGet(Name = RouteNames.GetEventSessionKinds)]
    [EndpointSummary("Get all Event Session Kinds")]
    [EndpointDescription("Retrieve a list of all event session kinds (Talk, Workshop, Panel, Activity, etc.)")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(List<EventSessionKindListDto>), StatusCodes.Status200OK)]
    [OutputCache(PolicyName = "LookupData")]
    public async Task<ActionResult<List<EventSessionKindListDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var kinds = await eventSessionKinds.QueryAsync(new GetEventSessionKindListRequest(), cancellationToken);
        return Ok(kinds);
    }
}
