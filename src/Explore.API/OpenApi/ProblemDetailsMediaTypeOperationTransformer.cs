using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Explore.API.OpenApi;

/// <summary>
/// Declares every documented error body with the RFC 9457 <c>application/problem+json</c> media type the
/// central ProblemDetails writers actually send, and keeps problem documents off success responses.
/// </summary>
/// <remarks>
/// Controller-level <c>[Produces]</c> metadata applies to every response of an action, so without this pass a
/// <c>404</c> advertises <c>application/hal+json</c> and a <c>200</c> may advertise <c>application/problem+json</c>.
/// The schema each action declared is preserved; only the media-type keys change.
/// </remarks>
public sealed class ProblemDetailsMediaTypeOperationTransformer : IOpenApiOperationTransformer
{
    /// <summary>The single media type every documented 4xx/5xx body uses.</summary>
    public const string ProblemJsonMediaType = "application/problem+json";

    /// <inheritdoc />
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (operation.Responses is null)
            return Task.CompletedTask;

        foreach ((string statusCode, IOpenApiResponse response) in operation.Responses)
        {
            IDictionary<string, OpenApiMediaType>? content = response.Content;
            if (content is null || content.Count == 0)
                continue;

            if (IsErrorStatus(statusCode))
                NormalizeErrorContent(content);
            else
                RemoveProblemContentFromSuccess(content);
        }

        return Task.CompletedTask;
    }

    internal static bool IsErrorStatus(string statusCode) =>
        statusCode.Length == 3 && statusCode[0] is '4' or '5';

    private static void NormalizeErrorContent(IDictionary<string, OpenApiMediaType> content)
    {
        IOpenApiSchema? schema = SelectDeclaredSchema(content);
        content.Clear();
        content[ProblemJsonMediaType] = new OpenApiMediaType { Schema = schema };
    }

    private static IOpenApiSchema? SelectDeclaredSchema(IDictionary<string, OpenApiMediaType> content)
    {
        if (content.TryGetValue(ProblemJsonMediaType, out OpenApiMediaType? problem) && problem.Schema is not null)
            return problem.Schema;

        return content
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => entry.Value.Schema)
            .FirstOrDefault(schema => schema is not null);
    }

    private static void RemoveProblemContentFromSuccess(IDictionary<string, OpenApiMediaType> content)
    {
        string[] problemKeys = content.Keys
            .Where(key => key.StartsWith(ProblemJsonMediaType, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (problemKeys.Length == content.Count)
            return;

        foreach (string key in problemKeys)
            content.Remove(key);
    }
}
