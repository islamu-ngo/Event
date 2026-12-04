# Exemplar: Middleware and Other Per-Request Seams

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** platform-api
> **Last Verified:** 2026-12-05
> **Source Anchors:** `src/Explore.API/Middleware/CorrelationIdMiddleware.cs`, `src/Explore.API/Middleware/ETagMiddleware.cs`, `docs/internal/REQUEST_FLOWS.md`

Upholds `INV-ROUTE-002`, `INV-SEAM-001`, `INV-SEAM-003`, `INV-CONC-001`, `INV-ERROR-001`. Rule:
[`cross-cutting-seams.md`](../../../.agents/rules/cross-cutting-seams.md).

Before writing middleware, confirm no existing middleware, filter, endpoint filter, OpenAPI transformer or exception
handler already owns the capability (`INV-SEAM-003`). Extend that one.

```csharp
namespace Explore.API.Middleware;

/// <summary>
/// Marks responses of endpoints that opt in through metadata. Owns exactly one header; selects endpoints by metadata,
/// never by path.
/// </summary>
public sealed class ResourceRevisionMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Resource-Revision";

    public async Task InvokeAsync(HttpContext context)
    {
        // Select by endpoint metadata (INV-ROUTE-002), never: context.Request.Path.StartsWithSegments("/api/events").
        RevisionedResourceAttribute? marker = context.GetEndpoint()?.Metadata.GetMetadata<RevisionedResourceAttribute>();
        if (marker is null)
        {
            await next(context);
            return;
        }

        context.Response.OnStarting(() =>
        {
            // Own one header; never overwrite ETag, Cache-Control or another component's header (INV-CONC-001).
            if (context.Items.TryGetValue(RevisionedResourceAttribute.ItemKey, out object? revision) && revision is long value)
            {
                context.Response.Headers[HeaderName] = value.ToString(CultureInfo.InvariantCulture);
            }

            return Task.CompletedTask;
        });

        await next(context);   // failures propagate to the chained IExceptionHandler (INV-ERROR-001)
    }
}

public static class ResourceRevisionMiddlewareExtensions
{
    public static IApplicationBuilder UseResourceRevision(this IApplicationBuilder app) =>
        app.UseMiddleware<ResourceRevisionMiddleware>();
}
```

## Pipeline placement

Register it in the single pipeline composition, after routing (endpoint metadata exists) and after authentication and
tenant resolution (the revision belongs to an authorized, tenant-scoped resource). Record the flow evidence in the PR
(`INV-SEAM-001`):

| Flow | Before | After | Evidence |
|---|---|---|---|
| Anonymous read of an opted-in endpoint | no header | header present | integration test name |
| Rate-limited request (429) | unchanged | unchanged, header absent | integration test name |
| Failure (ProblemDetails) | unchanged | header absent | integration test name |

## Never

- Write a JSON error body from middleware; throw and let an `IExceptionHandler` produce ProblemDetails.
- Read tenant or identity from headers or strings; use the resolved tenant context and principal.
- Add a parallel cache, ETag or OpenAPI mechanism beside the existing one.
