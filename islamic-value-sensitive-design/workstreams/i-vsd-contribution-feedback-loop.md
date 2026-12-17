# I-VSD: trustworthy feedback for contributors and communities

Last Updated: 2026-12-17 Europe/Brussels

## Review Metadata

- Mode: planning
- Subject: reducing contribution friction without transferring risk to communities
- Workstream: contribution-feedback-loop
- Report kind: workstream provider-responsibility review
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-17
- Reviewed input: contribution-feedback-loop r4, develop `f18a6b9246af76962ee2f382dbfd8fc906d75b86` plus December 16 restoration handoff and December 17 maintainer decision (E8–E10)
- Supersedes: contribution-feedback-loop r1/E7 for programme mapping only; the restoration-specific evidence remains separate

## Executive Summary

A five-second result that hides an untested permission boundary is worse than a slow, honest answer.
Make the smallest correct test easy to run, distinguish it from permission to release and show what
remains unproved. A volunteer should be able to resume without revealing personal data, guessing
whether another worker is running or inheriting a previous agent's authority. Faster feedback should
leave more time for organizers' needs, not create a staff-ranking system or another release queue.

The merged programme now owns completion of the paused restoration. An organizer should not have
to trust a passing badge that omitted the database tests, and a maintainer recovering work should
not accidentally publish private archives or inherit permission to expand a database role.
Keep recovery, the two permission decisions, publication and merge separately accountable.
Alignment means the plan assigns these duties, not that the candidate has met them.

This assessment concerns provider choices in the repository and its tooling. It does not authorize
an implementation, attest to runtime safety or establish productivity gains.

Development PRs do not require all-green CI for handoff. The maintainer owns the merge decision.
Truthfulness means reporting the results as observed, not requiring a green status before the
maintainer sees the work. A merge neither certifies a failed test nor constitutes a release.

## Scope

Contributor guidance, agent memory boundaries, verification and evidence, CI decisions, real
database/host fixtures, organizer publication and API-key issuance. Includes self-hosters using
SQLite and operators of multi-tenant PostgreSQL deployments. The remaining restoration includes
production provisioning, host isolation and activation of existing integration checks. No new hosted telemetry or public
product policy is needed.

## Claim Boundary

The analysis applies Sunni ethical principles to design responsibilities. It is not a fatwa,
certification, legal opinion, audit of a person's conduct or finding about actual harm. Evidence
is documentary and source-level; past run descriptions are not a fresh operational trial.

## Findings

### IVSD-F001 — A passing label can give an operator false assurance

Open · high · engineering risk · truthfulness (ṣidq) and entrusted responsibility (amānah) · operations.
The required caller can omit integration work, and a dry benchmark can fail before measurement.
An organizer depends on a committed, readable event, not a successful build. Maintainers control
what gets selected, counted and displayed. E1–E3 show the distinction; they do not prove an
incorrect release occurred. **IVSD-M001:** build owners separate requested, observed and accepted
work; require current inputs, complete named results and visible omissions. Test interruption and
missing-results cases. A request to waive an integrity check goes to the maintainer, never the runner.

### IVSD-F002 — Diagnostic detail can become a second disclosure channel

Open · high · privacy risk · protection of confidences and prevention of harm · data and support.
A failed key-issuance request may be the only time a credential appears. Copying its body, an
exception message or a command environment into a receipt makes private data survive the test and
possibly the checkout. E3–E4 show distinct reporting paths, not a confirmed disclosure.
**IVSD-M002:** test and security owners allow only bounded, typed diagnostic fields; keep raw
evidence private, short-lived and out of shared summaries. Prove with synthetic markers in every
sink and on failure paths. Stop publication on any hit. New export, retention or linkage needs
privacy review and an explicit purpose before collection.

### IVSD-F003 — Faster setup must not lend one tenant another tenant's authority

Open · critical · isolation and integrity risk · justice (ʿadl) and amānah · architecture and self-hosting.
A reused host may carry a previous identity or persisted mode. A missing read privilege can be
mistaken for a reason to grant access to unrelated notifications. E2, E4 and E5 establish the
competing contracts. A lost acknowledgement also leaves a real possibility that the write committed.
**IVSD-M003:** persistence and identity owners retain production provisioning, prove effective
identity, reset isolation, denial with no side effects, one disclosure, exact recovery and cross-tenant
refusal under real roles. Require independent security review before changing any authority scope.
If equivalent protection cannot be proven, retain the safeguard and report the unmet objective.

### IVSD-F004 — Stale instructions can silence current human judgment

Open · high · automation risk · consultation (shūrā) and accountability · governance.
When an expired assignment is treated as current permission, an agent can repeat a failed operation
or overwrite another person's evidence. Conversely, a historical hold can block useful work. E1 and E6
show the recovery burden. **IVSD-M004:** workflow maintainers bind temporary constraints to a named
owner, source and end event; expire their effect, not the evidence. Reconcile live ownership before
acting. Test an interrupted handoff with one live and one expired constraint. Conflicting authority
requires the current owner; silence, memory and elapsed time are never approval.

### IVSD-F005 — Efficiency measures can displace useful work or penalize people

Open · medium · incentive risk · excellence (iḥsān), justice and avoidance of waste · strategy and evaluation.
Counting files or time in isolation rewards smaller-looking diffs and excludes contributors with slower
machines. E1 and E6 provide proposed indicators, not a representative sample. **IVSD-M005:** the
product steward pairs anonymous aggregate observations with actual feature delivery, constrained-host
results and opt-in handoff feedback. No rankings, keystroke tracking or merge thresholds for these
metrics. Review after a real feature cycle; renewed surveillance or indefinite diversion of product
capacity requires an explicit human decision.

### IVSD-F006 — A recovered candidate can carry stale evidence and ungranted authority

Open · high · operational and access-control design risk · amānah and justice · governance,
security and deployment. Users and volunteer operators rely on the same privacy boundaries
surviving a handoff. The saved branch omits local work, and the private archives can include
settings and old binaries. Neither past test results nor the ability to reconstruct that tree
authorizes a new permission. Treating a refused revocation query as a successful concurrency
test would hide whether withdrawn access still works. E8–E9 are documentary and inventory
evidence, not a reconstruction or a live authority test.

**IVSD-M006:** the restoration owner verifies custody and exact recovery before editing, isolates
private material and reconciles every changed protection against the merged target. Security
owners require separate explicit decisions on grant attribution and the disposable revoker;
prove denial, contention and actual mutation with real roles. Release owners retain every
selected cohort, measure each budget and verify the actual merged result before retirement.
If an exposure is confirmed, stop ordinary delivery and escalate it first. Do not equate
speed or a green badge with evidence that the underlying protections survived.

## Recommendations

Keep local verification usable offline for pure tests. Do not exchange a queue of commands for a
persistent autonomous scheduler. Reject unrestricted logs, ambient identity reuse, weaker database
roles for tests, automatic replay after ambiguous failures and compulsory individual scorecards.
These shortcuts reduce apparent cost by shifting uncertainty or harm onto operators, tenants or
contributors. Preserve justified native checks where an ordinary query cannot establish the same fact.

## Stakeholders

Organizers and participants need correct publication and confidentiality. Tenant administrators need
consistent refusals. Self-hosters need trustworthy assurance on modest machines. Contributors, volunteer
reviewers and support staff need actionable failures and a way to challenge incorrect automation.

## I-VSD Principles And Domains

Truthfulness governs evidence and reporting; entrusted responsibility governs data, approvals and
credentials; justice governs isolation and measurement; consultation preserves consequential human
decisions; excellence directs scarce engineering time toward community outcomes. This work does not
change payments, ranking, religious content, access prices or monetization.

## Common Overlooked Failures And Outcomes

A setup failure is not an assertion. A cleanup failure can coexist with a successful commit. A fast
SQLite run cannot establish PostgreSQL permissions. An empty metric denominator means unknown.
An expired lock record is not proof its process died. A prior approval cannot transfer to a broader grant.

## Validation Gaps

No measured cold/warm comparisons, cross-session drills, redaction audits, current full-host results
or independent contributor observations were produced in planning. Collect them under the owning scopes.

## Escalation Needed

None for bounded planning. Recover only on authorized resume. Neither changing the installer’s
grantor check nor introducing a restricted test revoker is approved by this plan. Reconcile
the candidate-specific review and obtain the applicable protected-path approvals. Stop before
changing privilege, disclosure, retention, automated decision rights or product priorities outside the
reviewed limits. Refer religious-legal questions to qualified Sunni scholars and legal questions to counsel.

## Evidence Reviewed

- E1: local `dev/report/critical-contribution-friction-feedback-loop.md`, §§1–18, historical/subjective.
- E2: December 16 restoration and catalogue-guard handoffs; separate unpublished candidate, not branch proof.
- E3: `.github/workflows/test.yml`, `_build-test.yml`, `performance-smoke.yml`, `tests/Event.Benchmarks/Program.cs` and release-engine lane summary/decision contracts.
- E4: `RequestFailureMetadata`, signed issuance/HTTP tests, `CreateExternalApiKeyCommandHandler`, `ApiProblemCodes`, internal API and public authentication documentation.
- E5: `EventInitialCreationWriteReceipt`, `EventRoleAssignmentMutationBoundary.InitialCreation`, production test templates, database-priorities and application-owned persistence ADRs.
- E6: `.agents/CONTEXT_ENGINEERING.md`, cold-start benchmark, intent catalogue, execution lifecycle and required verification rules.
- E7: local `dev/active/contribution-feedback-loop/` r1, `contribution-feedback-loop-plan.md` §§3,5–7,9,15, `contribution-feedback-loop-tasks.md` scope packets and `contribution-feedback-loop-context.md` handoff. Alignment means the mitigations have owners and evidence requirements, not that any has passed.
- E8: December 16 restoration handoff and remaining acceptance, saved branch identity, path inventory and patch hash. The [restoration assessment](i-vsd-test-suite-restoration.md) in this checkout maps earlier decisions; the private candidate's revision was not opened. Its findings are local to that report.
- E9: `contribution-feedback-loop` r3 plan §§0,3,6–9, PR registry, restoration packets and restart decision. The caller still disables integration; no merge or permission was inferred from the handoff.
- E9 revision binding (SHA-256): plan `31fc9b729959d5f39147cea965c834c6f5881e514f4f278469458507d53f3d5d`, tasks `0105473a63f135a8b4856099668ccfe8200c39b75f50928d0b9e2cb7f15742ca`. The six programme mitigations map to named tasks. The restoration report's four earlier protections are separately cross-referenced in plan §9, not overwritten with similarly numbered findings.
- E10: December 17 maintainer correction, r4 plan §§0,7,9 and PR registry. Plan SHA-256 `de1ccd24a352e2fefa996ff2073ca689d365707b8d6a2aca706a95fba505c994`, tasks `f98896cdeb17a1466ba008b2ed8c0c3339122e2eeccc6dbf422ace50cb9b2c50`. M001 and M006 retain truthful selection, recovery, failure and ownership evidence without making successful run streaks a prerequisite. M002–M005 retain privacy, isolation, operator control and product priority.

## Missing Evidence

No direct participant testimony, longitudinal adoption data, independently reproduced runtime results or
external audit. Do not infer consent, lack of harm or feature-delivery gains from this document.

## Context Inventory

Reviewed repository text, local planning material and public documentation facts. No archived candidate,
credentials, raw user payloads, private run logs or personal evaluations are needed for this review.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-17 | none | draft | Planning intake | E1–E6 |
| 2026-12-17 | draft | current | Revalidated all five mitigations against scenarios, owners and acceptance | E7, plan-aligned |
| 2026-12-17 | current | stale | Restoration became an owned PR rather than an external prerequisite | E8 |
| 2026-12-17 | stale | draft | Added custody and permission gates; preserved original obligations | E8–E9 |
| 2026-12-17 | draft | current | Revalidated all six mappings, including recovery before editing, two independent decisions, promotion before merge and feature work before retirement | E9, plan-aligned only; candidate review and operational evidence pending |
| 2026-12-17 | current | stale | Maintainer corrected the development handoff and merge criteria | E10 |
| 2026-12-17 | stale | current | Rechecked all six mappings: verification still reports failures, maintainer decides delivery, no agent override authority | E10, plan-aligned only |

## Planning Handoff

- Workstream: contribution-feedback-loop
- Status: current / plan-aligned (report r3)
- Reviewed input: contribution-feedback-loop r4, E8–E10
- Refresh triggers: changed roles, data use, retention, exported diagnostics, recovery/retry decisions, provider scope, product defaults or reassignment of a mitigation.

### Escalation owners

The local plan is not part of a fresh checkout. Use the role and decision below to route a concern;
the scenario and task numbers identify the corresponding work for maintainers.

| Finding → mitigation | Scenarios and tasks | Escalate to | Before |
|---|---|---|---|
| IVSD-F001 → IVSD-M001 | S03–05, S13–14 · evidence 06.2, smoke 17.2, result integrity 18.2, parity 19.2 | Build owners | Waiving a check or accepting missing proof |
| IVSD-F002 → IVSD-M002 | S06–08 · redaction 11.2, setup 16.2, comparisons 20.2 | Privacy owners | Exporting, retaining or linking additional data |
| IVSD-F003 → IVSD-M003 | S07–12, S15 · isolation 12.2, publication 13.2, issuance 14.2, ownership 15.2, authority 21.1–24.2 | Security and persistence owners | Changing grants, tenancy, recovery or identity |
| IVSD-F004 → IVSD-M004 | S02, S05 · expiry 02.2, restart 08.2 | Maintainers | Acting with conflicting ownership or assuming consent |
| IVSD-F005 → IVSD-M005 | S01, S16 · baseline 04.2, paired costs 20.2, product outcome 25.2 | Product steward | Monitoring individuals or displacing product priorities |
| IVSD-F006 → IVSD-M006 | S17–18 · recovery admission, R01–R05, RESTORE and post-merge observation | Restoration, security and release owners | Continuing after a recovery mismatch, changing migrator attribution, introducing a test revoker, publishing or merging |

The historical restoration ledger cannot authorize work. Keep the two permission decisions separate
and escalate any proposed change to these limits before acting.
