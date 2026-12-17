---
doc_type: reference
owner: maintainers
source_of_truth: .agents/contract/invariants.json
last_verified: 2026-12-17
---

# Quick Reference

An index, not a rulebook. It holds no rule of its own; every rule has one home.

Start at [AGENTS.md](../../AGENTS.md#work) → [intent and four authorization examples](../../.agents/contract/README.md#one-denial-four-tasks)
→ [capability compass](DEVELOPER_GUIDE.md#4-codebase-navigation-compass) → relevant provider detail
→ [decision history](adr/). Resuming work? [Find the live owner](../../.agents/skills/implement-tasks/resources/pr-execution-lifecycle.md#selection-and-topology),
then [recover any pending check](../../.agents/skills/implement-tasks/resources/pr-execution-lifecycle.md#recover-a-pending-action).

| Question | Go to |
|---|---|
| What must never happen? | [INVARIANTS.md](INVARIANTS.md) — every rule as a stable `INV-*` id with owner, status and gate (generated) |
| How do I verify, and what are the operational defaults? | [OPERATIONS_REFERENCE.md](OPERATIONS_REFERENCE.md) — verification rings, commands, profiles, tenancy, rate-limit, cache and timeout tables |
| What is still wrong, and who removes it? | [DEBT_REGISTER.md](DEBT_REGISTER.md) — ratcheted debt, temporaries and retired defect-rules (generated) |
| Is debt shrinking? | [DRIFT_TREND.md](DRIFT_TREND.md) (generated) |
| What does a correct controller, middleware, wire DTO or test look like? | [exemplars/](exemplars/README.md) |
| Which change class am I making? | [`.agents/contract/intents.yaml`](../../.agents/contract/intents.yaml) |
| Which rules apply to the file I am editing? | [`.agents/rules/`](../../.agents/rules/README.md) |
| How do I plan, execute, review and commit? | [`.agents/skills/`](../../.agents/skills/) |
| Conventions and record policy | [GOVERNANCE.md](GOVERNANCE.md) |
| Boundary, engineering default or workflow preference? | [Decision framework](GOVERNANCE.md#decision-framework) |
| Project roles and targeted test commands | [`PROJECTS.md`](../../PROJECTS.md) |

## Most-cited invariants

| Area | Invariants |
|---|---|
| Layering | `INV-LAYER-001` entities from repositories · `INV-LAYER-002` instantiated validators · `INV-LAYER-003` id types · `INV-LAYER-004` Blazor isolation |
| Wire contracts | `INV-WIRE-001` no envelope or bool delete · `INV-WIRE-002` lookup DTO shape · `INV-ERROR-001` ProblemDetails · `INV-FAILURE-001` failure policies |
| Routes and seams | `INV-ROUTE-001` explicit templates · `INV-ROUTE-002` no route literals · `INV-SEAM-001` middleware order · `INV-SEAM-003` one mechanism |
| Security and data | `INV-AUTH-001` writes authorized · `INV-AUTH-002` one identity path · `INV-TENANT-001` tenant isolation · `INV-SECRET-001` secret authorities |
| UI | `INV-HAL-001` affordances gate on `_links` |
| Governance | `INV-GOV-002` id, owner and gate · `INV-GOV-005` shrink-only ratchets · `INV-GOV-006` generated artifacts |

## Retired numbering

The former 39 numbered Quick Reference rules and 21 `AGENTS.md` critical rules are retired. Their mapping to
invariant ids is in [`eng/enforcement/retired-rule-map.json`](../../eng/enforcement/retired-rule-map.json). Former
rules 11, 18 and 19 described defects (`bool` deletes, silently dropped filters, weak ETags); they are tombstoned in
the debt register and replaced by `INV-WIRE-001`, `INV-FILTER-001` and `INV-CONC-001`.
