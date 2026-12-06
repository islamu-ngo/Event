using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Explore.ApiContractInventory;

/// <summary>
/// Exports the machine-readable RFC 9457 problem registry, <c>schemas/api-problem-codes.v1.json</c>, from the
/// <c>x-problem-codes</c> and <c>x-problem-types</c> extensions of the full OpenAPI document.
/// </summary>
/// <remarks>
/// Clients branch on the stable <c>code</c> extension of a problem document, never on its human-readable title or
/// detail. The registry lists the central catalogue those writers use; it fails closed when the document does not
/// carry the catalogue, so a missing transformer can never silently publish an empty registry.
/// </remarks>
public static class ProblemCodeRegistryExporter
{
    /// <summary>The published registry's schema version.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Renders the registry, or throws when the OpenAPI document carries no problem catalogue.</summary>
    public static string Export(JsonDocument openApi)
    {
        ArgumentNullException.ThrowIfNull(openApi);
        JsonElement root = openApi.RootElement;
        if (!root.TryGetProperty("x-problem-codes", out JsonElement codes) || codes.ValueKind != JsonValueKind.Array
            || codes.GetArrayLength() == 0)
            throw new InvalidOperationException("The OpenAPI document carries no x-problem-codes catalogue.");
        if (!root.TryGetProperty("x-problem-types", out JsonElement types) || types.ValueKind != JsonValueKind.Array
            || types.GetArrayLength() == 0)
            throw new InvalidOperationException("The OpenAPI document carries no x-problem-types catalogue.");

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", SchemaVersion);
            writer.WriteString("source", "schemas/openapi_islamu-event.json");
            writer.WriteString("mediaType", "application/problem+json");
            writer.WriteStartArray("codes");
            foreach (string code in codes.EnumerateArray().Select(code => code.GetString()!).Order(StringComparer.Ordinal))
                writer.WriteStringValue(code);
            writer.WriteEndArray();
            writer.WriteStartArray("types");
            foreach (JsonElement type in types.EnumerateArray()
                .OrderBy(type => type.GetProperty("name").GetString(), StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("name", type.GetProperty("name").GetString());
                writer.WriteString("type", type.GetProperty("type").GetString());
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }
}
