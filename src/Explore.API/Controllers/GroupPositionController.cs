using System.Collections.Generic;
using System.Threading.Tasks;
using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.Application.DTOs.GroupPosition;
using Explore.Application.Features.GroupPositions.Requests.Queries;
using Explore.Application.Contracts.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/[controller]")]
[ApiController]
[EndpointClassification(EndpointClass.Public)]
[ApiSupport(ApiSupportLevel.Core, ApiAudience.Public, ApiContractOwners.PlatformApi)]
public class GroupPositionController(
    IQueryHandler<GetGroupPositionListRequest, List<GroupPositionListDto>> groupPositionList,
    IQueryHandler<GetGroupPositionDetailsRequest, GroupPositionDto?> groupPositionDetails) : ControllerBase
{

    [HttpGet(Name = RouteNames.GetGroupPositions)]
    [EndpointSummary("Get all Group Positions")]
    [EndpointDescription("Retrieve a list of all group positions (Leader, Coordinator, Member, etc.)")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(List<GroupPositionListDto>), StatusCodes.Status200OK)]
    [OutputCache(PolicyName = "LookupData")]
    public async Task<ActionResult<List<GroupPositionListDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var groupPositions = await groupPositionList.QueryAsync(new GetGroupPositionListRequest(), cancellationToken);
        return Ok(groupPositions);
    }

    [HttpGet("{id}", Name = RouteNames.GetGroupPositionById)]
    [EndpointSummary("Get Group Position by ID")]
    [EndpointDescription("Retrieve details of a specific group position")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(GroupPositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [OutputCache(PolicyName = "DetailData")]
    public async Task<ActionResult<GroupPositionDto>> GetById(int id, CancellationToken cancellationToken = default)
    {
        var groupPosition = await groupPositionDetails.QueryAsync(new GetGroupPositionDetailsRequest { Id = id }, cancellationToken);
        return Ok(groupPosition);
    }
}
