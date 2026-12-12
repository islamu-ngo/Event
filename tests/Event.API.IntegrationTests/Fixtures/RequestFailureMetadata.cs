using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Event.Api.IntegrationTests.Fixtures;

internal sealed class RequestFailureMetadata : IExceptionHandler
{
    private string metadata = "No request exception metadata was observed.";
    internal Exception? Failure { get; private set; }

    internal string Metadata => Volatile.Read(ref metadata);

    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        Failure = exception;
        Exception root = exception.GetBaseException();
        string description = Describe(exception);
        if (!ReferenceEquals(root, exception)) description += "; root=" + Describe(root);
        Volatile.Write(ref metadata, description);
        return ValueTask.FromResult(false);
    }

    private static string Describe(Exception exception)
    {
        var methods = new StackTrace(exception).GetFrames().Take(8)
            .Select(frame => frame.GetMethod())
            .Where(method => method is not null)
            .Select(method => method!.DeclaringType?.FullName + "." + method.Name);
        return exception.GetType().FullName + ": " + string.Join(" -> ", methods);
    }
}
