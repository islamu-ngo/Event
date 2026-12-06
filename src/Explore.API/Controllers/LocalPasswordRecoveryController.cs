
using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.ExceptionHandling;
using Explore.API.Extensions;
using Explore.API.Filters;
using Explore.API.Hateoas;
using Explore.Application.Contracts.Operations;
using Explore.Application.Features.Authentication.Local.Requests.Commands;
using Explore.Application.Features.Authentication.Local.Models;
using Explore.Application.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/auth/local/password-recoveries")]
[ApiController]
[ApiSupport(ApiSupportLevel.Private, ApiAudience.FirstParty, ApiContractOwners.PlatformSecurity)]
public sealed class LocalPasswordRecoveryController(
    ICommandHandler<RequestLocalPasswordRecoveryCommand, BaseCommandResponse<Guid>> requestHandler,
    ICommandHandler<CompleteLocalPasswordRecoveryCommand, BaseCommandResponse<Guid>> completeHandler) : ControllerBase
{
    [HttpPost(Name = RouteNames.RequestLocalPasswordRecovery)]
    [TenantReadBootstrap]
    [AllowAnonymous]
    [EndpointClassification(EndpointClass.Public)]
    [PrivateNoStore]
    [SuppressIdempotencyResponseStorage]
    [RequestSizeLimit(16384)]
    [EnableRateLimiting(RateLimitingExtensions.PublicTransactionalPolicy)]
    [Consumes("application/json")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [EndpointSummary("Request Local password recovery")]
    [EndpointDescription("Accepts recovery requests uniformly for missing, non-Local, and ineligible targets. Delivery requires a verified address and ready Local credential binding.")]
    public async Task<ActionResult> RequestRecovery(
        [FromBody] LocalPasswordRecoveryRequestDto body, CancellationToken cancellationToken = default) =>
        LocalIdentityLifecycleFailurePolicy.Instance.Map(this,
            await requestHandler.ExecuteAsync(new RequestLocalPasswordRecoveryCommand(body), cancellationToken), onSuccess: Accepted);

    [HttpPost("consume", Name = RouteNames.CompleteLocalPasswordRecovery)]
    [TenantReadBootstrap]
    [AllowAnonymous]
    [EndpointClassification(EndpointClass.Public)]
    [PrivateNoStore]
    [SuppressIdempotencyResponseStorage]
    [RequestSizeLimit(16384)]
    [EnableRateLimiting(RateLimitingExtensions.PublicTransactionalPolicy)]
    [Consumes("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [EndpointSummary("Complete Local password recovery")]
    [EndpointDescription("Consumes only the specified recovery operation. Completion requires a fresh ordinary login and never returns session credentials.")]
    public async Task<ActionResult> Consume(
        [FromBody] LocalPasswordRecoveryCompletionRequestDto body, CancellationToken cancellationToken = default) =>
        LocalIdentityLifecycleFailurePolicy.Instance.Map(this,
            await completeHandler.ExecuteAsync(new CompleteLocalPasswordRecoveryCommand(body), cancellationToken), onSuccess: NoContent);
}
