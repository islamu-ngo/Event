using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.ExceptionHandling;
using Explore.API.Extensions;
using Explore.API.Filters;
using Explore.API.Hateoas;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Hateoas;
using Explore.Application.DTOs.InstanceAdmin;
using Explore.Application.DTOs.Tenant;
using Explore.Application.Features.InstanceAdmin.Plans;
using Explore.Application.Features.InstanceAdmin.Requests.Commands;
using Explore.Application.Features.InstanceAdmin.Requests.Queries;
using Explore.Application.Hateoas;
using Explore.Application.Responses;
using Explore.Domain.Enums;
using Explore.Application.Contracts.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Explore.API.Controllers;

/// <summary>
/// Instance administration tenant plan authoring: drafts, versions, publication, cloning, validation, and diffs.
/// </summary>
/// <remarks>
/// Split out of InstanceAdminController by route capability. The route template and every
/// <c>Name = RouteNames.*</c> are carried over verbatim, so URLs, operationIds, and the generated
/// client are unchanged by the split.
/// </remarks>
[ApiVersion("0.1")]
[Route("api/admin/instance")]
[ApiController]
[Authorize]
[EndpointClassification(EndpointClass.Admin)]
[Produces(HateoasConstants.JsonMediaType, HateoasConstants.HalJsonMediaType)]
[ApiSupport(ApiSupportLevel.Optional, ApiAudience.Operator, ApiContractOwners.PlatformOperations)]
public sealed class InstanceTenantPlanController : EventControllerBase
{
    private readonly IQueryHandler<GetInstanceTenantPlanListQuery, IReadOnlyList<InstanceTenantPlanListItemDto>> _plansQuery;
    private readonly IQueryHandler<GetInstanceTenantPlanDetailQuery, InstanceTenantPlanDetailDto?> _planQuery;
    private readonly IQueryHandler<ValidateInstanceTenantPlanDraftQuery, TenantPlanValidationResult> _validateQuery;
    private readonly IQueryHandler<PreviewInstanceTenantPlanDiffQuery, TenantPlanDiffResult> _diffQuery;
    private readonly ICommandHandler<CreateInstanceTenantPlanDraftCommand, BaseCommandResponse<Guid>> _createDraft;
    private readonly ICommandHandler<CreateInstanceTenantPlanVersionDraftCommand, BaseCommandResponse<Guid>> _createVersion;
    private readonly ICommandHandler<UpdateInstanceTenantPlanVersionDraftCommand, BaseCommandResponse<Guid>> _updateVersion;
    private readonly ICommandHandler<PublishInstanceTenantPlanVersionCommand, BaseCommandResponse<Guid>> _publishVersion;
    private readonly ICommandHandler<ArchiveInstanceTenantPlanVersionCommand, BaseCommandResponse<Guid>> _archiveVersion;
    private readonly ICommandHandler<CloneInstanceTenantPlanCommand, BaseCommandResponse<Guid>> _clonePlan;
    private readonly IResourceAssembler<InstanceTenantPlanDetailDto, InstanceTenantPlanListItemDto> _tenantPlanAssembler;

    public InstanceTenantPlanController(
        IQueryHandler<GetInstanceTenantPlanListQuery, IReadOnlyList<InstanceTenantPlanListItemDto>> plansQuery,
        IQueryHandler<GetInstanceTenantPlanDetailQuery, InstanceTenantPlanDetailDto?> planQuery,
        IQueryHandler<ValidateInstanceTenantPlanDraftQuery, TenantPlanValidationResult> validateQuery,
        IQueryHandler<PreviewInstanceTenantPlanDiffQuery, TenantPlanDiffResult> diffQuery,
        ICommandHandler<CreateInstanceTenantPlanDraftCommand, BaseCommandResponse<Guid>> createDraft,
        ICommandHandler<CreateInstanceTenantPlanVersionDraftCommand, BaseCommandResponse<Guid>> createVersion,
        ICommandHandler<UpdateInstanceTenantPlanVersionDraftCommand, BaseCommandResponse<Guid>> updateVersion,
        ICommandHandler<PublishInstanceTenantPlanVersionCommand, BaseCommandResponse<Guid>> publishVersion,
        ICommandHandler<ArchiveInstanceTenantPlanVersionCommand, BaseCommandResponse<Guid>> archiveVersion,
        ICommandHandler<CloneInstanceTenantPlanCommand, BaseCommandResponse<Guid>> clonePlan,
        IResourceAssembler<InstanceTenantPlanDetailDto, InstanceTenantPlanListItemDto> tenantPlanAssembler)
    {
        _plansQuery = plansQuery;
        _planQuery = planQuery;
        _validateQuery = validateQuery;
        _diffQuery = diffQuery;
        _createDraft = createDraft;
        _createVersion = createVersion;
        _updateVersion = updateVersion;
        _publishVersion = publishVersion;
        _archiveVersion = archiveVersion;
        _clonePlan = clonePlan;
        _tenantPlanAssembler = tenantPlanAssembler;
    }

    [HttpGet("plans", Name = RouteNames.GetInstanceAdminTenantPlans)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Get Instance Administration Tenant Plans")]
    [EndpointDescription("Returns SaaS tenant plan templates for instance administrators.")]
    [ProducesResponseType(typeof(HalCollectionResource<InstanceTenantPlanListItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<HalCollectionResource<InstanceTenantPlanListItemDto>>> GetTenantPlans(
        CancellationToken cancellationToken = default)
    {
        var plans = await _plansQuery.QueryAsync(new GetInstanceTenantPlanListQuery(), cancellationToken);
        var resource = await _tenantPlanAssembler.ToCollectionResource(plans, RouteNames.GetInstanceAdminTenantPlans, HttpContext);

        return Ok(resource);
    }

    [HttpGet("plans/{key}", Name = RouteNames.GetInstanceAdminTenantPlanByKey)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Get Instance Administration Tenant Plan")]
    [EndpointDescription("Returns one SaaS tenant plan template with version, setting, and quota metadata.")]
    [ProducesResponseType(typeof(HalResource<InstanceTenantPlanDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<HalResource<InstanceTenantPlanDetailDto>>> GetTenantPlanByKey(
        string key,
        CancellationToken cancellationToken = default)
    {
        var plan = await _planQuery.QueryAsync(new GetInstanceTenantPlanDetailQuery(key), cancellationToken);
        if (plan is null)
        {
            return NotFound();
        }

        var resource = await _tenantPlanAssembler.ToResource(plan, HttpContext);

        return Ok(resource);
    }

    [HttpPost("plans", Name = RouteNames.CreateInstanceAdminTenantPlanDraft)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Create Instance Administration Tenant Plan Draft")]
    [EndpointDescription("Creates a draft SaaS tenant plan template for instance administrators.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> CreateTenantPlanDraft(
        [FromBody] TenantPlanDraft draft,
        CancellationToken cancellationToken = default)
    {
        var response = await _createDraft.ExecuteAsync(new CreateInstanceTenantPlanDraftCommand(draft), cancellationToken);

        return this.MapCommandResponse(response);
    }

    [HttpPost("plans/{key}/versions", Name = RouteNames.CreateInstanceAdminTenantPlanVersionDraft)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Create Instance Administration Tenant Plan Version Draft")]
    [EndpointDescription("Creates a draft version for an existing SaaS tenant plan template.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> CreateTenantPlanVersionDraft(
        string key,
        [FromBody] TenantPlanDraft draft,
        CancellationToken cancellationToken = default)
    {
        var response = await _createVersion.ExecuteAsync(new CreateInstanceTenantPlanVersionDraftCommand(key, draft), cancellationToken);

        return this.MapCommandResponse(response);
    }

    [HttpPatch("plans/versions/{versionId:guid}", Name = RouteNames.UpdateInstanceAdminTenantPlanVersionDraft)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Update Instance Administration Tenant Plan Version Draft")]
    [EndpointDescription("Partially updates draft SaaS tenant plan version groups before publication.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> UpdateTenantPlanVersionDraft(
        Guid versionId,
        [FromBody] PatchInstanceTenantPlanVersionDraftDto update,
        CancellationToken cancellationToken = default)
    {
        var response = await _updateVersion.ExecuteAsync(
            new UpdateInstanceTenantPlanVersionDraftCommand(versionId, update),
            cancellationToken);

        return this.MapCommandResponse(response);
    }

    [HttpPost("plans/versions/{versionId:guid}/publish", Name = RouteNames.PublishInstanceAdminTenantPlanVersion)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Publish Instance Administration Tenant Plan Version")]
    [EndpointDescription("Publishes a draft tenant plan version with an explicit existing-tenant assignment policy.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> PublishTenantPlanVersion(
        Guid versionId,
        [FromBody] PublishTenantPlanVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _publishVersion.ExecuteAsync(
            new PublishInstanceTenantPlanVersionCommand(versionId, request.ExistingTenantPolicy),
            cancellationToken);

        return this.MapCommandResponse(response);
    }

    [HttpPost("plans/versions/{versionId:guid}/archive", Name = RouteNames.ArchiveInstanceAdminTenantPlanVersion)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Archive Instance Administration Tenant Plan Version")]
    [EndpointDescription("Archives a tenant plan version that should no longer be used for provisioning.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> ArchiveTenantPlanVersion(
        Guid versionId,
        CancellationToken cancellationToken = default)
    {
        var response = await _archiveVersion.ExecuteAsync(new ArchiveInstanceTenantPlanVersionCommand(versionId), cancellationToken);

        return this.MapCommandResponse(response);
    }

    [HttpPost("plans/versions/{sourceVersionId:guid}/clone", Name = RouteNames.CloneInstanceAdminTenantPlan)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Clone Instance Administration Tenant Plan")]
    [EndpointDescription("Clones an existing tenant plan version into a new draft plan template.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> CloneTenantPlan(
        Guid sourceVersionId,
        [FromBody] CloneTenantPlanRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _clonePlan.ExecuteAsync(
            new CloneInstanceTenantPlanCommand(sourceVersionId, request.Key, request.Name),
            cancellationToken);

        return this.MapCommandResponse(response);
    }

    [HttpPost("plans/validate", Name = RouteNames.ValidateInstanceAdminTenantPlanDraft)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Validate Instance Administration Tenant Plan Draft")]
    [EndpointDescription("Validates a tenant plan draft against registered settings, sensitive values, and quota rules.")]
    [ProducesResponseType(typeof(TenantPlanValidationResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<TenantPlanValidationResult>> ValidateTenantPlanDraft(
        [FromBody] TenantPlanDraft draft,
        CancellationToken cancellationToken = default)
    {
        var result = await _validateQuery.QueryAsync(new ValidateInstanceTenantPlanDraftQuery(draft), cancellationToken);

        return Ok(result);
    }

    [HttpPost("plans/preview-diff", Name = RouteNames.PreviewInstanceAdminTenantPlanDiff)]
    [InstanceManagement]
    [EnableRateLimiting(RateLimitingExtensions.ControlPlanePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [EndpointSummary("Preview Instance Administration Tenant Plan Diff")]
    [EndpointDescription("Previews setting changes between a tenant's effective configuration and a tenant plan draft.")]
    [ProducesResponseType(typeof(TenantPlanDiffResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<TenantPlanDiffResult>> PreviewTenantPlanDiff(
        [FromBody] PreviewTenantPlanDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _diffQuery.QueryAsync(
            new PreviewInstanceTenantPlanDiffQuery(request.Current, request.Draft),
            cancellationToken);

        return Ok(result);
    }
}
