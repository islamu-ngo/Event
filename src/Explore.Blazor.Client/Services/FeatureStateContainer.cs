namespace Explore.Blazor.Client.Services;

public class FeatureStateContainer
{
    private readonly object _sync = new();
    private long _generation;
    private Dictionary<string, bool> _flags = new();

    public bool IsEnabled(string flagKey)
    {
        lock (_sync) return _flags.TryGetValue(flagKey, out var enabled) && enabled;
    }

    public void SetFlags(Dictionary<string, bool> flags)
    {
        lock (_sync) { ++_generation; _flags = new(flags); }
    }

    public long Clear()
    {
        lock (_sync) { _flags = []; return ++_generation; }
    }

    internal void Complete(long generation, IDictionary<string, bool> flags)
    {
        lock (_sync)
            if (generation == _generation) _flags = new(flags);
    }

    public IReadOnlyDictionary<string, bool> All { get { lock (_sync) return _flags.AsReadOnly(); } }
}
