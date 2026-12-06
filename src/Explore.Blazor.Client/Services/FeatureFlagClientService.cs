using Explore.Blazor.Client.Clients;

namespace Explore.Blazor.Client.Services;

public interface IFeatureFlagClientService
{
    Task LoadFlagsAsync();
    void Clear();
}

public class FeatureFlagClientService : IFeatureFlagClientService
{
    private readonly IFeaturesClient _api;
    private readonly FeatureStateContainer _featureState;
    private readonly ILogger<FeatureFlagClientService> _logger;

    public FeatureFlagClientService(
        IFeaturesClient api,
        FeatureStateContainer featureState,
        ILogger<FeatureFlagClientService> logger)
    {
        _api = api;
        _featureState = featureState;
        _logger = logger;
    }

    public async Task LoadFlagsAsync()
    {
        var generation = _featureState.Clear();
        try
        {
            var response = await _api.GetMyFeatureFlagsAsync();
            _featureState.Complete(generation, response);
        }
        catch (ApiException ex) when (ex.StatusCode == 401)
        {
            _logger.LogDebug("Feature flags not loaded — user is not authenticated");
        }
        catch (Exception)
        {
            _logger.LogWarning("Failed to load feature flags from API");
        }
    }

    public void Clear() => _featureState.Clear();
}
