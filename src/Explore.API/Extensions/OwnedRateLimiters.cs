using System.Threading.RateLimiting;

namespace Explore.API.Extensions;

/// <summary>
/// Owns the global rate limiters the API composes and disposes them when the host's services are disposed.
/// ASP.NET Core treats <see cref="Microsoft.AspNetCore.RateLimiting.RateLimiterOptions.GlobalLimiter"/> as
/// application-owned and never disposes it, and a chained limiter does not dispose the limiters it chains. Each
/// partitioned limiter runs a 100 ms replenishment timer from the moment it is created, so one that is never disposed
/// keeps running after its host stops, and keeps that host's request pipeline and services in memory.
/// </summary>
internal sealed class OwnedRateLimiters : IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<PartitionedRateLimiter<HttpContext>> _limiters = [];
    private bool _disposed;

    /// <summary>Takes ownership of <paramref name="limiter"/> and returns it.</summary>
    internal PartitionedRateLimiter<HttpContext> Own(PartitionedRateLimiter<HttpContext> limiter)
    {
        ArgumentNullException.ThrowIfNull(limiter);
        lock (_gate)
        {
            if (_disposed)
            {
                limiter.Dispose();
                throw new ObjectDisposedException(nameof(OwnedRateLimiters));
            }

            _limiters.Add(limiter);
        }

        return limiter;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;

            // A chain is created after the limiters it chains, so disposing in reverse stops each chain first.
            for (int i = _limiters.Count - 1; i >= 0; i--)
                _limiters[i].Dispose();
            _limiters.Clear();
        }
    }
}
