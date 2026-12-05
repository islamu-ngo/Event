# Agentic Workflow Knowledge Ledger

> **Scope:** How implementation plans (`dev/active/<task>/` triads) are owned,
> delegated to execution worktrees, reconciled, and retired across several
> separately merged pull requests.

## Durable Decisions

- A multi-PR plan is one programme with one canonical triad in the main
  checkout. Each pull request scope is delegated to one execution location at
  a time, and that copy is the scope's one live detailed ledger. See
  [the ADR](../../../docs/internal/adr/ADR-multi-pr-agentic-workflow.md).
- Delivery, reconciliation, and cleanup are separate facts in the PR
  registry. Plane mirrors delivery and acceptance only; the plan's active
  tracking file is folded only after the final programme reconciliation. See
  [plan-tracking](../../../.agents/skills/plane-compose/resources/plan-tracking.md).

## [2026-11-14 Europe/Brussels] — Ignored plan files do not survive merge or worktree removal

**Context:** Designing the multi-PR workflow (`create-agent-context-skill`)
after large programmes had been executed by moving the whole triad into one
long-lived worktree.

**Symptom / Observation:** `dev/active/` is gitignored. Merging the branch
carries only tracked files, so discoveries, added tasks, and unmet obligations
recorded in the worktree's triad never reach `develop`. A clean `git status`
in that worktree does not show them, because ignored files are not listed.
Removing the worktree after merge can therefore delete the only record of work
that later pull requests still need.

**Root Cause:** The plan's lifetime was tied to one branch and one worktree,
while its real lifetime is the whole programme. Nothing required the execution
copy to be reconciled back to a persistent home before cleanup.

**Resolution:** Keep the canonical triad in the main checkout for the
programme's whole life. Reconcile the delegated scope's section into it before
review handoff and again after merge. Allow cleanup only with the user's
current instruction, actual merge evidence (squash and rebase merges count),
and evidence that uncommitted and ignored execution information has been
preserved. Check ignored files explicitly, for example with
`git status --short --ignored -- dev/active/`, instead of trusting a clean
status.

**Why This Matters for Future Work:** "Merged" and "safe to delete" are
different facts. Before removing any worktree that held plan files, prove
where its ignored knowledge now lives; a passing merge says nothing about it.

**References:**
- `docs/internal/adr/ADR-multi-pr-agentic-workflow.md`
- `.agents/skills/implement-tasks/resources/pr-execution-lifecycle.md`
- `.agents/skills/implementation-plan/resources/pr-scope-contract.md`
- `.gitignore` (`dev/active/` entry)

**Promotion Consideration:**
- [ ] Candidate for `docs/QUICK_REFERENCE.md` (new non-inferable rule)
- [ ] Candidate for new `.claude/rules/*.md` entry
- [x] Candidate for skill update: `implement-tasks` (PR execution lifecycle)
- [x] Candidate for ADR / `MAJOR_DECISIONS.md` (recorded in the multi-PR workflow ADR)
- [ ] Stays in journal only (one-off debugging lesson)

## [2026-12-05 Europe/Brussels] — Split preconditions were read as split reasons

**Context:** The `api-improvement` programme (pre-release API contract overhaul)
was planned and CTO-reviewed as five serial pull requests: OpenAPI foundation,
routes, HTTP core, envelopes/DX, release. The maintainer judged it excessive
after the first PR (#99) was already open.

**Symptom / Observation:** The plan's "4-Point PR Right-Sizing Justification"
listed zero double-churn, independent review boundaries, standalone shipping
value and zero unwired code. Every reason held, yet three of the scopes rewrote
the same controllers, DTOs, integration tests and generated client. That would
have meant four serial readiness gates and rebase cycles, six Plane items, and
reviewers each seeing a third of one contract, with no reduction in total work.

**Root Cause:** The sizing rule allowed 3+ PRs for "multi-week **or
cross-surface**" programmes, and almost every change in this repository crosses
API, BFF and UI. The listed reasons were conditions every split must meet, not
reasons a split is needed. Nothing asked for a boundary-by-boundary reason or
counted a boundary's cost.

**Resolution:** The [boundary test](../../../.agents/skills/implementation-plan/resources/pr-scope-contract.md#boundary-test)
requires a forcing reason per boundary (external blocker, separate approval or
trust gate, deploy/soak, rollback story, real multi-week drift, already
published, live defect). It names preconditions, review convenience, size and
"cross-surface" as non-reasons, and it records a per-boundary PR Count
Justification in `plan.md` §0. The CTO rubric audits that table, and the
4-point check now decides structure (phases, commit packets), not PR count. The
programme was consolidated to three PRs: the published foundation (#99), one
API-contract PR (phases 4–12), and a release PR blocked on unmerged upstream
`EVENT-6898` and protected supply-chain paths.

**Why This Matters for Future Work:** Ask "what stops one pull request from
carrying both sides?" for each boundary, not "can these sides merge
separately?". The second question is almost always yes, so it cannot justify a
split. Justified 3+ plans remain normal; only boundaries without a forcing
reason are merged.

**References:**
- `.agents/skills/implementation-plan/resources/pr-scope-contract.md` § Boundary Test
- `.agents/skills/senior-cto-feedback/resources/review-rubric.md` § 11
- `docs/internal/adr/ADR-multi-pr-agentic-workflow.md` (2026-12-05 amendment)

**Promotion Consideration:**
- [x] Candidate for skill update: `implementation-plan`, `senior-cto-feedback`
- [x] Candidate for ADR / `MAJOR_DECISIONS.md` (amendment to the multi-PR workflow ADR)
- [ ] Stays in journal only

## [2026-12-05 Europe/Brussels] — Governance that describes instead of requiring drifts silently

**Context:** Two XL refactor programmes (`api-improvement`,
`named-argument-readability-refactor`) found 61 scaffolded route controllers,
116 internal-envelope controllers and three defects published as "critical
rules", despite 16 path rules, 43 skills and ~115 architecture-test files.
`agentic-context-hardening` (EVENT-6899) rebuilt the governance surface.

**Symptom / Observation:** Four failure modes recurred:
- **Descriptive drift:** the Quick Reference stated weak ETags, silently ignored
  filters and `bool` deletes as rules because it described current code.
- **Orphan gates:** `ISLAMU.AgentWorkflow` validated intents and commit paths,
  but no workflow invoked it; every primary CI build also passed
  `-p:RunAnalyzers=false`, so `.editorconfig` error rules were unreachable.
- **Prose-only rules:** positional "Rule #N" citations differed between
  `AGENTS.md` and the Quick Reference and named no failing gate.
- **Self-authorizing baselines:** a naive allowlist can be raised in the same
  change that adds the violation it exempts.

**Root Cause:** Rules lived as prose with no identity, owner or gate, and gates
lived wherever someone put them, including places nothing executed.

**Resolution:** Every rule is an `INV-*` registry entry with an owner, status and
resolvable gate (`InvariantRegistryTests`); every gate runs unconditionally and
fail-closed in the required workflow (`EnforcementParityTests`, including
analyzer families and `.editorconfig` reachability); debt is a census-measured,
per-file, shrink-only ratchet compared against the allowlist **at the merge
base**, with `current_issue` and `approved_exception` entry kinds and expiry;
generated views and rule twins are byte-checked. A dedicated governance CLI was
tried and removed: checks belong in `Event.Architecture.Tests`, which the
required build already runs; only the census, which must read git history and
rewrite allowlists, stays a CLI (`Explore.AssuranceAudit --census`).

**Why This Matters for Future Work:** "A rule exists" and "a rule is enforced"
are different facts. Before relying on a rule, find its id in `INVARIANTS.md`
and its gate in the required workflow; when a gate is skipped by a lane
condition or tolerated by `continue-on-error`, GitHub reports success and the
rule is prose again. Measure source shapes with syntax, not text search: grep
reported 109 `FailureCode` files where the census found 54 real ones.

**References:**
- `docs/internal/adr/ADR-enforcement-parity.md`
- `docs/internal/adr/ADR-invariant-registry.md`
- `docs/internal/adr/ADR-documentation-types.md`
- `docs/internal/AGENTIC_CONTEXT_ENGINEERING.md` § 1A

**Promotion Consideration:**
- [x] Candidate for ADR / `MAJOR_DECISIONS.md` (recorded in the three ADRs above)
- [x] Candidate for skill update: `surface-audit`, `invariant-authoring`, `gate-parity`
- [ ] Stays in journal only
