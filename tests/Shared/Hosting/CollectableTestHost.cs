using System.Reflection;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Explore.Tests.Shared.Hosting;

/// <summary>
/// Lets a disposed test host be garbage-collected. A test process builds hundreds of hosts, and a framework timer
/// that outlives its host keeps the host's whole service graph in memory until the operating system kills the
/// process. Register it in a <c>WebApplicationFactory</c>'s test services.
/// </summary>
internal static class CollectableTestHost
{
    /// <summary>
    /// Releases the two kinds of framework timer that keep a disposed host reachable: the endpoint rate limiter
    /// inside each <c>RateLimitingMiddleware</c>, which ASP.NET Core never disposes (dotnet/aspnetcore#66434;
    /// temporary TMP-HOSTING-001), and the <c>IHttpClientFactory</c> handler-expiry timers, which keep a host for
    /// about two minutes after its last outbound call. The API disposes its own global limiters
    /// (<c>OwnedRateLimiters</c>).
    /// </summary>
    internal static IServiceCollection AddCollectableTestHost(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.ConfigureHttpClientDefaults(client => client.SetHandlerLifetime(Timeout.InfiniteTimeSpan));
        services.AddSingleton<EndpointLimiterRelease>();
        services.AddTransient<IStartupFilter, EndpointLimiterReleaseStartupFilter>();
        return services;
    }

    /// <summary>Hands the built request pipeline to <see cref="EndpointLimiterRelease"/>.</summary>
    private sealed class EndpointLimiterReleaseStartupFilter(EndpointLimiterRelease release) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            // The outermost component receives the rest of the pipeline once it is built.
            app.Use(pipeline =>
            {
                release.Track(pipeline);
                return pipeline;
            });
            next(app);
        };
    }

    /// <summary>
    /// <c>RateLimitingMiddleware</c> creates an endpoint limiter that it never disposes, and the limiter's 100 ms
    /// timer keeps the middleware, the request pipeline and the host reachable. The middleware is internal, so this
    /// finds every instance by walking the built pipeline and disposes each endpoint limiter with the host's services.
    /// Temporary TMP-HOSTING-001: remove it once ASP.NET Core disposes the limiter itself (dotnet/aspnetcore#66435).
    /// </summary>
    private sealed class EndpointLimiterRelease : IDisposable
    {
        private const string MiddlewareTypeName = "Microsoft.AspNetCore.RateLimiting.RateLimitingMiddleware";
        private const string LimiterField = "_endpointLimiter";
        private const BindingFlags InstanceFields =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private readonly Lock _gate = new();
        private readonly HashSet<PartitionedRateLimiter<HttpContext>> _limiters = new(ReferenceEqualityComparer.Instance);

        internal void Track(RequestDelegate pipeline)
        {
            var pending = new Queue<object>();
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            pending.Enqueue(pipeline);
            while (pending.TryDequeue(out object? item))
            {
                if (!seen.Add(item))
                    continue;
                if (item is Delegate callback)
                {
                    foreach (Delegate single in callback.GetInvocationList())
                        if (single.Target is { } target)
                            pending.Enqueue(target);
                    continue;
                }

                if (item.GetType().FullName == MiddlewareTypeName)
                    Collect(item);
                // A middleware keeps the next delegate in a field and a UseWhen branch keeps its delegates in a
                // closure. A middleware whose Invoke takes services is held by a closure as `object instance`.
                for (Type? type = item.GetType(); type is not null && type != typeof(object); type = type.BaseType)
                    foreach (FieldInfo field in type.GetFields(InstanceFields))
                        if ((field.FieldType == typeof(object) || typeof(Delegate).IsAssignableFrom(field.FieldType))
                            && field.GetValue(item) is { } next)
                            pending.Enqueue(next);
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                foreach (PartitionedRateLimiter<HttpContext> limiter in _limiters)
                    limiter.Dispose();
                _limiters.Clear();
            }
        }

        private void Collect(object middleware)
        {
            FieldInfo? field = middleware.GetType().GetField(LimiterField, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field is null || !typeof(PartitionedRateLimiter<HttpContext>).IsAssignableFrom(field.FieldType))
                throw new InvalidOperationException(
                    $"{MiddlewareTypeName} has no endpoint-limiter field '{LimiterField}'. Its shape changed: check " +
                    "whether ASP.NET Core now disposes the limiter, and update or remove CollectableTestHost " +
                    "(temporary TMP-HOSTING-001).");
            if (field.GetValue(middleware) is PartitionedRateLimiter<HttpContext> limiter)
                lock (_gate)
                    _limiters.Add(limiter);
        }
    }
}
