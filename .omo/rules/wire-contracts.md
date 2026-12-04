---
name: wire-contracts
description: Apply when editing wire contract types, application DTOs, published schemas, or generated API clients.
paths:
  - "src/Event.Wire.Contracts/**/*.cs"
  - "src/Explore.Application/DTOs/**/*.cs"
  - "schemas/**"
  - "src/Explore.Blazor.Client/Clients/**"
  - "src/Explore.Blazor.Client/nswag.json"
related_skills: [cqrs-guidelines, clean-architecture-rules]
related_docs: [docs/internal/INVARIANTS.md, docs/internal/RECORD_CONTRACTS.md, docs/internal/API.md, docs/internal/API_CONTRACT_INVENTORY.md]
minimum_tests: [Event.Wire.Contracts.UnitTests, Explore.GeneratedContracts.Tests, Event.Architecture.Tests]
related_intents: [openapi-contract-change, add-get-endpoint, add-write-endpoint]
doc_type: procedure
owner: platform-api
last_verified: 2026-12-04
gates: [ApiContractArchitectureTests, GeneratedClientRecordArchitectureTests, census-check]
invariant_ids: [INV-ERROR-001, INV-FILTER-001, INV-HAL-002, INV-OAS-001, INV-WIRE-001, INV-WIRE-002, INV-WIRE-003]
---

<!-- GENERATED from .agents/rules/wire-contracts.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Wire Contract Rules

A wire shape is permanent once published: it mints an operation id, an SDK method, a HAL relation and a support
entry. Wire changes are the `wire` surface class and get adversarial invariant review.

## Applies To
- Wire contract types, application DTOs, `schemas/**`, generated clients and their NSwag configuration.

## Rules (Correct / Wrong)

| # | Rule | Correct | Wrong |
|---|---|---|---|
| 1 | Never put an internal envelope, bare `bool` or bare array on the wire (`INV-WIRE-001`) | A named resource or a `204 No Content` | `BaseCommandResponse<Guid>` in a 200 body; `true` as a delete result |
| 2 | Never encode an outcome in a body flag instead of a status code (`INV-WIRE-003`, `INV-ERROR-001`) | `201` with `Location`, `409` ProblemDetails | `200 { "success": false }` |
| 3 | Never declare a required header without contract-test parity (`INV-WIRE-003`) | Status code and header declared once, asserted by a contract test | An `ETag` emitted by middleware but absent from the contract |
| 4 | Never introduce a second casing or pagination grammar (`INV-WIRE-002`, `INV-FILTER-001`) | camelCase; the existing cursor or page grammar; rejected unknown filters | PascalCase query names; a new `skip/take` beside `page/pageSize` |
| 5 | Never hand-edit or partially regenerate generated contracts (`INV-OAS-001`) | Regenerate the OpenAPI document and the client in the same change | Editing `*.g.cs` or committing a schema without its client |
| 6 | Never expose persisted enum wrappers in lookups (`INV-WIRE-002`) | `*Id`, `*Code`, `*Name` | The entity enum wrapper type |
| 7 | Never drop HAL as the default representation (`INV-HAL-002`) | `application/hal+json` default; honor `Prefer: return=minimal` | A JSON-only response for a HAL resource |

## Must Read
- [INVARIANTS.md](../../docs/internal/INVARIANTS.md), [RECORD_CONTRACTS.md](../../docs/internal/RECORD_CONTRACTS.md)
- Exemplars: [wire DTO](../../docs/internal/exemplars/wire-dto.md), [query parameters](../../docs/internal/exemplars/query-params.md)
- [API_CONTRACT_INVENTORY.md](../../docs/internal/API_CONTRACT_INVENTORY.md) before adding any operation or DTO

## Verification
- `Event.Wire.Contracts.UnitTests`, `Explore.GeneratedContracts.Tests`, `Event.Architecture.Tests`.
- Regenerate the client: `dotnet msbuild src/Explore.Blazor.Client/Explore.Blazor.Client.csproj -target:GenerateApiClient -property:Configuration=Release`.

## Related
- Rules: `api-controllers.md`, `cross-cutting-seams.md`, `api-hateoas.md`
