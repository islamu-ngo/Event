using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Authentication;
using Explore.API.ExceptionHandling;
using Explore.API.Hateoas;
using Explore.API.Models;
using Explore.Application.DTOs.CustomPropertyDefinition;
using Explore.Application.DTOs.EventSessionCustomProperty;
using Explore.Application.Features.EventSessionCustomProperties.Requests.Commands;
using Explore.Application.Features.EventSessionCustomProperties.Requests.Queries;
using Explore.Application.Hateoas;
using Explore.Application.Responses;
using Explore.Application.Contracts.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Explore.API.Controllers;

/// <summary>
/// Event session custom property definition and value management API endpoints.
/// All responses include HATEOAS links by default.
/// Send "Prefer: return=minimal" header to strip links.
/// </summary>
[ApiVersion("0.1")]
[Route("api/[controller]")]
[ApiController]
[Produces(HateoasConstants.JsonMediaType, HateoasConstants.HalJsonMediaType)]
[ApiSupport(ApiSupportLevel.Optional, ApiAudience.Public, ApiContractOwners.PlatformApi)]
public class EventSessionCustomPropertyController : EventControllerBase
{
    private static readonly CommandFailurePolicy DefinitionFailurePolicy = CommandFailurePolicy.ValidatedBy(new(
        "eventSessionCustomPropertyDefinition",
        "Event session custom property definition validation failed",
        "Event session custom property definition creation failed."));

    private static readonly CommandFailurePolicy ValueFailurePolicy = CommandFailurePolicy.ValidatedBy(new(
        "eventSessionCustomPropertyValue",
        "Event session custom property value validation failed",
        "Event session custom property value set failed."));

    private static readonly ApiValidationProblemDescriptor UpdateValidationProblem = new(
        "eventSessionCustomPropertyDefinition",
        "Event session custom property definition validation failed",
        "Event session custom property definition update failed.");

    private static readonly ApiValidationProblemDescriptor PurgeValidationProblem = new(
        "eventSessionCustomPropertyDefinition",
        "Event session custom property definition purge failed",
        "Event session custom property definition purge failed.");

    private static readonly ApiNotFoundProblemDescriptor PurgeNotFoundProblem = new(
        "Event session custom property definition not found",
        "Session custom-property definition not found.");

    private static readonly ApiNotFoundProblemDescriptor DefinitionNotFoundProblem = new(
        "Event session custom property definition not found",
        "Event session custom property definition not found.");

    private static readonly CommandFailurePolicy UpdateFailurePolicy = CommandFailurePolicy.ValidatedBy(UpdateValidationProblem)
        .NotFound(DefinitionNotFoundProblem, FailureCodes.NotFound);

    private readonly IQueryHandler<GetEventSessionCustomPropertyDefinitionListRequest, PaginatedResult<EventSessionCustomPropertyDefinitionListDto>> _list;
    private readonly IQueryHandler<GetEventSessionCustomPropertyDefinitionDetailsRequest, EventSessionCustomPropertyDefinitionDto> _detail;
    private readonly IQueryHandler<GetEventSessionCustomPropertyValuesRequest, List<EventSessionCustomPropertyValueDto>> _values;
    private readonly ICommandHandler<CreateEventSessionCustomPropertyDefinitionCommand, BaseCommandResponse<Guid>> _create;
    private readonly ICommandHandler<UpdateEventSessionCustomPropertyDefinitionCommand, BaseCommandResponse<Guid>> _update;
    private readonly ICommandHandler<DeleteEventSessionCustomPropertyDefinitionCommand, bool> _delete;
    private readonly ICommandHandler<PurgeEventSessionCustomPropertyDefinitionCommand, BaseCommandResponse<CustomPropertyPurgeResultDto>> _purge;
    private readonly ICommandHandler<SetEventSessionCustomPropertyValueCommand, BaseCommandResponse<Guid>> _setValue;
    private readonly ICommandHandler<SetEventSessionCustomPropertyMultiValuesCommand, BaseCommandResponse<Guid>> _setMultiValues;
    private readonly IResourceAssembler<EventSessionCustomPropertyDefinitionDto, EventSessionCustomPropertyDefinitionListDto> _resourceAssembler;

    public EventSessionCustomPropertyController(
        IQueryHandler<GetEventSessionCustomPropertyDefinitionListRequest, PaginatedResult<EventSessionCustomPropertyDefinitionListDto>> list,
        IQueryHandler<GetEventSessionCustomPropertyDefinitionDetailsRequest, EventSessionCustomPropertyDefinitionDto> detail,
        IQueryHandler<GetEventSessionCustomPropertyValuesRequest, List<EventSessionCustomPropertyValueDto>> values,
        ICommandHandler<CreateEventSessionCustomPropertyDefinitionCommand, BaseCommandResponse<Guid>> create,
        ICommandHandler<UpdateEventSessionCustomPropertyDefinitionCommand, BaseCommandResponse<Guid>> update,
        ICommandHandler<DeleteEventSessionCustomPropertyDefinitionCommand, bool> delete,
        ICommandHandler<PurgeEventSessionCustomPropertyDefinitionCommand, BaseCommandResponse<CustomPropertyPurgeResultDto>> purge,
        ICommandHandler<SetEventSessionCustomPropertyValueCommand, BaseCommandResponse<Guid>> setValue,
        ICommandHandler<SetEventSessionCustomPropertyMultiValuesCommand, BaseCommandResponse<Guid>> setMultiValues,
        IResourceAssembler<EventSessionCustomPropertyDefinitionDto, EventSessionCustomPropertyDefinitionListDto> resourceAssembler)
    {
        _list = list;
        _detail = detail;
        _values = values;
        _create = create;
        _update = update;
        _delete = delete;
        _purge = purge;
        _setValue = setValue;
        _setMultiValues = setMultiValues;
        _resourceAssembler = resourceAssembler;
    }

    /// <summary>
    /// Get event-session-local custom property definitions with pagination.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpGet(Name = RouteNames.GetEventSessionCustomPropertyDefinitions)]
    [EndpointSummary("Get all EventSessionCustomPropertyDefinitions")]
    [EndpointDescription("Get a paginated list of custom property definitions for a specific event session. " +
        "Includes both template-instantiated and ad-hoc definitions. " +
        "Default page size is 20, max is 100. " +
        "Response includes HATEOAS navigation links (first, prev, next, last). " +
        "Send 'Prefer: return=minimal' header to strip links.")]
    [ProducesResponseType(typeof(HalCollectionResource<EventSessionCustomPropertyDefinitionListDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [OutputCache(PolicyName = "ListData")]
    public async Task<ActionResult<HalCollectionResource<EventSessionCustomPropertyDefinitionListDto>>> GetAll(
        [FromQuery] EventSessionCustomPropertyDefinitionListQueryRequest query,
        CancellationToken cancellationToken = default)
    {
        var result = await _list.QueryAsync(new GetEventSessionCustomPropertyDefinitionListRequest
        {
            EventSessionId = query.EventSessionId,
            PageNumber = query.PageNumber,
            PageSize = query.PageSize
        }, cancellationToken);

        var halResource = await _resourceAssembler.ToCollectionResource(
            result,
            RouteNames.GetEventSessionCustomPropertyDefinitions,
            additionalRouteValues: new { query.EventSessionId },
            HttpContext);

        return Ok(halResource);
    }

    /// <summary>
    /// Get event-session-local custom property definition details by ID.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpGet("{id:guid}", Name = RouteNames.GetEventSessionCustomPropertyDefinitionById)]
    [EndpointSummary("Get EventSessionCustomPropertyDefinition Details")]
    [EndpointDescription("Get full details of an event-session-local custom property definition including its options and provenance information. " +
        "Response includes links to related resources.")]
    [ProducesResponseType(typeof(HalResource<EventSessionCustomPropertyDefinitionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [OutputCache(PolicyName = "DetailData")]
    public async Task<ActionResult<HalResource<EventSessionCustomPropertyDefinitionDto>>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        var definition = await _detail.QueryAsync(new GetEventSessionCustomPropertyDefinitionDetailsRequest { Id = id }, cancellationToken);
        if (definition == null)
        {
            return this.ToNotFoundProblem(DefinitionNotFoundProblem);
        }

        var halResource = await _resourceAssembler.ToResource(definition, HttpContext);
        return Ok(halResource);
    }

    /// <summary>
    /// Create a new ad-hoc event-session-local custom property definition.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpPost(Name = RouteNames.CreateEventSessionCustomPropertyDefinition)]
    [EndpointSummary("Create EventSessionCustomPropertyDefinition")]
    [EndpointDescription("Create a new ad-hoc custom property definition for a specific event session. " +
        "For template-based definitions, use the event session creation endpoint with a sessionTemplateId instead.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> Create([FromBody] CreateEventSessionCustomPropertyDefinitionDto definition, CancellationToken cancellationToken = default)
    {
        var command = new CreateEventSessionCustomPropertyDefinitionCommand
        {
            DefinitionDto = definition
        };

        var response = await _create.ExecuteAsync(command, cancellationToken);

        if (!response.IsSuccess)
        {
            return response.FailureCode == FailureCodes.QuotaExceeded
                ? this.ToQuotaProblemOrBadRequest(response)
                : DefinitionFailurePolicy.Map(this, response);
        }

        return CreatedAtRoute(
            RouteNames.GetEventSessionCustomPropertyDefinitionById,
            new { id = response.Id },
            response);
    }

    /// <summary>
    /// Update an event-session-local custom property definition.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpPatch("{id:guid}", Name = RouteNames.UpdateEventSessionCustomPropertyDefinition)]
    [EndpointSummary("Update EventSessionCustomPropertyDefinition")]
    [EndpointDescription("Update supplied groups on an event-session-local custom property definition; options are replaced only when supplied. " +
        "Provenance fields (source template information) are read-only and preserved.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> Update(
        Guid id,
        [FromBody] UpdateEventSessionCustomPropertyDefinitionDto updateDto,
        [FromHeader(Name = "If-Match"), Required] string? ifMatch,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseConcurrencyStamp(ifMatch, out var expectedConcurrencyStamp))
        {
            return this.ToValidationProblem(UpdateValidationProblem, "If-Match header is required and must contain the current event-session custom-property definition concurrency stamp.");
        }

        var command = new UpdateEventSessionCustomPropertyDefinitionCommand
        {
            DefinitionId = id,
            DefinitionDto = updateDto,
            ExpectedConcurrencyStamp = expectedConcurrencyStamp
        };

        var result = await _update.ExecuteAsync(command, cancellationToken);

        if (!result.IsSuccess)
        {
            return result.FailureCode == FailureCodes.QuotaExceeded
                ? this.ToQuotaProblemOrBadRequest(result)
                : UpdateFailurePolicy.Map(this, result);
        }

        return Ok(result);
    }

    /// <summary>
    /// Delete an event-session-local custom property definition.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpDelete("{id:guid}", Name = RouteNames.DeleteEventSessionCustomPropertyDefinition)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        var command = new DeleteEventSessionCustomPropertyDefinitionCommand { Id = id };
        await _delete.ExecuteAsync(command, cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Permanently purge a dependency-free event-session-local custom property definition.
    /// </summary>
    [Authorize(Policy = ApiAuthorizationPolicies.Admin)]
    [EndpointClassification(EndpointClass.Admin)]
    [HttpDelete("{id:guid}/purge", Name = RouteNames.PurgeEventSessionCustomPropertyDefinition)]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<CustomPropertyPurgeResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BaseCommandResponse<CustomPropertyPurgeResultDto>>> Purge(
        Guid id,
        [FromBody] PurgeCustomPropertyDefinitionDto purgeDto,
        CancellationToken cancellationToken = default)
    {
        var result = await _purge.ExecuteAsync(new PurgeEventSessionCustomPropertyDefinitionCommand
        {
            Id = id,
            Reason = purgeDto.Reason
        }, cancellationToken);

        if (result.IsSuccess)
        {
            return Ok(result);
        }

        return result.FailureCode == FailureCodes.NotFound
            ? this.ToNotFoundProblem(PurgeNotFoundProblem)
            : this.ToCommandValidationProblem(result, PurgeValidationProblem);
    }

    /// <summary>
    /// Get all custom property values for an event session.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpGet("values", Name = RouteNames.GetEventSessionCustomPropertyValues)]
    [EndpointSummary("Get EventSessionCustomPropertyValues")]
    [EndpointDescription("Get all custom property values for a specific event session across all definitions.")]
    [ProducesResponseType(typeof(List<EventSessionCustomPropertyValueDto>), StatusCodes.Status200OK)]
    [OutputCache(PolicyName = "ListData")]
    public async Task<ActionResult<List<EventSessionCustomPropertyValueDto>>> GetValues(
        [FromQuery] Guid eventSessionId, CancellationToken cancellationToken = default)
    {
        var values = await _values.QueryAsync(new GetEventSessionCustomPropertyValuesRequest
        {
            EventSessionId = eventSessionId
        }, cancellationToken);

        return Ok(values);
    }

    /// <summary>
    /// Set a single custom property value for an event session.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpPut("value", Name = RouteNames.SetEventSessionCustomPropertyValue)]
    [EndpointSummary("Set EventSessionCustomPropertyValue")]
    [EndpointDescription("Set or update a single custom property value for an event session. " +
        "Uses upsert semantics based on definition ID, event session ID, and ordinal.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> SetValue(
        [FromBody] SetEventSessionCustomPropertyValueDto valueDto, CancellationToken cancellationToken = default)
    {
        var command = new SetEventSessionCustomPropertyValueCommand
        {
            ValueDto = valueDto
        };

        var response = await _setValue.ExecuteAsync(command, cancellationToken);

        if (!response.IsSuccess)
        {
            return response.FailureCode == FailureCodes.QuotaExceeded
                ? this.ToQuotaProblemOrBadRequest(response)
                : ValueFailurePolicy.Map(this, response);
        }

        return Ok(response);
    }

    /// <summary>
    /// Set multiple values for a multi-value custom property definition on an event session.
    /// </summary>
    [Authorize]
    [EndpointClassification(EndpointClass.Authenticated)]
    [HttpPut("values", Name = RouteNames.SetEventSessionCustomPropertyMultiValues)]
    [EndpointSummary("Set EventSessionCustomPropertyMultiValues")]
    [EndpointDescription("Atomically replace all values for a multi-value custom property definition. " +
        "All existing values for the definition+event session combination are removed and replaced.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> SetMultiValues(
        [FromBody] SetEventSessionCustomPropertyMultiValuesDto multiValuesDto, CancellationToken cancellationToken = default)
    {
        var command = new SetEventSessionCustomPropertyMultiValuesCommand
        {
            DefinitionId = multiValuesDto.DefinitionId,
            EventSessionId = multiValuesDto.EventSessionId,
            Values = multiValuesDto.Values
        };

        var response = await _setMultiValues.ExecuteAsync(command, cancellationToken);

        if (!response.IsSuccess)
        {
            return response.FailureCode == FailureCodes.QuotaExceeded
                ? this.ToQuotaProblemOrBadRequest(response)
                : ValueFailurePolicy.Map(this, response);
        }

        return Ok(response);
    }
}
