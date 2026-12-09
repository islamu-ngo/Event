using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Explore.ServiceDefaults.Diagnostics;

/// <summary>
/// Keeps inherited Microsoft logging scopes outside host loggers so a scope key cannot replace
/// the arguments a native log event binds before a diagnostic enricher runs.
/// </summary>
public static class LoggingScopeBoundary
{
    /// <summary>
    /// Decorates the host's registered <see cref="ILoggerFactory"/> so every logger it creates
    /// ignores <see cref="ILogger.BeginScope{TState}(TState)"/>. A Serilog host replaces Microsoft's
    /// logger factory, so <see cref="LoggerFilterOptions.CaptureScopes"/> cannot enforce this boundary;
    /// the decorator wraps the actual registration and retains Serilog's providers and lifetime.
    /// </summary>
    /// <remarks>Call after the logging provider has registered its factory (for example after <c>UseSerilog</c>).</remarks>
    public static IServiceCollection IgnoreLoggingScopes(this IServiceCollection services)
    {
        var registration = services.Last(service => service.ServiceType == typeof(ILoggerFactory));
        var createFactory = registration.ImplementationFactory
            ?? throw new InvalidOperationException("The host must register its logger factory through a factory.");
        services.Remove(registration);
        return services.AddSingleton<ILoggerFactory>(provider =>
            ((ILoggerFactory)createFactory(provider)).IgnoreScopes());
    }

    /// <summary>Wraps <paramref name="factory"/> so every logger it creates ignores <see cref="ILogger.BeginScope{TState}(TState)"/>.</summary>
    public static ILoggerFactory IgnoreScopes(this ILoggerFactory factory) => new ScopeIgnoringLoggerFactory(factory);

    private sealed class ScopeIgnoringLoggerFactory(ILoggerFactory inner) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) =>
            new ScopeIgnoringLogger(inner.CreateLogger(categoryName));

        public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

        public void Dispose() => inner.Dispose();
    }

    private sealed class ScopeIgnoringLogger(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
