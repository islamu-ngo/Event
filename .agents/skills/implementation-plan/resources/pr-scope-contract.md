# Persistent Programme And Pull Request Scope Contract

This contract keeps the maintainer's full request available while contributors
deliver independently mergeable outcomes. Planning and review define the boundaries;
the [executor lifecycle](../../implement-tasks/resources/pr-execution-lifecycle.md)
owns native execution and recovery.

## Ownership And Hierarchy

A programme contains PR scopes; each PR contains phases; each phase contains tasks
and its own verified commit packets. A phase, session, or commit is not a PR.
Assign stable scope IDs such as `PR-FOUNDATION`; descriptive names explain their
outcome. Reordering scopes does not change their IDs.

The complete `dev/active/<programme>/` triad remains canonical in the main checkout:

| Artifact | Programme responsibility |
|---|---|
| `*-plan.md` | Original requested outcomes, shared architecture/invariants, scenarios, PR boundaries and dependency contracts |
| `*-tasks.md` | PR registry, delegation metadata, retained obligations, detailed tasks for undelegated scopes and snapshots for delegated scopes |
| `*-context.md` | Programme resume pointer to the registry and selected ledger, plus compact shared review state |

One selected PR has one live detailed execution owner. Its scoped execution copy
owns that PR's tasks, necessary discoveries and session memory. Mark the canonical
selected checklist **delegated snapshot** with its owner and location; it is not a
second editable live ledger. Explicit in-tree execution uses the canonical selected
section directly, without creating a duplicate copy.

Serialize delegation and reconciliation through the responsible agent. One active
dependent scope per programme is the default; independent programmes may proceed
in parallel. Cooperative ownership is not an atomic lock. Conflicting owners stop
duplicate work and resolve ownership before editing the same scope.

## PR Sizing Default And Anti-Over-Splitting

An implementation plan has **1–2 PR scopes**. That default holds for large and
cross-surface plans too: in this repository almost every change crosses API, BFF
and UI, so "cross-surface" says nothing about where a pull request should end.
Three or more scopes are legitimate when every boundary passes the
[boundary test](#boundary-test); a justified 3+ plan is not a smell and is never
trimmed just to reach two.

1. **1 multi-phase PR (default, Shape S):** one pull request with reviewable
   phases and atomic Conventional Commits. Size alone never forces a split: a
   large but coherent change (many files, controllers or operations) stays
   reviewable through phase commits and commit packets that each build green, and
   reviewers read it commit by commit.
2. **2 PRs (normal ceiling, Shape M):** split once, at the one boundary that
   passes the boundary test.
3. **3+ PRs (when justified):** normal and expected for programmes whose every
   boundary passes the test on its own reason, for example a schema expand/contract migration that must deploy
   before the API contract change, which must merge before an externally blocked
   release step.

### Boundary Test

Every boundary between two PR scopes needs at least one **forcing reason**: a fact
that stops one pull request from carrying both sides safely.

| Forcing reason | What it means |
|---|---|
| External blocker | One side needs unmerged work, an upstream release or an outside decision; bundling would hold the ready side hostage |
| Separate approval or trust gate | One side edits protected paths (release supply chain, CI workflows, `AGENTS.md`, migration authority) that need reviewers or an approval the other side does not |
| Deploy, rollout or soak between them | The later side is safe only after the earlier one is deployed, migrated, backfilled or observed |
| Different rollback story | One revert cannot undo both sides cleanly, for example a schema change and its consumers |
| Real multi-week drift | The branch would stay open for weeks against a moving `develop`, rebase cost would dominate, and the earlier side is usable on its own |
| Already published | The earlier side is already open or merged as its own pull request, and reopening it would discard review |
| Live defect | A security, privacy or data-loss defect on `develop` should land ahead of the rest |

**Preconditions are not reasons.** Every scope must merge green and
independently, ship no unwired code or throwaway shim, rename nothing twice and
deliver standalone value. Those conditions make a split *allowed*; they never make
it *necessary*. A boundary justified only by a precondition, a cleaner review,
smaller diffs, a phase order, the size of the change or "cross-surface" has no
forcing reason, and its two sides merge into one scope.

Each boundary also has a **cost**: one more serial readiness gate and
merge/rebase/reconcile cycle, a baseline refresh, one more Plane item, and
reviewers who see half a contract. Splitting never reduces the total work.

Keep work in one scope when the neighbouring scopes would edit the same files,
controllers, DTOs, tests or generated artifacts, when judging one side's contract
needs the other side, or when the dependency is strictly serial with nothing
external to wait for. Phase order inside one PR already prevents double renames.

`plan.md` §0 records a **PR Count Justification**: one line for a single PR; for
2+ PRs, one row per boundary.

| Boundary | Forcing reason | What breaks if both sides ship as one PR | Consolidation considered |
|---|---|---|---|

The 4-point right-sizing signals in the
[CTO rubric](../../senior-cto-feedback/resources/review-rubric.md#11-sequencing-delivery-safety-and-the-balanced-right-sizing-rule)
decide when a plan needs more *structure* (phases and commit packets); they are not
a PR-count justification. Never split to fit or fill a Plane budget, and never
because sub-steps could compile alone.

**Anti-Over-Splitting Rule:** Never manufacture an extra PR boundary when splitting
would:

- turn phases, small helper layers, single CLI commands, or an isolated project
  with a fast test loop into tiny serial PRs;
- merge unused/dead interfaces, unconsumed ports, or half-wired commands onto
  `develop` waiting for a later PR to wire them;
- create throwaway transitional refactors, temporary test patches, or duplicate
  documentation rewrites solely to bridge an intermediate PR;
- multiply serial merge, worktree, reconciliation, and Plane tracking overhead
  when atomic phase commits inside 1–2 PRs already give clean commit-by-commit
  reviewability; or
- spread one coherent contract change across scopes that rewrite the same
  controllers, DTOs and tests, so no single review sees the whole contract.

## Required Scope Definition

In the canonical plan, group phases under each stable PR ID and state:

- Independently usable outcome and original requirements/scenarios it satisfies.
- Predecessor scopes and the merged contracts it consumes or changes.
- Included phases/tasks, exact owned paths, exclusions and applicable I-VSD IDs.
- Acceptance, required verification, release/docs impact and rollback/recovery.
- Shared architecture, security/privacy boundaries and downstream obligations.

Detail the next candidate enough to execute; retain later required outcomes,
dependencies and acceptance in the same triad with rolling detail. Both extremes
fail readiness: a genuine multi-week mega-PR disguised as one scope when concrete
architectural, risk, or rollout boundaries justify splitting, and an over-split
plan that fragments a 1–2 PR effort into 3+ serial PRs, whether it leaves unwired
code or simply has a boundary without a forcing reason. Do not move requested work
to backlog to meet a sizing threshold.

The tasks registry records these mutable fields for every scope:

| Field | Meaning |
|---|---|
| Scope ID / outcome / prerequisites | Stable identity, readable result and dependency references |
| Delivery | Planned, Ready, Implementing, In review, Merged, Closed unmerged |
| Reconciliation | Pending or current, with review snapshot or final merged evidence identified |
| Cleanup | Not requested, pending or complete, with remaining authorized operations |
| Delegation | Canonical source revision, execution location, branch, owner and live-ledger location |
| PR / blockers / obligations | Actual PR identity and target when known; missing evidence and unmet criteria with owners |

The registry owns these fields. Context points to it; the live ledger's [Restart section](operational-artifacts.md#restart-template) owns current handoff evidence, not the plan design.
Readiness and merge do not imply acceptance, reconciliation, or cleanup.

## Selection And Readiness

Resume an existing Implementing or In review scope, or its pending finalization,
before selecting another. A missing execution location requires recovery, never
automatic recreation. Old checked tasks cannot choose topology or prove delivery.

Otherwise evaluate the earliest Planned candidate with merged and reconciled
required predecessors. Refresh its contracts against the actual merged target.
Mark it Ready only after approval, ownership, independently mergeable acceptance,
exact paths, applicable shared context, verification and commit packets are
complete. Record an unmet readiness condition as a blocker. An approved programme
does not make every future scope immediately executable.

## Scoped Extraction

The execution copy identifies canonical path, source revision, selected scope ID,
owner and delegation state. Copy only:

- The selected PR's phases, tasks, acceptance and exact commit packets.
- Original intent and the shared invariants, architecture decisions, scenarios,
  I-VSD mitigations and escalation boundaries that govern those tasks.
- Merged predecessor contracts, affected downstream interfaces, verification,
  release/documentation requirements and explicit user overrides.
- Current blockers, local environment constraints and recovery/resume pointers.

Do not copy all future task detail or move the canonical directory. Missing a
required shared boundary blocks extraction/readiness. This contract does not
broaden permission to copy secrets or inspect another programme's worktree.

## Two Reconciliation Checkpoints

Before review handoff, compare original intent and acceptance with actual delivery.
Record necessary discovered work, changed contracts/decisions, exact checks and
limits, incomplete criteria and their continuing ownership. Update affected future
dependencies before they can become Ready. Keep original intent distinguishable
from the delivered result.

After merge, repeat that comparison using final reviewed changes and native
merge/target evidence. Approval or Closed unmerged is not delivery. Squash/rebase
merges do not require original-tip ancestry. A merged PR with unmet required
acceptance retains that obligation or an explicitly approved successor scope;
it does not complete the promise by changing a checkbox.

Patch only the delegated canonical sections and justified shared decisions. Check
the source revision and preserve independent future-section edits. Never replace
the whole canonical triad with an execution copy. Reviewers may refine future scope
but must coordinate amendments to an active delegated section with its live owner.

## Completion And Retention

PR completion requires verified merge plus acceptance reconciliation. Cleanup is
separate and needs current user authorization, accounted local work and preserved
ignored information. A clean Git status does not account for ignored files.
Interrupted cleanup resumes only remaining operations.

The canonical programme and shared active Plane file survive intermediate merges.
Retire them only after all retained obligations are satisfied or explicitly removed
by the user, final reconciliation is current, and durable decisions/lessons have
graduated. An executor cannot retire the programme merely by delivering its PR.
Tracking follows [plan-tracking](../../plane-compose/resources/plan-tracking.md);
one item represents each separately merged PR, never each phase or verification.
