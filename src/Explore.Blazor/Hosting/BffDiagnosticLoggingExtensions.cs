using Explore.ServiceDefaults.Diagnostics;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace Explore.Blazor.Hosting;

/// <summary>Configures the split BFF's native diagnostic boundary before export.</summary>
public static class BffDiagnosticLoggingExtensions
{
    /// <summary>
    /// Routes BFF logging through Serilog behind the diagnostic boundary: inherited
    /// <c>ILogger.BeginScope</c> state never reaches Serilog, so a scope key cannot replace an
    /// argument bound by the native event, and only those arguments are exported.
    /// </summary>
    public static IHostBuilder UseBffDiagnosticLogging(this IHostBuilder builder) =>
        builder.UseSerilog(
                (context, services, loggerConfiguration) => loggerConfiguration
                    .ReadFrom.Configuration(context.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext()
                    .WithBffDiagnosticConfidentiality(),
                writeToProviders: true)
            .ConfigureServices((_, services) => services.IgnoreLoggingScopes());

    public static LoggerConfiguration WithBffDiagnosticConfidentiality(this LoggerConfiguration configuration) =>
        configuration.Enrich.With(new BffDiagnosticLogEnricher())
            .Filter.ByExcluding(logEvent =>
                logEvent.Properties.TryGetValue("SourceContext", out var source)
                && source is ScalarValue { Value: string category }
                && IsFrameworkCategory(category));

    internal static bool IsFrameworkCategory(string? category) =>
        category?.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) == true
        || category?.StartsWith("Microsoft.IdentityModel.", StringComparison.Ordinal) == true
        || category?.StartsWith("System.Net.Http.", StringComparison.Ordinal) == true
        || category?.StartsWith("Yarp.ReverseProxy.", StringComparison.Ordinal) == true
        || category?.StartsWith("Microsoft.Extensions.Hosting.Internal.Host", StringComparison.Ordinal) == true
        || category?.StartsWith("Microsoft.Hosting.Lifetime", StringComparison.Ordinal) == true;

    private sealed class BffDiagnosticLogEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            // Names alone are not authority: retain only the arguments this native event binds.
            var ownedFields = logEvent.MessageTemplate.Tokens.OfType<PropertyToken>()
                .Select(token => token.PropertyName).ToHashSet(StringComparer.Ordinal);
            foreach (string name in logEvent.Properties.Keys.ToArray())
            {
                if (name != "SourceContext" && !ownedFields.Contains(name))
                    logEvent.RemovePropertyIfPresent(name);
            }
        }
    }
}
