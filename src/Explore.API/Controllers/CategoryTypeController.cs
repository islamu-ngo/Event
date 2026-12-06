using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.Application.Contracts.Operations;
using Explore.Application.DTOs.CategoryType;
using Explore.Application.Features.CategoryTypeCategories.Requests.Queries;
using Explore.Application.Features.CategoryTypes.Requests.Queries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/[controller]")]
[ApiController]
[EndpointClassification(EndpointClass.Public)]
[ApiSupport(ApiSupportLevel.Core, ApiAudience.Public, ApiContractOwners.PlatformApi)]
public class CategoryTypeController(
    IQueryHandler<GetCategoryTypeListRequest, List<CategoryTypeListDto>> categoryTypes,
    IQueryHandler<GetCategoryTypeDetailsRequest, CategoryTypeDto?> categoryTypeDetails,
    IQueryHandler<GetCategoriesGroupedByCategoryTypeRequest, List<CategoryTypeWithCategoriesDto>> groupedCategories) : ControllerBase
{

    // GET: api/categorytype
    [HttpGet(Name = RouteNames.GetCategoryTypeOptions)]
    [AllowAnonymous]
    [OutputCache(PolicyName = "LookupData")]
    [ProducesResponseType<List<CategoryTypeListDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<List<CategoryTypeListDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var result = await categoryTypes.QueryAsync(new GetCategoryTypeListRequest(), cancellationToken);
        return Ok(result);
    }

    // GET: api/categorytype/{id}
    [HttpGet("{id}", Name = RouteNames.GetCategoryTypeOptionById)]
    [AllowAnonymous]
    [OutputCache(PolicyName = "DetailData")]
    [ProducesResponseType<CategoryTypeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CategoryTypeDto>> GetById(int id, CancellationToken cancellationToken = default)
    {
        var categoryType = await categoryTypeDetails.QueryAsync(new GetCategoryTypeDetailsRequest { Id = id }, cancellationToken);
        return Ok(categoryType);
    }

    // GET: api/categorytype/with-categories
    [HttpGet("with-categories", Name = RouteNames.GetCategoryTypeOptionsWithCategories)]
    [EndpointSummary("Get Category Types with Categories")]
    [EndpointDescription("Returns all category types with their associated categories grouped. Used by the tri-state category filter dropdown.")]
    [AllowAnonymous]
    [OutputCache(PolicyName = "LookupData")]
    [ProducesResponseType(typeof(List<CategoryTypeWithCategoriesDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<CategoryTypeWithCategoriesDto>>> GetWithCategories(CancellationToken cancellationToken = default)
    {
        var result = await groupedCategories.QueryAsync(new GetCategoriesGroupedByCategoryTypeRequest(), cancellationToken);
        return Ok(result);
    }
}
