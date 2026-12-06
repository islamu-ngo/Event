using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.Application.Contracts.Operations;
using Explore.Application.DTOs.OrganizationReview;
using Explore.Application.Features.OrganizationReviews.Commands.CreateOrganizationReview;
using Explore.Application.Features.OrganizationReviews.Queries.GetMyReviews;
using Explore.Application.Features.OrganizationReviews.Queries.GetOrganizationReviews;
using Explore.Application.Hateoas;
using Explore.Application.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/[controller]")]
[ApiController]
[Produces(HateoasConstants.JsonMediaType, HateoasConstants.HalJsonMediaType)]
[ApiSupport(ApiSupportLevel.Optional, ApiAudience.Public, ApiContractOwners.PlatformApi)]
public class OrganizationReviewController : EventControllerBase
{
    private readonly ICommandHandler<CreateOrganizationReviewCommand, BaseCommandResponse<Guid>> _createReview;
    private readonly IQueryHandler<GetMyReviewsQuery, List<OrganizationReviewDto>> _userReviews;
    private readonly IQueryHandler<GetOrganizationReviewsQuery, List<OrganizationReviewDto>> _organizationReviews;
    private readonly IResourceAssembler<OrganizationReviewDto, OrganizationReviewDto> _resourceAssembler;

    public OrganizationReviewController(
        ICommandHandler<CreateOrganizationReviewCommand, BaseCommandResponse<Guid>> createReview,
        IQueryHandler<GetMyReviewsQuery, List<OrganizationReviewDto>> userReviews,
        IQueryHandler<GetOrganizationReviewsQuery, List<OrganizationReviewDto>> organizationReviews,
        IResourceAssembler<OrganizationReviewDto, OrganizationReviewDto> resourceAssembler)
    {
        _createReview = createReview;
        _userReviews = userReviews;
        _organizationReviews = organizationReviews;
        _resourceAssembler = resourceAssembler;
    }

    [AllowAnonymous]
    [EndpointClassification(EndpointClass.Public)]
    [HttpGet(Name = RouteNames.GetOrganizationReviews)]
    [ProducesResponseType(typeof(HalCollectionResource<OrganizationReviewDto>), StatusCodes.Status200OK)]
    [OutputCache(PolicyName = "ListData")]
    public async Task<ActionResult<HalCollectionResource<OrganizationReviewDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var reviews = await _organizationReviews.QueryAsync(new GetOrganizationReviewsQuery(), cancellationToken);
        var halResource = await _resourceAssembler.ToCollectionResource(
            reviews,
            RouteNames.GetOrganizationReviews,
            HttpContext);
        return Ok(halResource);
    }

    [AllowAnonymous]
    [EndpointClassification(EndpointClass.Public)]
    [HttpGet("{organizationId:guid}", Name = RouteNames.GetOrganizationReviewsByOrganization)]
    [ProducesResponseType<List<OrganizationReviewDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [OutputCache(PolicyName = "ListData")]
    public async Task<ActionResult<List<OrganizationReviewDto>>> Get(Guid organizationId, CancellationToken cancellationToken = default)
    {
        var reviews = await _organizationReviews.QueryAsync(new GetOrganizationReviewsQuery { OrganizationId = organizationId }, cancellationToken);
        return Ok(reviews);
    }

    [AllowAnonymous]
    [EndpointClassification(EndpointClass.Public)]
    [HttpGet("user/{userId:guid}", Name = RouteNames.GetOrganizationReviewsByUser)]
    [ProducesResponseType<List<OrganizationReviewDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<List<OrganizationReviewDto>>> GetByUserId(Guid userId, CancellationToken cancellationToken = default)
    {
        var reviews = await _userReviews.QueryAsync(new GetMyReviewsQuery { UserId = userId }, cancellationToken);
        return Ok(reviews);
    }

    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpPost(Name = RouteNames.CreateOrganizationReview)]
    [ProducesResponseType<BaseCommandResponse<Guid>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> Post([FromBody] CreateOrganizationReviewDto createOrganizationReviewDto, CancellationToken cancellationToken = default)
    {
        var command = new CreateOrganizationReviewCommand
        {
            CreateOrganizationReviewDto = createOrganizationReviewDto,
            ReviewerUserId = RequiredUserId
        };
        var response = await _createReview.ExecuteAsync(command, cancellationToken);
        return Ok(response);
    }
}
