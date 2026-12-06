using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.Application.DTOs.EventRegistrationPolicy;
using Explore.Application.Features.EventRegistrationPolicies.Requests.Queries;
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
public class EventRegistrationPolicyController(
    IQueryHandler<GetEventRegistrationPolicyListRequest, List<EventRegistrationPolicyListDto>> registrationPolicies) : ControllerBase
{

    // GET: api/eventregistrationpolicy
    [HttpGet(Name = RouteNames.GetEventRegistrationPolicies)]
    [EndpointSummary("Get all Event Registration Policies")]
    [EndpointDescription("Retrieve a list of all registration policies (Open, ApprovalRequired, InvitationOnly)")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(List<EventRegistrationPolicyListDto>), StatusCodes.Status200OK)]
    [OutputCache(PolicyName = "LookupData")]
    public async Task<ActionResult<List<EventRegistrationPolicyListDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var policies = await registrationPolicies.QueryAsync(new GetEventRegistrationPolicyListRequest(), cancellationToken);
        return Ok(policies);
    }
}
