using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.ExceptionHandling;
using Explore.API.Extensions;
using Explore.API.Filters;
using Explore.API.Hateoas;
using Explore.Application.Contracts.Operations;
using Explore.Application.Features.Authentication.Local.Models;
using Explore.Application.Features.Authentication.Local.Requests.Commands;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/auth/local")]
[ApiController]
[AllowAnonymous]
[EndpointClassification(EndpointClass.Public)]
[ApiSupport(ApiSupportLevel.Private, ApiAudience.FirstParty, ApiContractOwners.PlatformSecurity)]
public sealed class LocalAuthController(
    ICommandHandler<LocalLoginCommand, LocalAuthResponseDto> loginHandler) : ControllerBase
{
    [HttpPost("login", Name = RouteNames.LoginLocalIdentity)]
    [TenantReadBootstrap]
    [SuppressIdempotencyResponseStorage]
    [PrivateNoStore]
    [EnableRateLimiting(RateLimitingExtensions.WritePolicy)]
    [EndpointSummary("Sign in with Local Identity")]
    [EndpointDescription("Validates local credentials and returns a short-lived platform access token.")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(LocalAuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<LocalAuthResponseDto>> Login(
        [FromBody] LocalAuthRequestDto request,
        CancellationToken cancellationToken = default)
    {
        LocalAuthResponseDto response = await loginHandler.ExecuteAsync(
            new LocalLoginCommand(request),
            cancellationToken);
        return LocalAuthenticationResultMapper.Map(this, response);
    }
}
