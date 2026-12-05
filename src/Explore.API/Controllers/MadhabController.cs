using System.Collections.Generic;
using System.Threading.Tasks;
using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.Application.DTOs.Madhab;
using Explore.Application.Features.Madhabs.Requests.Queries;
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
public class MadhabController(
    IQueryHandler<GetMadhabListRequest, List<MadhabListDto>> listQuery,
    IQueryHandler<GetMadhabDetailsRequest, MadhabDto?> detailQuery) : ControllerBase
{

    // GET: api/madhab
    [HttpGet(Name = RouteNames.GetMadhabs)]
    [EndpointSummary("Get all Madhabs")]
    [EndpointDescription("Retrieve a list of all Islamic jurisprudence schools (Hanafi, Maliki, Shafi'i, Hanbali)")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(List<MadhabListDto>), StatusCodes.Status200OK)]
    [OutputCache(PolicyName = "LookupData")]
    public async Task<ActionResult<List<MadhabListDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var madhabs = await listQuery.QueryAsync(new GetMadhabListRequest(), cancellationToken);
        return Ok(madhabs);
    }

    // GET: api/madhab/{id}
    [HttpGet("{id}", Name = RouteNames.GetMadhabById)]
    [EndpointSummary("Get Madhab by ID")]
    [EndpointDescription("Retrieve details of a specific Islamic jurisprudence school")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(MadhabDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [OutputCache(PolicyName = "DetailData")]
    public async Task<ActionResult<MadhabDto>> GetById(int id, CancellationToken cancellationToken = default)
    {
        var madhab = await detailQuery.QueryAsync(new GetMadhabDetailsRequest { Id = id }, cancellationToken);
        return Ok(madhab);
    }
}
