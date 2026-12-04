using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Filters;
using Explore.API.Hateoas;
using Explore.Application.Configuration;
using Explore.Application.Contracts.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/features")]
[ApiController]
[Authorize]
[EndpointClassification(EndpointClass.Authenticated)]
public class FeaturesController : ControllerBase
{
    private readonly IFeatureFlagService _featureFlagService;
    private readonly ITenantContextAccessor _tenant;

    public FeaturesController(IFeatureFlagService featureFlagService, ITenantContextAccessor tenant)
    {
        _featureFlagService = featureFlagService;
        _tenant = tenant;
    }

    [HttpGet("my-flags", Name = RouteNames.GetMyFeatureFlags)]
    [PrivateNoStore]
    [ProducesResponseType<Dictionary<string, bool>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<Dictionary<string, bool>>> GetMyFlags(CancellationToken ct)
    {
        var flags = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var key in FeatureFlagCatalog.PublicKeys)
            flags[key] = (await _featureFlagService.EvaluateAsync(key, _tenant.IsResolved ? _tenant.TenantId : null, ct)).Enabled;
        return Ok(flags);
    }
}
