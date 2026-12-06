using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Explore.ApiContractInventory;

/// <summary>
/// Validates and exports the operation support catalogue carried by the full OpenAPI document.
/// </summary>
/// <remarks>
/// Each operation's support promise is declared once in code with <c>[ApiSupport]</c> and surfaced as the
/// <c>x-api-support</c>, <c>x-api-audience</c>, <c>x-api-owner</c> and <c>x-api-since</c> extensions. This catalogue
/// fails closed on any missing, unknown or duplicated declaration and exports only the non-private rows as the
/// machine-readable <c>schemas/api-support-catalogue.v1.json</c> adopters can rely on.
/// </remarks>
public static class OperationSupportCatalogue
{
    /// <summary>The published catalogue's schema version.</summary>
    public const int SchemaVersion = 1;

    /// <summary>The support levels an operation may declare.</summary>
    public static IReadOnlySet<string> SupportLevels { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "core", "optional", "preview", "private" };

    /// <summary>The audiences an operation may declare.</summary>
    public static IReadOnlySet<string> Audiences { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "public", "operator", "first-party" };

    /// <summary>The accountable owners an operation may name.</summary>
    public static IReadOnlySet<string> Owners { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "platform-api", "platform-security", "platform-web", "platform-operations" };

    /// <summary>Reads one catalogue entry per operation from an OpenAPI document.</summary>
    public static IReadOnlyList<OperationSupportEntry> Read(JsonDocument openApi)
    {
        ArgumentNullException.ThrowIfNull(openApi);
        var entries = new List<OperationSupportEntry>();
        if (!openApi.RootElement.TryGetProperty("paths", out JsonElement paths) || paths.ValueKind != JsonValueKind.Object)
            return entries;

        foreach (JsonProperty path in paths.EnumerateObject())
            foreach (JsonProperty operation in path.Value.EnumerateObject())
            {
                if (operation.Value.ValueKind != JsonValueKind.Object || !IsHttpMethod(operation.Name))
                    continue;

                entries.Add(new OperationSupportEntry(
                    OperationId: ReadString(operation.Value, "operationId"),
                    Method: operation.Name.ToUpperInvariant(),
                    Path: path.Name,
                    Support: ReadString(operation.Value, "x-api-support"),
                    Audience: ReadString(operation.Value, "x-api-audience"),
                    Owner: ReadString(operation.Value, "x-api-owner"),
                    Since: ReadString(operation.Value, "x-api-since"),
                    WorkflowGroup: ReadFirstTag(operation.Value)));
            }

        return entries;
    }

    /// <summary>Returns one actionable message per catalogue defect; an empty result means the catalogue is complete.</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<OperationSupportEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var violations = new List<string>();
        if (entries.Count == 0)
            violations.Add("The OpenAPI document exposes no operations.");

        foreach (OperationSupportEntry entry in entries)
        {
            string label = $"{entry.Method} {entry.Path}";
            if (string.IsNullOrWhiteSpace(entry.OperationId))
                violations.Add($"{label}: missing operationId.");
            if (entry.Support is null || !SupportLevels.Contains(entry.Support))
                violations.Add($"{label}: x-api-support '{entry.Support ?? "(missing)"}' is not one of {string.Join('|', SupportLevels.Order())}; declare [ApiSupport] on the controller or action.");
            if (entry.Audience is null || !Audiences.Contains(entry.Audience))
                violations.Add($"{label}: x-api-audience '{entry.Audience ?? "(missing)"}' is not one of {string.Join('|', Audiences.Order())}.");
            if (entry.Owner is null || !Owners.Contains(entry.Owner))
                violations.Add($"{label}: x-api-owner '{entry.Owner ?? "(missing)"}' is not a known contract owner.");
            if (string.IsNullOrWhiteSpace(entry.Since))
                violations.Add($"{label}: x-api-since is missing.");
            if (entry.Support == "private" && entry.Audience != "first-party")
                violations.Add($"{label}: a private operation serves first-party clients only, not '{entry.Audience}'.");
        }

        foreach (IGrouping<string, OperationSupportEntry> duplicate in entries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.OperationId))
            .GroupBy(entry => entry.OperationId!, StringComparer.Ordinal)
            .Where(group => group.Count() > 1))
        {
            violations.Add($"operationId '{duplicate.Key}' is declared by {duplicate.Count()} operations.");
        }

        return violations;
    }

    /// <summary>Renders the external catalogue: every non-private operation, ordered by operationId.</summary>
    public static string Export(IReadOnlyList<OperationSupportEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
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
            writer.WriteStartArray("operations");
            foreach (OperationSupportEntry entry in entries
                .Where(entry => entry.Support != "private")
                .OrderBy(entry => entry.OperationId, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("operationId", entry.OperationId);
                writer.WriteString("method", entry.Method);
                writer.WriteString("path", entry.Path);
                writer.WriteString("support", entry.Support);
                writer.WriteString("audience", entry.Audience);
                writer.WriteString("owner", entry.Owner);
                writer.WriteString("since", entry.Since);
                writer.WriteString("workflowGroup", entry.WorkflowGroup);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    private static bool IsHttpMethod(string name) =>
        name is "get" or "put" or "post" or "delete" or "options" or "head" or "patch" or "trace";

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? ReadFirstTag(JsonElement operation) =>
        operation.TryGetProperty("tags", out JsonElement tags) && tags.ValueKind == JsonValueKind.Array
            ? tags.EnumerateArray().Where(tag => tag.ValueKind == JsonValueKind.String)
                .Select(tag => tag.GetString()).FirstOrDefault()
            : null;
}

/// <summary>One operation's support declaration as published in the full OpenAPI document.</summary>
public sealed record OperationSupportEntry(
    string? OperationId,
    string Method,
    string Path,
    string? Support,
    string? Audience,
    string? Owner,
    string? Since,
    string? WorkflowGroup);
