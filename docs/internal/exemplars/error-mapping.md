# Exemplar: Error Mapping

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** platform-api
> **Last Verified:** 2026-12-05
> **Source Anchors:** `src/Explore.API/Controllers/AtprotoTransientStoreController.cs`, `src/Explore.API/ExceptionHandling/ValidationExceptionHandler.cs`, `src/Explore.API/ExceptionHandling/GlobalExceptionHandler.cs`

Upholds `INV-FAILURE-001`, `INV-ERROR-001`, `INV-WIRE-001`, `INV-WIRE-003`. Rule:
[`api-controllers.md`](../../../.agents/rules/api-controllers.md).

Two paths produce every error body, and both produce RFC 7807 ProblemDetails with a `code` extension:

1. **Expected command failures** (validation, not found, conflict, forbidden) are declared once per capability with
   `CommandFailurePolicy` and mapped by `Failures.Map(...)`.
2. **Exceptions** propagate to the chained `IExceptionHandler` implementations registered with
   `AddExceptionHandler<T>()`; each handles its own exception type and returns `false` otherwise.

```csharp
// 1. Declared policy: immutable, composable; a variant is the base policy plus one rule.
private static readonly CommandFailurePolicy Failures = CommandFailurePolicy
    .ValidatedBy(new("session", "Invalid session", "The session request is invalid."))
    .AuthenticationRequired(FailureCodes.AuthenticationRequired)
    .NotFound(new("Session not found", "The session does not exist."), FailureCodes.NotFound)
    .Conflict("Conflict", "The session changed since it was read.", FailureCodes.ConcurrencyConflict);

private static readonly CommandFailurePolicy RenameFailures = Failures
    .Conflict("Archived", "Archived sessions cannot be renamed.", EventSessionFailureCodes.Archived); // feature-owned code

return Failures.Map(this, result, () => NoContent());

// 2. Chained handler: one exception family per handler, ProblemDetails out.
internal sealed class SessionCapacityExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not SessionCapacityExceededException)
        {
            return false;
        }

        context.Response.StatusCode = StatusCodes.Status409Conflict;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = { Status = StatusCodes.Status409Conflict, Title = "Session full", Type = ApiProblemTypes.Conflict },
        });
    }
}
```

## Never

| Wrong | Why | Invariant |
|---|---|---|
| `switch (result.FailureCode) { case FailureCode.NotFound: return NotFound(); ... }` | A private mapping per action drifts from every other action | `INV-FAILURE-001` |
| `return BadRequest(response);` | Leaks the internal command envelope as the error body | `INV-WIRE-001`, `INV-ERROR-001` |
| `200 { "success": false }` | Encodes the outcome in the body instead of the status code | `INV-WIRE-003` |
| `try { ... } catch (Exception) { return StatusCode(500, ex.Message); }` | Bypasses the handler chain and leaks details | `INV-ERROR-001` |
