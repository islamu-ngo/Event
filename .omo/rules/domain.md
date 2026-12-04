---
name: domain
description: Apply when editing Explore.Domain entities, value objects, enums, or domain services.
paths:
  - "src/Explore.Domain/**/*.cs"
related_skills: [clean-architecture-rules]
related_docs: [docs/internal/DOMAIN.md, docs/internal/ARCHITECTURE.md, docs/internal/INVARIANTS.md]
minimum_tests: [Event.Domain.UnitTests, Event.Architecture.Tests]
related_intents: [add-ef-migration]
doc_type: procedure
owner: maintainers
last_verified: 2026-12-04
gates: [CleanArchitectureTests]
invariant_ids: [INV-DOMAIN-001, INV-LAYER-003]
---

<!-- GENERATED from .agents/rules/domain.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Domain Rules

## Applies To
- `src/Explore.Domain/**/*.cs`

## Path-Specific Constraints
- **Domain Purity**: Zero dependencies on Infrastructure, Persistence, or Presentation layers. No `using` statements pointing to other layers.
- **Explicit Logic**: All business rules must be explicit. Do not bury logic in auto-properties; use methods for state transitions.
- **Audit Consistency**: Ensure aggregate roots implement the expected auditing and soft-delete interfaces (e.g., `IAuditableEntity`, `ISoftDeletable`).
- **Value Semantics**: Follow the [primary record-selection policy](../../docs/internal/GOVERNANCE.md#primary-record-selection-policy). Only a small, self-contained value may be a `readonly record struct`; use a sealed record class when reference-bearing value semantics fit. EF entities and outbox lifecycle entities remain classes.
- **Published Collections**: A Domain record snapshots caller-owned collections into immutable/read-only storage. Aggregate entities may keep private mutable backing collections behind read-only views; callers never mutate navigation state directly.

## Must Read
- [INVARIANTS.md](../../docs/internal/INVARIANTS.md) (`INV-PERSIST-003`, `INV-LAYER-003`, `INV-DOMAIN-001`, `INV-STYLE-002`, `INV-HAL-002`)
- [docs/internal/DOMAIN.md](../../docs/internal/DOMAIN.md)

## Verification
- Build: `dotnet build --configuration Release --verbosity quiet`
- Tests: `Event.Domain.UnitTests`, `Event.Architecture.Tests`

## Related
- Intents: `add-ef-migration`
- Agents: `architect-agent.md`, `backend-engineer-agent.md`, `quality-verifier-agent.md`
- Rules: `application-layer.md`, `efcore-persistence.md`, `efcore-migrations.md`
