namespace Explore.API.Controllers;

using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.ConfigurationImport;
using Explore.API.Extensions;
using Explore.API.Filters;
using Explore.API.Hateoas;
using ISLAMU.Wire.Contracts.ConfigurationPortability;
using Explore.Application.Features.ConfigurationManifest.Importing;
using Explore.Application.Features.ConfigurationManifest.Requests.Commands;
using Explore.Application.Features.ConfigurationManifest.Requests.Queries;
using Explore.Application.Hateoas;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

[ApiController]
[ApiVersion("0.1")]
[Authorize]
[EndpointClassification(EndpointClass.Admin)]
[Route("api/admin/instance/configuration-import/sessions")]
[Tags("Instance Configuration")]
[ApiSupport(ApiSupportLevel.Optional, ApiAudience.Operator, ApiContractOwners.PlatformOperations)]
public sealed class InstanceConfigurationImportSessionsController(
    ICommandHandler<CreateInstanceConfigurationImportSessionCommand,
        ConfigurationImportSessionCreatedResult> createSession,
    ICommandHandler<PreviewInstanceConfigurationImportSessionCommand,
        ConfigurationImportPreviewResult> previewSession,
    ICommandHandler<CancelInstanceConfigurationImportSessionCommand> cancelSession,
    ICommandHandler<ApplyInstanceConfigurationImportCommand,
        ConfigurationImportOperationResult> applyImport,
    ICommandHandler<CreateInstanceConfigurationRollbackSessionCommand,
        ConfigurationImportRollbackSessionCreatedResult> createRollbackSession,
    IQueryHandler<ListInstanceConfigurationImportHistoryQuery,
        ImmutableArray<ConfigurationImportOperationResult>> listHistory,
    IQueryHandler<GetInstanceConfigurationImportReceiptQuery,
        ConfigurationImportOperationResult> getReceipt,
    IAuthorizationProvider authorization,
    Microsoft.Extensions.Options.IOptions<JsonOptions> json)
    : ConfigurationImportSessionsControllerBase
{
    [HttpPost("", Name = RouteNames.CreateInstanceConfigurationImportSession)]
    [InstanceManagement]
    [Consumes(ConfigurationManifestContractMetadata.MediaType)]
    [PrivateNoStore]
    [EnableRateLimiting(
        ConfigurationImportApiBoundary.UploadRateLimitPolicy)]
    [RequestTimeout(
        ConfigurationImportApiBoundary.UploadRequestTimeoutPolicy)]
    [RequestSizeLimit(
        ConfigurationImportApiBoundary.MaximumUploadBytes)]
    [ProducesResponseType(
        typeof(HalResource<ConfigurationImportSessionCreatedResult>),
        StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<HalResource<ConfigurationImportSessionCreatedResult>>>
        Create(
        CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> bytes = await ReadArtifactAsync(
            Request,
            cancellationToken);
        ConfigurationImportSessionCreatedResult created =
            await createSession.ExecuteAsync(
                new CreateInstanceConfigurationImportSessionCommand(bytes),
                cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created,
            WithSessionLinks(
                created,
                created.SessionId,
                tenantId: null));
    }

    [HttpPost(
        "{sessionId:guid}/preview",
        Name = RouteNames.PreviewInstanceConfigurationImportSession)]
    [InstanceManagement]
    [PrivateNoStore]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [ProducesResponseType(
        typeof(HalResource<ConfigurationImportPreviewResult>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    public Task<ActionResult<HalResource<ConfigurationImportPreviewResult>>> Preview(
        Guid sessionId,
        [FromHeader(Name = ConfigurationImportApiBoundary.AccessTokenHeader)]
        [Required]
        string accessToken,
        [FromBody] ConfigurationImportPreviewRequest request,
        CancellationToken cancellationToken) =>
        PreviewCore(sessionId, accessToken, request, cancellationToken);

    [HttpPost(
        "{sessionId:guid}/refresh",
        Name = RouteNames.RefreshInstanceConfigurationImportSession)]
    [InstanceManagement]
    [PrivateNoStore]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [ProducesResponseType(
        typeof(HalResource<ConfigurationImportPreviewResult>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    public Task<ActionResult<HalResource<ConfigurationImportPreviewResult>>> Refresh(
        Guid sessionId,
        [FromHeader(Name = ConfigurationImportApiBoundary.AccessTokenHeader)]
        [Required]
        string accessToken,
        [FromBody] ConfigurationImportPreviewRequest request,
        CancellationToken cancellationToken) =>
        PreviewCore(sessionId, accessToken, request, cancellationToken);

    [HttpPost(
        "{sessionId:guid}/apply",
        Name = RouteNames.ApplyInstanceConfigurationImportSession)]
    [InstanceManagement]
    [PrivateNoStore]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [ProducesResponseType(
        typeof(HalResource<ConfigurationImportOperationResult>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<HalResource<ConfigurationImportOperationResult>>>
        Apply(
        Guid sessionId,
        [FromHeader(Name = ConfigurationImportApiBoundary.AccessTokenHeader)]
        [Required]
        string accessToken,
        [FromBody] ConfigurationImportApplyRequest request,
        CancellationToken cancellationToken)
    {
        ConfigurationImportOperationResult result = await applyImport.ExecuteAsync(
            new ApplyInstanceConfigurationImportCommand(
                sessionId,
                accessToken,
                request.Preview,
                request.RollbackOfOperationId,
                request.ManagedScheduleId),
            cancellationToken);
        return Ok(WithOperationLinks(result, tenantId: null, canRollback: true));
    }

    [HttpGet(
        "operations",
        Name = RouteNames.ListInstanceConfigurationImportHistory)]
    [InstanceManagement]
    [PrivateNoStore]
    [ProducesResponseType(
        typeof(HalResource<ConfigurationImportHistoryResult>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<HalResource<ConfigurationImportHistoryResult>>>
        History(
        [FromQuery] int maximumCount = 50,
        CancellationToken cancellationToken = default)
    {
        var operations = await listHistory.QueryAsync(
            new ListInstanceConfigurationImportHistoryQuery(maximumCount),
            cancellationToken);
        return Ok(new HalResource<ConfigurationImportHistoryResult>(
            new ConfigurationImportHistoryResult(operations)));
    }

    [HttpGet(
        "operations/{operationId:guid}",
        Name = RouteNames.GetInstanceConfigurationImportReceipt)]
    [InstanceManagement]
    [PrivateNoStore]
    [ProducesResponseType(
        typeof(HalResource<ConfigurationImportOperationResult>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<HalResource<ConfigurationImportOperationResult>>>
        Receipt(
        Guid operationId,
        CancellationToken cancellationToken)
    {
        ConfigurationImportOperationResult result = await getReceipt.QueryAsync(
            new GetInstanceConfigurationImportReceiptQuery(operationId),
            cancellationToken);
        return Ok(WithOperationLinks(
            result,
            tenantId: null,
            await CanUpdateAsync(
                authorization,
                tenantId: null,
                cancellationToken)));
    }

    [HttpPost(
        "operations/{operationId:guid}/rollback",
        Name = RouteNames.CreateInstanceConfigurationRollbackSession)]
    [InstanceManagement]
    [PrivateNoStore]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [ProducesResponseType(
        typeof(HalResource<ConfigurationImportRollbackSessionCreatedResult>),
        StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<HalResource<ConfigurationImportRollbackSessionCreatedResult>>>
        CreateRollback(
        Guid operationId,
        CancellationToken cancellationToken)
    {
        ConfigurationImportRollbackSessionCreatedResult result =
            await createRollbackSession.ExecuteAsync(
                new CreateInstanceConfigurationRollbackSessionCommand(operationId),
                cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created,
            WithSessionLinks(result, result.Session.SessionId, tenantId: null));
    }

    [HttpDelete(
        "{sessionId:guid}",
        Name = RouteNames.CancelInstanceConfigurationImportSession)]
    [InstanceManagement]
    [PrivateNoStore]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [RequestTimeout(RequestTimeoutExtensions.ControlPlanePolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> Cancel(
        Guid sessionId,
        [FromHeader(Name = ConfigurationImportApiBoundary.AccessTokenHeader)]
        [Required]
        string accessToken,
        CancellationToken cancellationToken)
    {
        await cancelSession.ExecuteAsync(
            new CancelInstanceConfigurationImportSessionCommand(
                sessionId,
                accessToken),
            cancellationToken);
        return NoContent();
    }

    private async Task<ActionResult<HalResource<ConfigurationImportPreviewResult>>>
        PreviewCore(
        Guid sessionId,
        string accessToken,
        ConfigurationImportPreviewRequest request,
        CancellationToken cancellationToken)
    {
        ConfigurationImportPreviewResult preview = await previewSession.ExecuteAsync(
            new PreviewInstanceConfigurationImportSessionCommand(
                sessionId,
                accessToken,
                request),
            cancellationToken);
        if (preview.Disclosure is { } disclosure)
            return new ConfigurationImportPreviewHttpResult(disclosure,
                view => WithSessionLinks(view, sessionId, tenantId: null), json);
        return Ok(WithSessionLinks(
            preview,
            sessionId,
            tenantId: null));
    }
}
