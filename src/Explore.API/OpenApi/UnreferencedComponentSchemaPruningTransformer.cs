using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Explore.API.OpenApi;

/// <summary>
/// Removes component schemas that no published operation can reach from the audience-scoped documents, so each
/// scoped document is a lean, self-contained contract rather than the first-party schema catalogue.
/// </summary>
/// <remarks>
/// Catalogue-style document transformers register component schemas for every HAL wrapper and string enum the
/// API knows. The first-party document keeps them all, because the generated Web client is compiled from it; the
/// scoped documents keep only the schemas transitively referenced from their operations. Reference traversal stops
/// at each <see cref="OpenApiSchemaReference"/> and continues through the referenced component, so cycles terminate.
/// </remarks>
public sealed class UnreferencedComponentSchemaPruningTransformer : IOpenApiDocumentTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.DocumentName == AudienceDocumentSelection.FirstPartyDocument
            || document.Components?.Schemas is not { Count: > 0 } components)
            return Task.CompletedTask;

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        foreach (IOpenApiSchema schema in EnumerateOperationSchemas(document))
            Visit(schema, reachable, pending);

        while (pending.TryDequeue(out string? id))
        {
            if (components.TryGetValue(id, out IOpenApiSchema? component))
                Visit(component, reachable, pending, followReference: false);
        }

        foreach (string unreachable in components.Keys.Where(id => !reachable.Contains(id)).ToArray())
            components.Remove(unreachable);

        return Task.CompletedTask;
    }

    private static IEnumerable<IOpenApiSchema> EnumerateOperationSchemas(OpenApiDocument document)
    {
        if (document.Paths is null)
            yield break;

        foreach (IOpenApiPathItem pathItem in document.Paths.Values)
        {
            foreach (IOpenApiParameter parameter in pathItem.Parameters ?? [])
                foreach (IOpenApiSchema schema in ParameterSchemas(parameter))
                    yield return schema;

            if (pathItem.Operations is null)
                continue;

            foreach (OpenApiOperation operation in pathItem.Operations.Values)
            {
                foreach (IOpenApiParameter parameter in operation.Parameters ?? [])
                    foreach (IOpenApiSchema schema in ParameterSchemas(parameter))
                        yield return schema;

                foreach (IOpenApiSchema schema in ContentSchemas(operation.RequestBody?.Content))
                    yield return schema;

                if (operation.Responses is null)
                    continue;

                foreach (IOpenApiResponse response in operation.Responses.Values)
                {
                    foreach (IOpenApiSchema schema in ContentSchemas(response.Content))
                        yield return schema;
                    foreach (IOpenApiHeader header in response.Headers?.Values ?? [])
                    {
                        if (header.Schema is not null)
                            yield return header.Schema;
                        foreach (IOpenApiSchema schema in ContentSchemas(header.Content))
                            yield return schema;
                    }
                }
            }
        }
    }

    private static IEnumerable<IOpenApiSchema> ParameterSchemas(IOpenApiParameter parameter)
    {
        if (parameter.Schema is not null)
            yield return parameter.Schema;
        foreach (IOpenApiSchema schema in ContentSchemas(parameter.Content))
            yield return schema;
    }

    private static IEnumerable<IOpenApiSchema> ContentSchemas(IDictionary<string, OpenApiMediaType>? content) =>
        content?.Values.Select(media => media.Schema).OfType<IOpenApiSchema>() ?? [];

    private static void Visit(
        IOpenApiSchema schema,
        HashSet<string> reachable,
        Queue<string> pending,
        bool followReference = true)
    {
        if (followReference && schema is OpenApiSchemaReference reference)
        {
            string? id = reference.Reference.Id;
            if (id is not null && reachable.Add(id))
                pending.Enqueue(id);
            return;
        }

        if (schema is not OpenApiSchema concrete)
            return;

        foreach (IOpenApiSchema child in Children(concrete))
            Visit(child, reachable, pending);
        foreach (OpenApiSchemaReference mapped in concrete.Discriminator?.Mapping?.Values ?? [])
            Visit(mapped, reachable, pending);
    }

    private static IEnumerable<IOpenApiSchema> Children(OpenApiSchema schema)
    {
        foreach (IOpenApiSchema property in schema.Properties?.Values ?? [])
            yield return property;
        foreach (IOpenApiSchema property in schema.PatternProperties?.Values ?? [])
            yield return property;
        foreach (IOpenApiSchema member in (schema.AllOf ?? []).Concat(schema.AnyOf ?? []).Concat(schema.OneOf ?? []))
            yield return member;
        if (schema.Items is not null)
            yield return schema.Items;
        if (schema.AdditionalProperties is not null)
            yield return schema.AdditionalProperties;
        if (schema.Not is not null)
            yield return schema.Not;
    }
}
