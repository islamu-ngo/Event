---
name: cross-cutting-seams
description: Apply when editing API middleware, hosting, extensions, exception handling, OpenAPI, filters, BFF hosting, or Blazor host extensions and services.
paths:
  - "src/Explore.API/Middleware/**/*.cs"
  - "src/Explore.API/Hosting/**/*.cs"
  - "src/Explore.API/Extensions/**/*.cs"
  - "src/Explore.API/ExceptionHandling/**/*.cs"
  - "src/Explore.API/OpenApi/**/*.cs"
  - "src/Explore.API/Filters/**/*.cs"
  - "src/Explore.API/Program.cs"
  - "src/Event.Web.BffHosting/**/*.cs"
  - "src/Explore.Blazor/Extensions/**/*.cs"
  - "src/Explore.Blazor/Services/**/*.cs"
related_skills: [clean-architecture-rules, auth-patterns, blazor-bff-patterns]
related_docs: [docs/internal/INVARIANTS.md, docs/internal/REQUEST_FLOWS.md, docs/internal/ARCHITECTURE.md, docs/internal/OPERATIONS_REFERENCE.md]
minimum_tests: [Event.Architecture.Tests, Event.API.IntegrationTests, Explore.Blazor.IntegrationTests]
related_intents: [add-get-endpoint, add-write-endpoint, openapi-contract-change]
doc_type: procedure
owner: platform-api
last_verified: 2026-12-04
gates: [EnforcementParityTests, census-check, review]
invariant_ids: [INV-CACHE-001, INV-CONC-001, INV-ERROR-001, INV-OAS-001, INV-ROUTE-002, INV-SEAM-001, INV-SEAM-003, INV-TENANT-001]
---

<!-- GENERATED from .agents/rules/cross-cutting-seams.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Cross-Cutting Seam Rules

A seam change alters every request, so it is reviewed as a `seam` surface class with adversarial invariant review,
whatever the feature tier.

## Applies To
- API middleware, hosting, extensions, exception handling, OpenAPI and filters; BFF hosting; Blazor host extensions and services.

## Rules (Correct / Wrong)

| # | Rule | Correct | Wrong |
|---|---|---|---|
| 1 | Never hard-code an API route (`INV-ROUTE-002`) | Match on endpoint metadata or a generated route constant | `path.StartsWithSegments("/api/events")` in middleware or the BFF |
| 2 | Never overwrite a header another component owns (`INV-CONC-001`) | One owner per header; others read it | A second middleware recomputing `ETag` or `Cache-Control` |
| 3 | Never add a second mechanism for a capability (`INV-SEAM-003`, `INV-OAS-001`) | Extend the existing pipeline, document transformer or error handler | A parallel OpenAPI generator, error mapper or cache layer |
| 4 | Never decide security by string matching without a parity test (`INV-TENANT-001`) | Resolve tenant and identity from typed context, with a contract test | `if (host.Contains("admin"))` gating authorization |
| 5 | Never reorder the pipeline without flow evidence (`INV-SEAM-001`) | Record the affected flows (auth, rate limit, tenant, cache) in the PR | Moving `UseRateLimiter()` before authentication "to fix" a test |
| 6 | Never omit a response-shaping input from a cache key (`INV-CACHE-001`) | Vary by tenant, enabled modules and every query input | A list cache keyed only by path |
| 7 | Never return an error body outside ProblemDetails (`INV-ERROR-001`) | Chain an `IExceptionHandler` | Writing JSON error bodies from middleware |

## Must Read
- [INVARIANTS.md](../../docs/internal/INVARIANTS.md) and [REQUEST_FLOWS.md](../../docs/internal/REQUEST_FLOWS.md)
- Exemplar: [middleware and per-request seams](../../docs/internal/exemplars/middleware.md)
- [Operations reference § API tables](../../docs/internal/OPERATIONS_REFERENCE.md#5-api-reference-tables)

## Verification
- `Event.Architecture.Tests` (Governance category) and the census check (`INV-ROUTE-002` debt stays visible in `DEBT_REGISTER.md`).
- Integration suites for the touched host: `Event.API.IntegrationTests` or `Explore.Blazor.IntegrationTests`.

## Related
- Rules: `api-controllers.md`, `wire-contracts.md`, `blazor-server.md`
