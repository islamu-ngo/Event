namespace Explore.Application.Contracts.Services;

public readonly record struct FeatureFlagDecision(bool Enabled, bool EvaluationFailed);

/// <summary>Evaluates a deployment decision, never permission to act on an event.</summary>
public interface IFeatureFlagService
{
    Task<FeatureFlagDecision> EvaluateAsync(string key, Guid? tenantId, CancellationToken ct);
}
