using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Extensions;
using Explore.API.ExceptionHandling;
using Explore.API.Filters;
using Explore.API.Hateoas;
using Explore.API.Models;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Explore.Application.DTOs.Location;
using Explore.Application.Features.Geocoding.Requests.Commands;
using Explore.Application.Features.Locations.Requests.Commands;
using Explore.Application.Features.Locations.Requests.Queries;
using Explore.Application.Hateoas;
using Explore.Application.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Explore.API.Controllers;

/// <summary>
/// Location management API endpoints.
/// All responses include HATEOAS links by default.
/// Send "Prefer: return=minimal" header to strip links.
/// </summary>
[ApiVersion("0.1")]
[Route("api/[controller]")]
[ApiController]
[Produces(HateoasConstants.JsonMediaType, HateoasConstants.HalJsonMediaType)]
[ApiSupport(ApiSupportLevel.Core, ApiAudience.Public, ApiContractOwners.PlatformApi)]
public class LocationController : EventControllerBase
{
    private static readonly ApiValidationProblemDescriptor CreateValidationProblem = new(
        "location",
        "Location validation failed",
        "Location creation failed.");

    private static readonly ApiValidationProblemDescriptor UpdateValidationProblem = new(
        "location",
        "Location validation failed",
        "Location update failed.");

    private static readonly ApiNotFoundProblemDescriptor LocationNotFoundProblem = new(
        "Location not found",
        "Location not found.");

    private static readonly ApiValidationProblemDescriptor PrivateHomeValidationProblem = new(
        "privateHomeOwnership",
        "Private home ownership validation failed",
        "The private home ownership change could not be applied.");

    private static readonly ApiValidationProblemDescriptor AddressApprovalValidationProblem = new(
        "addressApproval",
        "Address approval validation failed",
        "The address could not be approved for tenant reuse.");

    private readonly ICommandHandler<PromoteLocationAddressCommand, BaseCommandResponse<Guid>> _promoteAddress;
    private readonly ICommandHandler<CreateLocationCommand, BaseCommandResponse<Guid>> _createLocation;
    private readonly ICommandHandler<UpdateLocationCommand, BaseCommandResponse<Guid>> _updateLocation;
    private readonly ICommandHandler<DeleteLocationCommand, bool> _deleteLocation;
    private readonly ICommandHandler<ClassifyLocationAsPrivateHomeCommand, BaseCommandResponse<Guid>> _classifyHome;
    private readonly ICommandHandler<AcceptPrivateHomeOwnershipCommand, BaseCommandResponse<Guid>> _acceptHomeOwnership;
    private readonly IQueryHandler<GetLocationDetailsRequest, LocationDto?> _locationDetails;
    private readonly IQueryHandler<GetLocationListRequest, PaginatedResult<LocationListDto>> _locations;
    private readonly ILogger<LocationController> _logger;
    private readonly ITenantContext _tenantContext;
    private readonly IResourceAssembler<LocationDto, LocationListDto> _resourceAssembler;

    public LocationController(
        ICommandHandler<PromoteLocationAddressCommand, BaseCommandResponse<Guid>> promoteAddress,
        ICommandHandler<CreateLocationCommand, BaseCommandResponse<Guid>> createLocation,
        ICommandHandler<UpdateLocationCommand, BaseCommandResponse<Guid>> updateLocation,
        ICommandHandler<DeleteLocationCommand, bool> deleteLocation,
        ICommandHandler<ClassifyLocationAsPrivateHomeCommand, BaseCommandResponse<Guid>> classifyHome,
        ICommandHandler<AcceptPrivateHomeOwnershipCommand, BaseCommandResponse<Guid>> acceptHomeOwnership,
        IQueryHandler<GetLocationDetailsRequest, LocationDto?> locationDetails,
        IQueryHandler<GetLocationListRequest, PaginatedResult<LocationListDto>> locations,
        ILogger<LocationController> logger,
        ITenantContext tenantContext,
        IResourceAssembler<LocationDto, LocationListDto> resourceAssembler)
    {
        _promoteAddress = promoteAddress;
        _createLocation = createLocation;
        _updateLocation = updateLocation;
        _deleteLocation = deleteLocation;
        _classifyHome = classifyHome;
        _acceptHomeOwnership = acceptHomeOwnership;
        _locationDetails = locationDetails;
        _locations = locations;
        _logger = logger;
        _tenantContext = tenantContext;
        _resourceAssembler = resourceAssembler;
    }

    /// <summary>
    /// Get all locations with pagination.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpGet(Name = RouteNames.GetLocations)]
    [EndpointSummary("Get all Locations")]
    [EndpointDescription("Retrieve a paginated list of all locations. " +
        "Default page size is 20, max is 100. " +
        "Response includes HATEOAS navigation links. " +
        "Send 'Prefer: return=minimal' header to strip links.")]
    [ProducesResponseType(typeof(HalCollectionResource<LocationListDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [PrivateNoStore]
    public async Task<ActionResult<HalCollectionResource<LocationListDto>>> GetAll(
        [FromQuery] PaginationQueryRequest query,
        CancellationToken cancellationToken = default)
    {
        var result = await _locations.QueryAsync(new GetLocationListRequest
        {
            TenantId = _tenantContext.TenantId,
            PageNumber = query.PageNumber,
            PageSize = query.PageSize
        }, cancellationToken);

        var halResource = await _resourceAssembler.ToCollectionResource(
            result,
            RouteNames.GetLocations,
            additionalRouteValues: null,
            HttpContext);

        return Ok(halResource);
    }

    /// <summary>
    /// Get location details by ID.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpGet("{id:guid}", Name = RouteNames.GetLocationById)]
    [EndpointSummary("Get Location Details")]
    [EndpointDescription("Get detailed information about a specific location including coordinates.")]
    [ProducesResponseType(typeof(HalResource<LocationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [PrivateNoStore]
    public async Task<ActionResult<HalResource<LocationDto>>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        var location = await _locationDetails.QueryAsync(new GetLocationDetailsRequest
        {
            Id = id,
            TenantId = _tenantContext.TenantId
        }, cancellationToken);
        if (location == null)
        {
            return this.ToNotFoundProblem(LocationNotFoundProblem);
        }

        var halResource = await _resourceAssembler.ToResource(location, HttpContext);
        return Ok(halResource);
    }

    /// <summary>
    /// Create a new location.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpPost(Name = RouteNames.CreateLocation)]
    [EndpointSummary("Create Location")]
    [EndpointDescription("Create a new location from manually supplied name, address, city, country, postcode, and timezone fields. Coordinates are not accepted.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> Create([FromBody] CreateLocationDto location, CancellationToken cancellationToken = default)
    {
        var command = new CreateLocationCommand { LocationDto = location, TenantId = _tenantContext.TenantId };
        var response = await _createLocation.ExecuteAsync(command, cancellationToken);

        if (!response.IsSuccess)
        {
            return this.ToCommandValidationProblem(response, CreateValidationProblem);
        }

        return CreatedAtRoute(
            RouteNames.GetLocationById,
            new { id = response.Id },
            response);
    }

    /// <summary>
    /// Partially update an existing location.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpPatch("{id:guid}", Name = RouteNames.UpdateLocation)]
    [EndpointSummary("Update Location")]
    [EndpointDescription("Partially update an existing location. Route ID is authoritative and If-Match must contain the current location concurrency stamp.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> Update(
        Guid id,
        [FromBody] UpdateLocationDto location,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseConcurrencyStamp(ifMatch, out var expectedConcurrencyStamp))
        {
            return this.ToValidationProblem(
                UpdateValidationProblem,
                "If-Match header is required and must contain the current location concurrency stamp.");
        }

        var command = new UpdateLocationCommand
        {
            LocationId = id,
            ExpectedConcurrencyStamp = expectedConcurrencyStamp,
            UpdateLocationDto = location
        };
        var response = await _updateLocation.ExecuteAsync(command, cancellationToken);

        if (!response.IsSuccess)
        {
            return response.FailureCode == FailureCodes.NotFound
                ? this.ToNotFoundProblem(LocationNotFoundProblem)
                : this.ToCommandValidationProblem(response, UpdateValidationProblem);
        }

        return Ok(response);
    }

    /// <summary>
    /// Classify a location as a private home, taking consenting ownership as the authenticated actor.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [PrivateNoStore]
    [HttpPost("{id:guid}/private-home", Name = RouteNames.ClassifyLocationAsPrivateHome)]
    [EndpointSummary("Classify location as private home")]
    [EndpointDescription("Marks a location as a private home and records the authenticated actor as its consenting owner.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> ClassifyAsPrivateHome(
        Guid id,
        [FromBody] PrivateHomeOwnershipConsentDto consent,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseConcurrencyStamp(ifMatch, out var expectedConcurrencyStamp))
        {
            return this.ToValidationProblem(
                PrivateHomeValidationProblem,
                "If-Match header is required and must contain the current location concurrency stamp.");
        }

        BaseCommandResponse<Guid> response = await _classifyHome.ExecuteAsync(
            new ClassifyLocationAsPrivateHomeCommand
            {
                LocationId = id,
                ExpectedConcurrencyStamp = expectedConcurrencyStamp,
                ConsentVersion = consent.ConsentVersion,
                ConsentAcknowledged = consent.ConsentAcknowledged
            },
            cancellationToken);

        return ToPrivateHomeResult(response);
    }

    /// <summary>
    /// Accept ownership of an existing private home as the authenticated actor.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [PrivateNoStore]
    [HttpPost("{id:guid}/private-home/ownership", Name = RouteNames.AcceptPrivateHomeOwnership)]
    [EndpointSummary("Accept private home ownership")]
    [EndpointDescription("Transfers private home ownership to the authenticated actor, who must supply explicit versioned consent.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> AcceptPrivateHomeOwnership(
        Guid id,
        [FromBody] PrivateHomeOwnershipConsentDto consent,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseConcurrencyStamp(ifMatch, out var expectedConcurrencyStamp))
        {
            return this.ToValidationProblem(
                PrivateHomeValidationProblem,
                "If-Match header is required and must contain the current location concurrency stamp.");
        }

        BaseCommandResponse<Guid> response = await _acceptHomeOwnership.ExecuteAsync(
            new AcceptPrivateHomeOwnershipCommand
            {
                LocationId = id,
                ExpectedConcurrencyStamp = expectedConcurrencyStamp,
                ConsentVersion = consent.ConsentVersion,
                ConsentAcknowledged = consent.ConsentAcknowledged
            },
            cancellationToken);

        return ToPrivateHomeResult(response);
    }

    /// <summary>
    /// Approve one eligible exact address for tenant-wide reuse.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [PrivateNoStore]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [HttpPost("{id:guid}/address-approval", Name = RouteNames.ApproveTenantAddress)]
    [EndpointSummary("Approve location address")]
    [EndpointDescription("Promotes an eligible scoped address to tenant-approved visibility after named authorization.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> ApproveTenantAddress(
        Guid id,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseConcurrencyStamp(ifMatch, out var expectedConcurrencyStamp))
        {
            return this.ToValidationProblem(
                AddressApprovalValidationProblem,
                "If-Match header is required and must contain the current location concurrency stamp.");
        }

        BaseCommandResponse<Guid> response = await _promoteAddress.ExecuteAsync(
            new PromoteLocationAddressCommand
            {
                LocationId = id,
                ExpectedConcurrencyStamp = expectedConcurrencyStamp
            },
            cancellationToken);

        return response.IsSuccess
            ? Ok(response)
            : response.FailureCode == FailureCodes.NotFound
                ? this.ToNotFoundProblem(LocationNotFoundProblem)
                : this.ToValidationProblem(
                    AddressApprovalValidationProblem,
                    response.Message
                        ?? "The address could not be approved for tenant reuse.");
    }

    private ActionResult<BaseCommandResponse<Guid>> ToPrivateHomeResult(BaseCommandResponse<Guid> response)
    {
        if (response.IsSuccess)
        {
            return Ok(response);
        }

        return response.FailureCode == FailureCodes.NotFound
            ? this.ToNotFoundProblem(LocationNotFoundProblem)
            : this.ToCommandValidationProblem(response, PrivateHomeValidationProblem);
    }

    /// <summary>
    /// Delete a location.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpDelete("{id:guid}", Name = RouteNames.DeleteLocation)]
    [EndpointSummary("Delete Location")]
    [EndpointDescription("Delete a location.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        var command = new DeleteLocationCommand { Id = id };
        await _deleteLocation.ExecuteAsync(command, cancellationToken);

        return NoContent();
    }
}
