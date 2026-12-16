using System.Net;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Constants;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Event.Api.IntegrationTests.Features;

/// <summary>
/// Guards the served native OpenAPI document: one pipeline, truthful security alternatives, RFC 9457 error
/// media types and JSON success media types that match runtime content negotiation.
/// </summary>
[ClassDataSource<OpenApiContractFixture>(Shared = SharedType.PerAssembly)]
public sealed class OpenApiDocumentContractTests
{
    private const string NativeOpenApiEndpoint = "/openapi/islamu-event.json";
    private const string RetiredSwashbuckleEndpoint = "/swagger/v0.1/swagger.json";
    private const string KeycloakAuthorizationUrl = "https://auth.example.com/realms/ISLAMU/protocol/openid-connect/auth";
    private const string ManagedControlPlaneHeader = "X-Control-Plane-Key";
    private const string PrivacyErasureReceiptScheme = "PrivacyErasureReceipt";
    private const string ProblemJsonMediaType = "application/problem+json";

    private static readonly OperationSecurityExpectation[] ManagementOperationSecurityExpectations =
    [
        new(new("/api/management/capabilities", "get"), []),
        new(new("/api/management/tenants/preflight", "post"), [ApiAuthenticationSchemeNames.ManagedControlPlane]),
        new(new("/api/management/tenants/provision", "post"), [ApiAuthenticationSchemeNames.ManagedControlPlane]),
        new(new("/api/management/tenant-provisioning/{operationId}", "get"), [ApiAuthenticationSchemeNames.ManagedControlPlane]),
        new(new("/api/management/tenant-provisioning/{operationId}/cancel", "post"), [ApiAuthenticationSchemeNames.ManagedControlPlane]),
        new(new("/api/management/registration", "post"), ["Bearer", ApiAuthenticationSchemeNames.ApiKey, "Keycloak"]),
        new(new("/api/event", "post"), ["Bearer", ApiAuthenticationSchemeNames.ApiKey, "Keycloak"])
    ];

    private static readonly OperationSelector UnrelatedAnonymousOperation = new("/api/event", "get");

    private static readonly OperationSecurityExpectation PrivacyErasureStatusSecurityExpectation =
        new(new("/api/privacy-erasure/status", "get"), [PrivacyErasureReceiptScheme]);

    private static readonly string[] RepresentativeHalResourceSchemas =
    [
        "HalCollectionResourceOfEventListDto",
        "HalResourceOfEventDto",
        "HalResourceOfEventAgendaItemDto"
    ];

    private static readonly (string Embedded, string Item)[] RepresentativeHalEmbeddedSchemas =
    [
        ("HalCollectionEmbeddedOfEventListDto", "HalResourceOfEventListDto"),
        ("HalCollectionEmbeddedOfEventSessionListDto", "HalResourceOfEventSessionListDto"),
        ("HalCollectionEmbeddedOfOrganizationReviewDto", "HalResourceOfOrganizationReviewDto")
    ];

    private readonly OpenApiContractFixture _fixture;

    public OpenApiDocumentContractTests(OpenApiContractFixture fixture)
    {
        _fixture = fixture;
    }

    [Test]
    public async Task OpenApiDocument_IsServedByTheSingleNativePipeline()
    {
        using HttpResponseMessage nativeResponse = await _fixture.Client.GetAsync(NativeOpenApiEndpoint);
        using HttpResponseMessage retiredResponse = await _fixture.Client.GetAsync(RetiredSwashbuckleEndpoint);

        await Assert.That(nativeResponse.StatusCode).IsEqualTo(HttpStatusCode.OK)
            .Because("the native document is the only build-time and runtime contract source (INV-OAS-001)");
        await Assert.That(retiredResponse.StatusCode).IsEqualTo(HttpStatusCode.NotFound)
            .Because("a second OpenAPI pipeline must never describe the same API (INV-OAS-001)");
    }

    [Test]
    public async Task OpenApiDocument_DiscoveryIdentityHalUsesThePrimaryCandidateContract()
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);
        JsonElement schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        JsonElement identity = schemas.GetProperty("HalResourceOfEventDiscoveryIdentityDto").GetProperty("properties");
        await Assert.That(identity.TryGetProperty("expectedRevision", out _)).IsTrue();
        await Assert.That(identity.TryGetProperty("_links", out _)).IsTrue();
        foreach (string name in new[] { "EventDuplicateCandidatesDto", "HalResourceOfEventDuplicateCandidatesDto" })
        {
            string? reference = schemas.GetProperty(name).GetProperty("properties")
                .GetProperty("candidates").GetProperty("items").GetProperty("$ref").GetString();
            await Assert.That(reference).IsEqualTo("#/components/schemas/EventDuplicateCandidateDto");
        }
    }

    [Test]
    public async Task OpenApiDocument_ErrorResponsesDeclareOnlyProblemJson()
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);

        string[] violations = EnumerateResponses(document)
            .Where(response => IsErrorStatus(response.StatusCode))
            .Where(response => response.ContentTypes.Length > 0
                && !response.ContentTypes.SequenceEqual([ProblemJsonMediaType], StringComparer.Ordinal))
            .Select(response => $"{response.Selector} {response.StatusCode}: {string.Join(", ", response.ContentTypes)}")
            .ToArray();

        await Assert.That(violations).IsEmpty()
            .Because("every error body is written by the central RFC 9457 writers as application/problem+json; "
                + string.Join("; ", violations.Take(10)));
    }

    [Test]
    public async Task OpenApiDocument_SuccessResponsesAdvertiseOnlyNegotiableMediaTypes()
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);

        var violations = new List<string>();
        foreach (ResponseDescription response in EnumerateResponses(document).Where(response => response.StatusCode[0] == '2'))
        {
            bool servesJsonDocument = response.Content.Any(media =>
                IsJsonMediaType(BaseMediaType(media.Name)) && media.Value.TryGetProperty("schema", out _));
            foreach (JsonProperty media in response.Content)
            {
                string mediaType = BaseMediaType(media.Name);
                bool legacyJson = mediaType == "text/json";
                bool problemOnSuccess = mediaType == ProblemJsonMediaType;
                bool plainTextAliasOfJson = mediaType == "text/plain" && servesJsonDocument;
                if (legacyJson || problemOnSuccess || plainTextAliasOfJson)
                    violations.Add($"{response.Selector} {response.StatusCode}: {media.Name}");
            }
        }

        await Assert.That(violations).IsEmpty()
            .Because("success responses may only advertise media types the API negotiates for that result type; "
                + string.Join("; ", violations.Take(10)));
    }

    [Test]
    public async Task OpenApiDocument_ContainsNoDanglingSchemaReferences()
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);
        HashSet<string> components = document.RootElement.GetProperty("components").GetProperty("schemas")
            .EnumerateObject().Select(schema => schema.Name).ToHashSet(StringComparer.Ordinal);

        string[] dangling = EnumerateReferences(document.RootElement)
            .Where(reference => reference.StartsWith("#/components/schemas/", StringComparison.Ordinal))
            .Select(reference => reference["#/components/schemas/".Length..])
            .Where(name => !components.Contains(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        await Assert.That(dangling).IsEmpty()
            .Because("generated clients fail on unresolved component references: " + string.Join(", ", dangling));
    }

    [Test]
    public async Task OpenApiDocument_OmitsKeycloakWithoutAuthorityAndHasNoDanglingSecurityReferences()
    {
        await using var app = _fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Keycloak:AuthorizationUrl"] = null,
                    ["Keycloak:Authority"] = null
                })));
        using HttpClient client = app.CreateClient();
        using JsonDocument document = await GetOpenApiDocumentAsync(client);

        await Assert.That(TryGetSecurityScheme(document, "Keycloak", out _)).IsFalse();
        await Assert.That(UndefinedSecuritySchemeReferences(document)).IsEmpty()
            .Because("build-time generation must never reference an unavailable runtime authority");
    }

    /// <summary>Verifies default credentials, OR semantics and specialized exceptions with and without Keycloak.</summary>
    [Test]
    [Arguments(null, null, false)]
    [Arguments("https://auth.example.com/realms/ISLAMU", null, true)]
    [Arguments(null, KeycloakAuthorizationUrl, true)]
    public async Task OpenApiDocument_DescribesDefaultAuthenticationIndependentlyOfKeycloakConfiguration(
        string? authority,
        string? authorizationUrl,
        bool expectKeycloak)
    {
        await using var app = _fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Keycloak:Authority"] = authority,
                    ["Keycloak:AuthorizationUrl"] = authorizationUrl
                })));
        using HttpClient client = app.CreateClient();
        using JsonDocument document = await GetOpenApiDocumentAsync(client);

        JsonElement schemes = document.RootElement.GetProperty("components").GetProperty("securitySchemes");
        JsonElement bearer = schemes.GetProperty("Bearer");
        await Assert.That(GetStringProperty(bearer, "type")).IsEqualTo("http");
        await Assert.That(GetStringProperty(bearer, "scheme")).IsEqualTo("bearer");
        await Assert.That(GetStringProperty(bearer, "bearerFormat")).IsEqualTo("JWT");
        await Assert.That(bearer.TryGetProperty("flows", out _)).IsFalse();
        JsonElement apiKey = schemes.GetProperty(ApiAuthenticationSchemeNames.ApiKey);
        await Assert.That(GetStringProperty(apiKey, "type")).IsEqualTo("apiKey");
        await Assert.That(GetStringProperty(apiKey, "in")).IsEqualTo("header");
        await Assert.That(GetStringProperty(apiKey, "name")).IsEqualTo(ApiAuthenticationHeaderNames.ApiKey);
        await Assert.That(TryGetSecurityScheme(document, "Keycloak", out _)).IsEqualTo(expectKeycloak);
        await Assert.That(GetDocumentSecurityRequirementSchemeNames(document)).IsEmpty();
        await Assert.That(UndefinedSecuritySchemeReferences(document)).IsEmpty();

        string[] expectedSchemes = expectKeycloak
            ? ["Bearer", ApiAuthenticationSchemeNames.ApiKey, "Keycloak"]
            : ["Bearer", ApiAuthenticationSchemeNames.ApiKey];
        foreach (OperationSelector selector in new[] { "get", "post" }
            .Select(method => new OperationSelector("/api/externalapikey", method)))
        {
            JsonElement security = GetOperation(document, selector).GetProperty("security");
            await Assert.That(GetSecurityRequirementSchemeNames(security).SetEquals(expectedSchemes)).IsTrue();
            await Assert.That(security.GetArrayLength()).IsEqualTo(expectedSchemes.Length);
            foreach (JsonElement alternative in security.EnumerateArray())
            {
                await Assert.That(alternative.EnumerateObject().Count()).IsEqualTo(1);
                await Assert.That(alternative.EnumerateObject().Single().Value.GetArrayLength()).IsEqualTo(0);
            }
        }

        await Assert.That(GetEffectiveSecurityRequirementSchemeNames(document, UnrelatedAnonymousOperation)).IsEmpty();
        await Assert.That(GetEffectiveSecurityRequirementSchemeNames(
            document, new("/api/management/capabilities", "get"))).IsEmpty();
        OperationSecurityExpectation[] specializedOperations =
        [
            new(new("/api/management/tenants/preflight", "post"), [ApiAuthenticationSchemeNames.ManagedControlPlane]),
            PrivacyErasureStatusSecurityExpectation,
            new(new("/api/auth/local/credential-replacement", "post"), [ApiAuthenticationSchemeNames.LocalCredentialReplacement]),
            new(new("/api/admission/scanner/check-ins", "post"), [ApiAuthenticationSchemeNames.AdmissionScanner])
        ];
        foreach (OperationSecurityExpectation expectation in specializedOperations)
        {
            await Assert.That(GetEffectiveSecurityRequirementSchemeNames(document, expectation.Selector)
                .SetEquals(expectation.ExpectedSchemes)).IsTrue();
        }
    }

    [Test]
    [Arguments("https://auth.example.com/realms/ISLAMU", null, KeycloakAuthorizationUrl)]
    [Arguments(null, KeycloakAuthorizationUrl, KeycloakAuthorizationUrl)]
    public async Task OpenApiDocument_DescribesKeycloakImplicitFlowDeterministically(
        string? authority,
        string? authorizationUrl,
        string expectedAuthorizationUrl)
    {
        await using var app = _fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Keycloak:Authority"] = authority,
                    ["Keycloak:AuthorizationUrl"] = authorizationUrl
                })));
        using HttpClient client = app.CreateClient();
        using JsonDocument document = await GetOpenApiDocumentAsync(client);

        await Assert.That(TryGetSecurityScheme(document, "Keycloak", out JsonElement keycloak)).IsTrue();
        await Assert.That(GetStringProperty(keycloak, "type")).IsEqualTo("oauth2");
        JsonElement implicitFlow = keycloak.GetProperty("flows").GetProperty("implicit");
        await Assert.That(GetStringProperty(implicitFlow, "authorizationUrl")).IsEqualTo(expectedAuthorizationUrl);
        string[] scopes = implicitFlow.GetProperty("scopes").EnumerateObject().Select(scope => scope.Name).Order().ToArray();
        await Assert.That(scopes).IsEquivalentTo(["openid", "profile"]);
        await Assert.That(GetDocumentSecurityRequirementSchemeNames(document)).IsEmpty()
            .Because("credentials are declared per operation; a document-level requirement would protect anonymous reads");
    }

    [Test]
    public async Task OpenApiDocument_ManagedControlPlaneCredentialIsScopedToManagedPolicies()
    {
        await using var app = _fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Keycloak:AuthorizationUrl"] = KeycloakAuthorizationUrl
                })));
        using HttpClient client = app.CreateClient();
        using JsonDocument document = await GetOpenApiDocumentAsync(client);

        await Assert.That(TryGetSecurityScheme(document, ApiAuthenticationSchemeNames.ManagedControlPlane, out JsonElement scheme)).IsTrue();
        await Assert.That(GetStringProperty(scheme, "type")).IsEqualTo("apiKey");
        await Assert.That(GetStringProperty(scheme, "in")).IsEqualTo("header");
        await Assert.That(GetStringProperty(scheme, "name")).IsEqualTo(ManagedControlPlaneHeader);

        var differences = new List<string>();
        foreach (OperationSecurityExpectation expectation in ManagementOperationSecurityExpectations)
        {
            HashSet<string> actual = GetEffectiveSecurityRequirementSchemeNames(document, expectation.Selector);
            if (!actual.SetEquals(expectation.ExpectedSchemes))
                differences.Add($"{expectation.Selector}: expected={string.Join(',', expectation.ExpectedSchemes)}, actual={string.Join(',', actual)}");
        }

        if (GetEffectiveSecurityRequirementSchemeNames(document, UnrelatedAnonymousOperation)
            .Contains(ApiAuthenticationSchemeNames.ManagedControlPlane))
            differences.Add($"{UnrelatedAnonymousOperation}: unrelated anonymous operation must not use the Control Plane key");

        await Assert.That(differences).IsEmpty()
            .Because("only managed-policy operations may require the Control Plane key; " + string.Join("; ", differences));
    }

    [Test]
    public async Task OpenApiDocument_PrivacyErasureStatusUsesOnlyTheReceiptScheme()
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);

        await Assert.That(TryGetSecurityScheme(document, PrivacyErasureReceiptScheme, out JsonElement scheme)).IsTrue();
        string? description = GetStringProperty(scheme, "description");
        await Assert.That(GetStringProperty(scheme, "type")).IsEqualTo("apiKey");
        await Assert.That(GetStringProperty(scheme, "in")).IsEqualTo("header");
        await Assert.That(GetStringProperty(scheme, "name")).IsEqualTo("Authorization");
        await Assert.That(description).Contains("Authorization: ErasureReceipt <receipt>");
        await Assert.That(description!.Contains("Bearer", StringComparison.OrdinalIgnoreCase)).IsFalse();
        await Assert.That(GetEffectiveSecurityRequirementSchemeNames(document, PrivacyErasureStatusSecurityExpectation.Selector)
            .SetEquals(PrivacyErasureStatusSecurityExpectation.ExpectedSchemes)).IsTrue()
            .Because("the receipt-only status route must not inherit bearer authentication");
    }

    [Test]
    public async Task OpenApiDocument_WriteRequestBodiesOfferVersionedJsonAliases()
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);
        JsonElement content = GetOperation(document, new("/api/event", "post"))
            .GetProperty("requestBody").GetProperty("content");

        await Assert.That(content.TryGetProperty("application/json; v=0.1", out JsonElement versioned)).IsTrue();
        await Assert.That(GetStringProperty(versioned.GetProperty("schema"), "$ref")).IsNotNull();
        await Assert.That(content.EnumerateObject().Any(media => BaseMediaType(media.Name) == "text/json")).IsFalse()
            .Because("the legacy text/json alias is no longer accepted by the JSON input formatter");
    }

    [Test]
    public async Task OpenApiDocument_HalComponentsExposeLinksAndTypedEmbeddedItems()
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);
        JsonElement schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        foreach (string name in RepresentativeHalResourceSchemas)
        {
            await Assert.That(schemas.GetProperty(name).GetProperty("properties").TryGetProperty("_links", out _)).IsTrue()
                .Because($"{name} must describe its HAL _links relation map");
        }

        foreach ((string embedded, string item) in RepresentativeHalEmbeddedSchemas)
        {
            string? reference = GetStringProperty(
                schemas.GetProperty(embedded).GetProperty("properties").GetProperty("items").GetProperty("items"), "$ref");
            await Assert.That(reference).IsEqualTo($"#/components/schemas/{item}");
        }
    }

    [Test]
    [Arguments("RoleEnum")]
    [Arguments("GuestRecoveryPolicyEnum")]
    [Arguments("DeploymentMode")]
    public async Task OpenApiDocument_PublicEnumsAreStringSchemas(string schemaName)
    {
        using JsonDocument document = await GetOpenApiDocumentAsync(_fixture.Client);
        JsonElement schema = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);

        await Assert.That(GetStringProperty(schema, "type")).IsEqualTo("string");
        await Assert.That(schema.GetProperty("enum").EnumerateArray().All(value => value.ValueKind == JsonValueKind.String)).IsTrue();
        await Assert.That(schema.GetProperty("enum").GetArrayLength()).IsGreaterThan(0);
    }

    private static async Task<JsonDocument> GetOpenApiDocumentAsync(HttpClient client)
    {
        using HttpResponseMessage response = await client.GetAsync(NativeOpenApiEndpoint);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static IEnumerable<ResponseDescription> EnumerateResponses(JsonDocument document)
    {
        foreach (JsonProperty path in document.RootElement.GetProperty("paths").EnumerateObject())
            foreach (JsonProperty operation in path.Value.EnumerateObject())
            {
                if (operation.Value.ValueKind != JsonValueKind.Object
                    || !operation.Value.TryGetProperty("responses", out JsonElement responses))
                    continue;

                foreach (JsonProperty response in responses.EnumerateObject())
                {
                    JsonElement content = response.Value.TryGetProperty("content", out JsonElement value)
                        && value.ValueKind == JsonValueKind.Object ? value : default;
                    JsonProperty[] media = content.ValueKind == JsonValueKind.Object ? content.EnumerateObject().ToArray() : [];
                    yield return new ResponseDescription(
                        new OperationSelector(path.Name, operation.Name),
                        response.Name,
                        media,
                        media.Select(entry => entry.Name).ToArray());
                }
            }
    }

    private static IEnumerable<string> EnumerateReferences(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name == "$ref" && property.Value.ValueKind == JsonValueKind.String)
                    yield return property.Value.GetString()!;
                foreach (string nested in EnumerateReferences(property.Value))
                    yield return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
                foreach (string nested in EnumerateReferences(item))
                    yield return nested;
        }
    }

    private static bool IsErrorStatus(string statusCode) =>
        statusCode.Length == 3 && statusCode[0] is '4' or '5';

    private static string BaseMediaType(string mediaType)
    {
        int parameterStart = mediaType.IndexOf(';', StringComparison.Ordinal);
        return (parameterStart < 0 ? mediaType : mediaType[..parameterStart]).Trim();
    }

    private static bool IsJsonMediaType(string mediaType) =>
        mediaType == "application/json" || mediaType.EndsWith("+json", StringComparison.Ordinal);

    private static string[] UndefinedSecuritySchemeReferences(JsonDocument document)
    {
        HashSet<string> definitions = document.RootElement.GetProperty("components").GetProperty("securitySchemes")
            .EnumerateObject().Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        var references = new HashSet<string>(StringComparer.Ordinal);
        if (document.RootElement.TryGetProperty("security", out JsonElement documentSecurity))
            references.UnionWith(GetSecurityRequirementSchemeNames(documentSecurity));
        foreach (JsonProperty path in document.RootElement.GetProperty("paths").EnumerateObject())
            foreach (JsonProperty operation in path.Value.EnumerateObject())
            {
                if (operation.Value.ValueKind == JsonValueKind.Object
                    && operation.Value.TryGetProperty("security", out JsonElement operationSecurity))
                    references.UnionWith(GetSecurityRequirementSchemeNames(operationSecurity));
            }

        return references.Where(reference => !definitions.Contains(reference)).ToArray();
    }

    private static bool TryGetSecurityScheme(JsonDocument document, string schemeName, out JsonElement scheme)
    {
        scheme = default;
        return document.RootElement.TryGetProperty("components", out JsonElement components)
            && components.TryGetProperty("securitySchemes", out JsonElement securitySchemes)
            && securitySchemes.TryGetProperty(schemeName, out scheme);
    }

    private static HashSet<string> GetDocumentSecurityRequirementSchemeNames(JsonDocument document) =>
        document.RootElement.TryGetProperty("security", out JsonElement security)
            ? GetSecurityRequirementSchemeNames(security)
            : [];

    private static HashSet<string> GetEffectiveSecurityRequirementSchemeNames(JsonDocument document, OperationSelector selector)
    {
        JsonElement operation = GetOperation(document, selector);
        return operation.TryGetProperty("security", out JsonElement security)
            ? GetSecurityRequirementSchemeNames(security)
            : GetDocumentSecurityRequirementSchemeNames(document);
    }

    private static HashSet<string> GetSecurityRequirementSchemeNames(JsonElement security) =>
        security.ValueKind == JsonValueKind.Array
            ? security.EnumerateArray()
                .Where(requirement => requirement.ValueKind == JsonValueKind.Object)
                .SelectMany(requirement => requirement.EnumerateObject().Select(entry => entry.Name))
                .ToHashSet(StringComparer.Ordinal)
            : [];

    private static JsonElement GetOperation(JsonDocument document, OperationSelector selector) =>
        document.RootElement.GetProperty("paths").GetProperty(selector.Path).GetProperty(selector.Method);

    private static string? GetStringProperty(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(propertyName, out JsonElement property)
        && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private readonly record struct OperationSelector(string Path, string Method)
    {
        public override string ToString() => $"{Method.ToUpperInvariant()} {Path}";
    }

    private readonly record struct OperationSecurityExpectation(
        OperationSelector Selector,
        IReadOnlyCollection<string> ExpectedSchemes);

    private sealed record ResponseDescription(
        OperationSelector Selector,
        string StatusCode,
        JsonProperty[] Content,
        string[] ContentTypes);
}
