using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace Explore.Blazor.Hosting;

/// <summary>Configures the split BFF's native diagnostic boundary before export.</summary>
public static class BffDiagnosticLoggingExtensions
{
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
        // Standard Serilog/ASP.NET Core runtime metadata stripped from BFF sinks without
        // indicating an untrusted application BeginScope that could overwrite template fields.
        private static readonly HashSet<string> KnownRuntimeMetadataProperties = new(StringComparer.Ordinal)
        {
            "SourceContext",
            "EventId",
            "Scope",
            "MachineName",
            "ProcessId",
            "ThreadId",
            "EnvironmentName",
            "EnvironmentUserName",
            "Application",
            "RequestId",
            "RequestPath",
            "ConnectionId",
            "TransportConnectionId",
            "SpanId",
            "TraceId",
            "ParentId",
            "ActionId",
            "ActionName",
            "EndpointName"
        };

        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            var ownedFields = logEvent.MessageTemplate.Tokens.OfType<PropertyToken>()
                .Select(token => token.PropertyName).ToHashSet(StringComparer.Ordinal);
            bool hasUntrustedAmbientScope = false;
            foreach (string name in logEvent.Properties.Keys.ToArray())
            {
                if (name != "SourceContext" && !ownedFields.Contains(name))
                {
                    if (!KnownRuntimeMetadataProperties.Contains(name))
                        hasUntrustedAmbientScope = true;
                    logEvent.RemovePropertyIfPresent(name);
                }
            }

            if (hasUntrustedAmbientScope)
            {
                // Serilog.Extensions.Logging applies ILogger.BeginScope dictionary entries
                // with update=true before logger-level enrichers run, so an ambient scope key
                // that collides with a message template token has already overwritten the
                // template-supplied value. Fail closed by stripping template properties
                // whenever untrusted ambient scope contamination is detected on the event.
                foreach (string field in ownedFields)
                    logEvent.RemovePropertyIfPresent(field);
            }
        }
    }
}
