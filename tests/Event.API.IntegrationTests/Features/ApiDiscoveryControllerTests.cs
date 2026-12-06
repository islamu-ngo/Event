using System.Net;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;

namespace Event.Api.IntegrationTests.Features;

/// <summary>
/// Guards the anonymous HAL root: it links to canonical entry points and served contract documents through
/// registered routes, and never to private administration surfaces.
/// </summary>
[ClassDataSource<ContractApiFixture>(Shared = SharedType.PerAssembly)]
public sealed class ApiDiscoveryControllerTests
{
    private static readonly string[] PrivatePrefixes = ["/api/admin", "/api/instance", "/api/support-access", "/api/a/"];

    private readonly ContractApiFixture _fixture;

    public ApiDiscoveryControllerTests(ContractApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Test]
    public async Task AnonymousRoot_LinksCanonicalEntryPointsFromRegisteredRoutes()
    {
        using HttpResponseMessage response = await _fixture.Client.GetAsync("/api");
        string body = await response.Content.ReadAsStringAsync();

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK).Because(body);
        await Assert.That(response.Content.Headers.ContentType?.MediaType).IsEqualTo("application/json");

        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement links = document.RootElement.GetProperty("_links");
        await Assert.That(document.RootElement.GetProperty("version").GetString()).IsEqualTo("0.1");
        await Assert.That(Href(links, "self")).IsEqualTo("/api");
        await Assert.That(Href(links, "events")).IsEqualTo("/api/event");
        await Assert.That(Href(links, "actors")).IsEqualTo("/api/actor");
        await Assert.That(Href(links, "current-user")).IsEqualTo("/api/user");
    }

    [Test]
    public async Task AnonymousRoot_LinksEveryServedContractDocument()
    {
        using JsonDocument document = await GetRootAsync();
        JsonElement links = document.RootElement.GetProperty("_links");

        foreach ((string relation, string expected) in new[]
        {
            ("openapi-public", "/openapi/public-v0.1.json"),
            ("openapi-operator", "/openapi/operator-v0.1.json"),
            ("openapi-first-party", "/openapi/islamu-event.json")
        })
        {
            await Assert.That(Href(links, relation)).IsEqualTo(expected);
            using HttpResponseMessage contract = await _fixture.Client.GetAsync(expected);
            await Assert.That(contract.StatusCode).IsEqualTo(HttpStatusCode.OK)
                .Because($"the root must never advertise an unserved contract document ({relation})");
        }
    }

    [Test]
    public async Task AnonymousRoot_NeverLinksPrivateAdministrationSurfaces()
    {
        using JsonDocument document = await GetRootAsync();

        string[] leaked = document.RootElement.GetProperty("_links").EnumerateObject()
            .Select(link => link.Value.GetProperty("href").GetString()!)
            .Where(href => PrivatePrefixes.Any(prefix => href.StartsWith(prefix, StringComparison.Ordinal)))
            .ToArray();

        await Assert.That(leaked).IsEmpty();
    }

    private async Task<JsonDocument> GetRootAsync()
    {
        using HttpResponseMessage response = await _fixture.Client.GetAsync("/api");
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static string? Href(JsonElement links, string relation) =>
        links.TryGetProperty(relation, out JsonElement link) ? link.GetProperty("href").GetString() : null;
}
