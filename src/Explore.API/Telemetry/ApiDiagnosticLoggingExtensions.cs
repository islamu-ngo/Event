using Explore.ServiceDefaults.Diagnostics;
using Serilog;

namespace Explore.API.Telemetry;

internal static class ApiDiagnosticLoggingExtensions
{
    /// <summary>
    /// Keeps inherited Microsoft logging scopes outside Serilog so they cannot
    /// replace native event arguments before the diagnostic enricher runs.
    /// </summary>
    internal static IHostBuilder UseApiDiagnosticLogging(this IHostBuilder builder) =>
        builder.UseSerilog(
                (context, services, loggerConfiguration) => loggerConfiguration
                    .ReadFrom.Configuration(context.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.With(new ApiDiagnosticLogEnricher())
                    .Filter.ByExcluding(logEvent =>
                        logEvent.Properties.TryGetValue("SourceContext", out var source)
                        && source is Serilog.Events.ScalarValue { Value: string category }
                        && ApiDiagnosticLogEnricher.IsFrameworkCategory(category))
                    // RequestLoggingMiddleware owns safe HTTP events; framework
                    // request-start/finish messages contain raw URLs before routing.
                    .MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", Serilog.Events.LogEventLevel.Warning),
                writeToProviders: true)
            .ConfigureServices((_, services) => services.IgnoreLoggingScopes());
}
