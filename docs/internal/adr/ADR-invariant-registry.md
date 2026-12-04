# Invariant registry: stable identities with resolvable gates

> **Audience:** Contributors | Maintainers | AI agents
> **Status:** Accepted
> **Owner:** maintainers
> **Last Verified:** 2026-12-04
> **Source Anchors:** `.agents/contract/invariants.json`, `schemas/invariants.schema.json`, `eng/tools/Explore.AssuranceAudit/Governance/InvariantRegistry.cs`, `eng/tools/Explore.AssuranceAudit/Governance/InvariantRenderer.cs`, `eng/tools/render-governance.cs`, `tests/Event.Architecture.Tests/InvariantRegistryTests.cs`, `docs/internal/INVARIANTS.md`

## Context

Governance rules lived as numbered prose in two documents whose numbers disagreed: `AGENTS.md` rule 18 was Quick
Reference rule 37, rule 19 was 38, and so on. A citation such as "Rule #18" was ambiguous by construction. No rule
declared what failed when it was broken, so a reader could not tell an enforced constraint from an aspiration, and
three known defects (weak ETags, silently ignored filters, `bool` deletes) were published as rules.

## Decision

1. **One registry, JSON, generated view.** `.agents/contract/invariants.json` is the single source of normative
   rules, validated against `schemas/invariants.schema.json`. `docs/internal/INVARIANTS.md` is rendered from it and
   CI fails when the committed view differs from the rendered bytes. JSON was chosen over YAML because every
   consumer (`Event.Architecture.Tests`, `Explore.AssuranceAudit`, review tooling) already has `System.Text.Json`;
   YAML would add a package to the architecture-test project for no expressive gain.
2. **Stable ids.** Ids match `^INV-[A-Z]+-[0-9]{3}$`, are cited everywhere (documents, rules, skills, plans and the
   optional `Inv-Refs:` commit trailer) and are never reused. Positional rule numbers are retired outright; there is
   no dual numbering.
3. **Status semantics.** `enforced` requires a gate; `ratcheted` requires a gate and a per-file allowlist; `planned`
   requires a `target` naming who delivers the gate (`programme:`, `phase:` or `backlog:`); `exception` additionally
   requires a recorded `deferral`. An entry is marked `enforced` only after reading the gate and confirming it fails
   for the stated property; a test that merely looks related stays a `planned` target.
4. **Gate kinds and resolution.**

   | Kind | Reference | Resolved by |
   |---|---|---|
   | `architecture_test` | `TypeName/MethodName` | Reflection in `InvariantRegistryTests` |
   | `ci_step`, `lint` | gate id | `ci-gates.json`, whose required-workflow wiring `EnforcementParityTests` proves |
   | `analyzer` | diagnostic id | `.editorconfig` reachability in `EnforcementParityTests` |
   | `external_test` | project + `TypeName/MethodName` + gate id | project existence plus the CI gate that runs it |

5. **Checks are architecture tests; generation is one script.** Registry validation, gate resolution, context
   validation and view freshness are `Event.Architecture.Tests` tests in the `Governance` category, which the
   required build already runs. The governance model (registry parser, renderers, context validator, census and
   ratchet) lives in `eng/tools/Explore.AssuranceAudit/Governance/`, which the architecture tests already reference.
   `eng/tools/render-governance.cs` writes the views through the same `GovernanceViews.RenderAll` path the tests
   compare against; rendering is deterministic (ordinal sort, invariant culture, UTF-8 without BOM, LF, no
   timestamps). The census is the only CLI (`Explore.AssuranceAudit -- <root> --census`), because it reads
   allowlists at the merge base through git and rewrites them. A dedicated governance tool
   (`ISLAMU.AgentWorkflow`) was tried and removed: its checks duplicated what architecture tests do natively, and
   its commit guard ran only when someone remembered to call it.

6. **A short constitution cites ids; procedures live in skills.** `AGENTS.md` keeps only prohibitions (each citing
   its ids), the authority order, verification commands and the work loop, within a 150-line budget. Procedures it
   used to carry moved without deletion: reporting requirements to `implement-tasks` § Reporting, operational
   tables and harness detail to `docs/internal/OPERATIONS_REFERENCE.md`, readability guidance to the
   `conventional-commit` reader-first resource. `eng/enforcement/retired-rule-map.json` maps every former AGENTS and
   Quick Reference rule number to its ids (with tombstones for the three defect-rules), and
   `InvariantRegistryTests` fails when a mapping is dropped or an invariant is reachable from neither the
   constitution, a path rule, nor a recorded deferral.
7. **Authority order:** registry → intent → path rule → skill → reference. The Quick Reference becomes an index;
   it no longer ranks above path rules.

## Consequences

- A rule without an id, owner and status cannot be added without failing validation; a gate that does not exist
  cannot be cited as `enforced`.
- The registry records provenance (`sources`: `AGENTS#N`, `QR#N` or `NEW`), so the retirement of positional numbers
  stays auditable.
- Contributors edit JSON and regenerate the view; a hand edit to `INVARIANTS.md` is a CI failure with the
  regeneration command in the message.

## Rejected alternatives

| Alternative | Why rejected |
|---|---|
| Keep numbered prose and add emphasis | Numbers already diverged; emphasis does not make a rule executable |
| YAML registry | Adds a dependency to the architecture-test project; invites hand-formatting drift |
| Markdown table as the source | Not machine-validatable; the failure mode is hand-maintained prose |
| A second governance tool | Duplicates ownership of agent-contract validation |

## Related

- [Enforcement parity](ADR-enforcement-parity.md)
