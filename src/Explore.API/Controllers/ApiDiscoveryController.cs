using System.Text.Json.Serialization;
using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.Hateoas;
using Explore.API.OpenApi;
using Explore.Application.Hateoas;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Explore.API.Controllers;

/// <summary>
/// The HAL entry point of the API: one anonymous, cacheable document from which clients discover the canonical
/// collections and the contract documents this host serves.
/// </summary>
/// <param name="Name">The human-readable API name.</param>
/// <param name="Version">The contract line this host serves.</param>
/// <param name="Links">HAL relations to the canonical entry points.</param>
public sealed record ApiRootResource(
    string Name,
    string Version,
    [property: JsonPropertyName("_links")] IReadOnlyDictionary<string, HalLink> Links);

/// <summary>
/// Serves <c>GET /api</c>. Every link is generated from a registered route name or a mapped endpoint, so the root
/// never advertises a URL the host does not serve and never links to private administration surfaces.
/// </summary>
[ApiController]
[ApiVersion("0.1")]
[Route("api")]
[Tags("ApiDiscovery")]
[AllowAnonymous]
[EndpointClassification(EndpointClass.Public)]
[ApiSupport(ApiSupportLevel.Core, ApiAudience.Public, ApiContractOwners.PlatformApi)]
[Produces(HateoasConstants.JsonMediaType, HateoasConstants.HalJsonMediaType)]
public sealed class ApiDiscoveryController(
    LinkGenerator links,
    EndpointDataSource endpoints) : EventControllerBase
{
    private const string OpenApiDocumentRoutePattern = "/openapi/{documentName}.json";

    private static readonly (string Relation, string RouteName)[] EntryPoints =
    [
        ("events", RouteNames.GetEvents),
        ("actors", RouteNames.GetActors),
        ("current-user", RouteNames.GetCurrentUser)
    ];

    private static readonly (string Relation, string Document)[] ContractDocuments =
    [
        ("openapi-public", AudienceDocumentSelection.PublicDocument),
        ("openapi-operator", AudienceDocumentSelection.OperatorDocument),
        ("openapi-first-party", AudienceDocumentSelection.FirstPartyDocument)
    ];

    /// <summary>Discover canonical API entry points and contract documents.</summary>
    [HttpGet(Name = RouteNames.GetApiRoot)]
    [TenantReadBootstrap]
    [EndpointSummary("Discover canonical API entry points and contract documents")]
    [EndpointDescription("Anonymous HAL root. Links are generated from registered routes; contract documents are linked only when this host serves them.")]
    [ProducesResponseType(typeof(ApiRootResource), StatusCodes.Status200OK)]
    public ActionResult<ApiRootResource> GetRoot()
    {
        var relations = new Dictionary<string, HalLink>(StringComparer.Ordinal);
        AddRoute(relations, "self", RouteNames.GetApiRoot);
        foreach ((string relation, string routeName) in EntryPoints)
            AddRoute(relations, relation, routeName);

        if (ServesOpenApiDocuments())
        {
            foreach ((string relation, string document) in ContractDocuments)
            {
                relations[relation] = new HalLink
                {
                    Href = $"{HttpContext.Request.PathBase}/openapi/{document}.json",
                    Type = HateoasConstants.JsonMediaType,
                    Name = document
                };
            }
        }

        return Ok(new ApiRootResource("Event API", "0.1", relations));
    }

    private void AddRoute(Dictionary<string, HalLink> relations, string relation, string routeName)
    {
        string? path = links.GetPathByName(HttpContext, routeName, values: null);
        if (path is not null)
            relations[relation] = HalLink.Create(path);
    }

    private bool ServesOpenApiDocuments() =>
        endpoints.Endpoints.OfType<RouteEndpoint>().Any(endpoint =>
            string.Equals(endpoint.RoutePattern.RawText, OpenApiDocumentRoutePattern, StringComparison.Ordinal));
}
