# Exemplars

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** maintainers
> **Last Verified:** 2026-12-05
> **Source Anchors:** `.agents/rules/api-controllers.md`, `.agents/rules/cross-cutting-seams.md`, `.agents/rules/wire-contracts.md`, `.agents/contract/invariants.json`

Agents and people copy the nearest example, so this folder holds the correct shape for the surfaces that drifted.
Each exemplar is short, complete, and names the invariants it upholds and the gate that enforces them. Copy the shape,
not the names.

| When you are adding... | Copy | Governing rule | Enforced by |
|---|---|---|---|
| A controller action | [controller.md](controller.md) | [`api-controllers.md`](../../../.agents/rules/api-controllers.md) | `ApiCompiledBoundaryTests`, `ApiContractArchitectureTests`, census (`INV-ROUTE-001`, `INV-WIRE-001`, `INV-FAILURE-001`, `INV-LIMIT-001`) |
| Middleware or another per-request seam | [middleware.md](middleware.md) | [`cross-cutting-seams.md`](../../../.agents/rules/cross-cutting-seams.md) | review under the `seam` surface class (`INV-SEAM-001`, `INV-SEAM-003`, `INV-ROUTE-002`) |
| A request or response shape | [wire-dto.md](wire-dto.md) | [`wire-contracts.md`](../../../.agents/rules/wire-contracts.md) | `GeneratedClientRecordArchitectureTests`, census (`INV-WIRE-001`, `INV-READ-002`) |
| Query-string filters or paging | [query-params.md](query-params.md) | [`wire-contracts.md`](../../../.agents/rules/wire-contracts.md) | census (`INV-QUERY-001`); contract tests (`INV-FILTER-001`) |
| Mapping a command failure to HTTP | [error-mapping.md](error-mapping.md) | [`api-controllers.md`](../../../.agents/rules/api-controllers.md) | `ApiContractArchitectureTests`, census (`INV-FAILURE-001`, `INV-ERROR-001`) |
| A governance or architecture gate | [architecture-test.md](architecture-test.md) | [`governance-gates.md`](../../../.agents/rules/governance-gates.md) | `InvariantRegistryTests`, `EnforcementParityTests` (`INV-GOV-002`, `INV-GOV-003`) |

Exemplars are documentation, not compiled code: when a referenced type is renamed, update the exemplar in the same
change. Rules link here instead of pasting code.
