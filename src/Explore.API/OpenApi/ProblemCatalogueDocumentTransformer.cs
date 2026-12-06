using System.Reflection;
using System.Text.Json.Nodes;
using Explore.API.ExceptionHandling;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Explore.API.OpenApi;

/// <summary>
/// Publishes the central RFC 9457 problem catalogue as the document-level <c>x-problem-codes</c> and
/// <c>x-problem-types</c> extensions, so the committed registry is generated from the same constants the
/// ProblemDetails writers use.
/// </summary>
public sealed class ProblemCatalogueDocumentTransformer : IOpenApiDocumentTransformer
{
    /// <summary>The stable machine-readable <c>code</c> extension values of the central catalogue, ordered.</summary>
    public static IReadOnlyList<string> Codes { get; } = ReadConstants(typeof(ApiProblemCodes))
        .Select(constant => constant.Value).Order(StringComparer.Ordinal).ToArray();

    /// <summary>The problem <c>type</c> URIs of the central catalogue, ordered by name.</summary>
    public static IReadOnlyList<(string Name, string Uri)> Types { get; } = ReadConstants(typeof(ApiProblemTypes))
        .OrderBy(constant => constant.Name, StringComparer.Ordinal).ToArray();

    /// <inheritdoc />
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
        document.Extensions["x-problem-codes"] = new JsonNodeExtension(
            new JsonArray(Codes.Select(code => (JsonNode)JsonValue.Create(code)).ToArray()));
        document.Extensions["x-problem-types"] = new JsonNodeExtension(
            new JsonArray(Types.Select(type => (JsonNode)new JsonObject
            {
                ["name"] = type.Name,
                ["type"] = type.Uri
            }).ToArray()));
        return Task.CompletedTask;
    }

    private static IEnumerable<(string Name, string Value)> ReadConstants(Type catalogue) =>
        catalogue.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field is { IsLiteral: true, IsInitOnly: false } && field.FieldType == typeof(string))
            .Select(field => (field.Name, (string)field.GetRawConstantValue()!));
}
