using ISLAMU.Wire.Contracts.Learning;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Explore.API.OpenApi;

/// <summary>Closes only learning input objects, mirroring their strict wire deserialization.</summary>
public sealed class LearningRequestSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        Apply(schema, context.JsonTypeInfo.Type);
        return Task.CompletedTask;
    }

    private static void Apply(OpenApiSchema schema, Type type)
    {
        if (type == typeof(LearningClaimTourRequest)
            || type == typeof(LearningAcknowledgeRequirementRequest)
            || type == typeof(UpdateLearningGuidancePolicyRequest)
            || type == typeof(LearningGuidancePolicyPayload)
            || type == typeof(LearningGuidanceFamilyOverrideDto)
            || type == typeof(LearningRecordTourOutcomeRequest)
            || type == typeof(LearningUpdatePreferencesRequest)
            || type == typeof(LearningApplyPracticeActionRequest)
            || type == typeof(LearningManageSpaceRequest))
        {
            schema.AdditionalPropertiesAllowed = false;
            schema.AdditionalProperties = null;
        }
    }
}
