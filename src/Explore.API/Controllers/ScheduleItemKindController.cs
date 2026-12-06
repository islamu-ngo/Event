using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.Application.DTOs.ScheduleItemKind;
using Explore.Application.Features.ScheduleItemKinds.Requests.Queries;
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
public class ScheduleItemKindController(
    IQueryHandler<GetScheduleItemKindListRequest, List<ScheduleItemKindListDto>> scheduleItemKinds) : ControllerBase
{

    // GET: api/scheduleitemkind
    [HttpGet(Name = RouteNames.GetScheduleItemKinds)]
    [EndpointSummary("Get all Schedule Item Kinds")]
    [EndpointDescription("Retrieve a list of all schedule item kinds (Break, Ceremony, Keynote, Panel, etc.)")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(List<ScheduleItemKindListDto>), StatusCodes.Status200OK)]
    [OutputCache(PolicyName = "LookupData")]
    public async Task<ActionResult<List<ScheduleItemKindListDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var kinds = await scheduleItemKinds.QueryAsync(new GetScheduleItemKindListRequest(), cancellationToken);
        return Ok(kinds);
    }
}
