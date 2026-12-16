# I-VSD Report: Catalogue Guard Cost Reduction

Last Updated: 2026-12-15

## Review Metadata
- Mode: planning
- Subject: PostgreSQL catalogue guards (statement-level triggers that re-verify the security catalogue before protected writes) and the cost of that verification
- Workstream: catalogue-guard-cost-reduction
- Report kind: planning workstream report
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-15 (scope review, not runtime acceptance)
- Reviewed input: bounded PR-GUARD-COST plan and December 15 restart ledger. Earlier reviews are retained below.
- Supersedes: the 2026-12-06 first-draft revision of this report (same path)

## Executive Summary

On a protected write, PostgreSQL checks the relevant roles, permissions and verifier definitions. A stale decision could expose tenants' data. Repeating expensive work also delays legitimate writes for organizers and self-hosters. The historical measurements below describe particular fixtures, not a CPU estimate for every deployment.

The change targets repeated work within one statement. It keeps fresh checks, the same refusal and diagnostic priority, and no new writable security state. Review the positive, negative and rollback cases independently of timing. `plan-aligned` means the plan requires that evidence, not that the implementation has passed.

On December 15 the maintainer deferred the shared model and bulk migration. This avoids changing unrelated security decisions to meet a design target. It leaves some duplication, which maintainers can reassess when there is evidence of recurring drift. It does not defer a failing denial case, a hard timing limit or independent review.

No religious-legal determination is involved and no scholarly escalation is needed. One engineering-design escalation is recorded (`EG-1`): any change that reduces how often a global rule is verified, or that reuses a verification result across a possible catalogue change, requires an ADR, adversarial review and a Decision Brief to the user. The user's 2026-12-06 authorisation covers amending invariant *wording* through an ADR; it does not pre-approve a measured trade-off.

## Scope

This review covers fresh permission checks, equivalent rejection behaviour and measured costs in the changed PostgreSQL generators. Restoration owns fixtures, CI budgets and promotion. Other providers, credential topology changes, role consolidation and migration to a new verifier are outside this change.

## Claim Boundary

This report is provider-responsibility design reasoning for a security control. It is not a fatwa, not a security certification and not proof that the guards are correct. It does not assess the guards' completeness; it only requires that the change preserves what they check today.

## Findings

### IVSD-F001 — Optimising a fail-closed control must not make it narrower
- **Lifecycle:** open (accepted) · **Severity:** high · **Claim type:** design risk
- **Principle / domain / stakeholder:** trustworthiness in stewardship of others' data (*amānah*) / data governance and architecture / tenants, their members and attendees, instance operators
- **Provider-controlled decision:** how the guard SQL is rewritten and what proves the rewrite equivalent.
- **Explanation:** the guards exist so that a database whose privileges drifted refuses writes instead of silently running with broader access. The fastest way to make a catalogue scan cheaper is to look at less of the catalogue, and a test that only measures time rewards that. If a rewrite stopped noticing, say, a function granted to a guard role, writes would continue to succeed and nobody would see the loss; the people harmed would be tenants whose data the guard was meant to protect. The provider owes them proof that cheaper means the same checks done more efficiently, not fewer checks.
- **Evidence:** plan §2.1–2.3 (guard design and existing drift tests); evidence level: repository facts, measured profile.
- **Mitigation:** `IVSD-M001`.
- **Owner / next validation:** persistence maintainers; changed-predicate coverage, mutation and rollback controls, adversarial review at handoff.
- **Escalation boundary:** if the cost target cannot be met without relaxing a check or freshness → `EG-1` (user decision, adversarial review, ADR).

### IVSD-F002 — The cost of verification is carried by contributors and self-hosters
- **Lifecycle:** open (accepted) · **Severity:** medium · **Claim type:** stakeholder burden
- **Principle / domain / stakeholder:** avoiding waste and unfair burden (*isrāf*, justice in access) / operations and self-hosting / contributors on ordinary hardware, maintainers waiting hours on a required check, operators of small instances
- **Provider-controlled decision:** whether the guard cost is measured, budgeted and kept down, and how the lane's time limit is set.
- **Explanation:** a required security check that takes more than two hours discourages review and tempts people to bypass or ignore it; the same guard cost slows every guarded write for operators who cannot add hardware. This is a stewardship duty toward the people who build and run the software, and it must not be solved by moving the burden elsewhere (for example by sharding the lane onto more machines while production stays slow).
- **Evidence:** plan §2.1 (82 s of 99 s setup in guard functions; 41 tests = 72.7 of 81.8 summed minutes on CI); measured, one machine, CI extrapolated.
- **Mitigation:** `IVSD-M002`.
- **Owner / next validation:** persistence maintainers; 14 per-family ceilings, matched SetupLive evidence and exact-head CI.
- **Escalation boundary:** none.

### IVSD-F003 — Claims about speed and about the lane must be measured and disclosed honestly
- **Lifecycle:** open (accepted) · **Severity:** medium · **Claim type:** transparency
- **Principle / domain / stakeholder:** truthfulness and accountability in reporting / governance and operations / reviewers, maintainers who set required checks
- **Provider-controlled decision:** how the result is reported, and what is done if the target is missed.
- **Explanation:** the tempting failures are to report a speed-up from one fast machine as a CI fact, to raise the lane's time limit until the check is green, or to leave the "projected" lane time in a document as if it were measured. Each one misleads whoever relies on the required check. The plan therefore reads the lane's duration from the real CI run and sets guardrails from it, discloses checks it did not run, and routes a missed target back to the user.
- **Evidence:** historical projection only (24–38 min). The December 10 amendment requires measurement against restoration’s unchanged budgets, `INV-VERIFY-002`.
- **Mitigation:** `IVSD-M003`.
- **Owner / next validation:** implementing agent; PR acceptance gate.
- **Escalation boundary:** hard misses block acceptance. Record design-goal shortfalls separately. Any proposed relaxation → `EG-1`.

### IVSD-F004 — A long-term consolidation of security SQL can itself create the harm it removes
- **Lifecycle:** open (accepted) · **Severity:** high · **Claim type:** design risk
- **Principle / domain / stakeholder:** stewardship across time — leaving the next maintainer a system they can verify (*amānah* toward future contributors and the tenants they serve) / architecture and governance / contributors and reviewers, tenants and their members (indirect), instance operators
- **Provider-controlled decision:** how the verification knowledge is consolidated, in what order, and how much evidence a migrated contract needs before its old guard is deleted; and whether any rule's verification frequency may ever be reduced.
- **Explanation:** similar-looking checks can encode different permission sets, optional owners and diagnostic priorities. A shared implementation that loses a distinction changes the security decision. A count of similar files cannot show that one library is safer. Verifying less often would change the security guarantee as well.
- **Evidence:** plan §2.1 E-9/E-10, R-1, R-5, R-6; the existing declarative `PostgresPrivilegeGuard.Contract` records show the abstraction is already partly present; evidence level: repository facts and research (medium for industry sources).
- **Mitigation:** `IVSD-M004`.
- **Owner / next validation:** persistence maintainers; review disjoint owners, absent siblings and simultaneous failures now. Reopen shared model design only on demonstrated need.
- **Escalation boundary:** `DG-1` Outcome B and any design reusing a result across a possible catalogue change → `EG-1` (user decision).

## Recommendations

| ID | Mitigation | Rationale |
|---|---|---|
| `IVSD-M001` | Keep freshness (no cached or memoised observation, no writable security state); write equivalence controls first and prove they can fail; rewrite only the two measured generators plus profiled residuals; never delete or weaken an existing drift test; adversarial review at handoff. | Makes "cheaper" and "same checks" separately verifiable. |
| `IVSD-M002` | Add a cost ratchet (median of five, ceiling 1.5× achieved, never raised); fix the shared generators so every contract benefits; measure per guard family; record the result in the ADR and docs. | Keeps the benefit durable and visible to those who bear the cost. |
| `IVSD-M003` | Compare cost per guard, startup, reset, scenario and full lane timings separately. Supply the actual run IDs, floors and artifacts to restoration. Leave its timeouts unchanged. Record every missed target and unexecuted check. | A faster reset alone cannot establish that permission checks got cheaper or that the required lane is healthy. |
| `IVSD-M004` | Keep each existing check fresh and its decision independently testable. Defer the model (`backlog:guard-contract-model`). If reopened, require at least three genuinely equivalent contracts and differential mutation evidence before replacement. Any change to frequency needs `EG-1`. | Avoids an unproved abstraction without abandoning the requirement to prove equivalence. |

- **Rejected alternatives:** per-transaction/session caching (breaks the documented and tested freshness; a custom session variable is settable by any role per the PostgreSQL documentation; stale within a transaction); event-trigger "catalogue epoch" caching (PostgreSQL event triggers do not fire for role definitions or memberships, which the guards inspect); admission-only verification via `login` triggers (PostgreSQL 17+ only, pooled connections; reachable solely through `DG-1`); Option A (bypass triggers in test reset: leaves production cost and hides drift behaviour from tests); Option C (shard the lane: moves the burden, production unchanged); editing 125 files in place (multiplies review burden); a big-bang rewrite (unreviewable). The user chose Option B on 2026-12-06 and directed the long-term solution.

## Stakeholders

Tenant organisers and members whose data the guards protect (indirect); instance operators and self-hosters (write latency); contributors and reviewers (waiting on a required check); maintainers (CI budget and trust in the gate); future agents executing the plan.

## I-VSD Principles And Domains

Stewardship and trustworthiness (*amānah*) for data and a fail-closed control; avoidance of waste (*isrāf*) and fairness of burden for contributors and operators; truthfulness in reporting. Domains: architecture, data governance, operations and self-hosting, governance and accountability. Not applicable: content moderation, AI/ranking, monetization, marketing, UX defaults, accessibility, localization (no user-facing change).

## Validation Gaps

- Previous passes do not certify the latest predicates. The current candidate still needs the full correctness suite and independent review.
- Per-statement profiles exist only for the mixed-settings guard; other families have function-level timings.
- CI lane duration after the fix is unknown until the pull request's run.
- The uniform 25 ms proposal is deferred. Every existing hard ceiling and the full lane budget still apply.

## Escalation Needed

- Scholarly: none.
- Engineering/user decision `EG-1`: required for `DG-1` Outcome B (reducing how often a global rule is verified) or any design reusing a verification result across a possible catalogue change. It needs the ADR, adversarial-review evidence and a Decision Brief to the user.

## Evidence Reviewed

December 15: bounded plan SHA-256 `d4455e680a9a29f4fba797ec7432da2111ef3da80827db522b8cb7de2ffada27`,
the restart ledger and handoff, `PostgresGuardCostBudgetTests` and the guard ADR.
The earlier shape input exceeded the mixed-settings and event-assignment ceilings.
This is not a verdict on later edits. Earlier evidence and phase references below
identify their historical inputs only.

The reviewed plan, tasks and context have SHA-256 digests `563fca9ed1818ee993735083df6ce9fc5f8411633c30167ea11b193f504e8a5b`, `d9f1850e216a01fe9a61e860e8f0a52e30bdf53f3610bcebbb14db05f7bc28dc` and `9052b8da5f313267c391b45f4c572c89596ed8451629ec3f1357d8135b39409e`. The previous report digest was `3a11d490f5a9c99b90ec6e6b75bf7a23b70cec3756bfff663f23dca65392ac54`.

The local candidate published as 3ac70f4ea9 timed out on first sign-in before publication. Its one-second samples showed about 24–26 CPU seconds in the active PostgreSQL setup process for each claim. This is a separate workload from the original guard profile. Gate owners need the same PostgreSQL digest, fixture and catalogue for both arms of a comparison. The restoration owner retains all lane, reset and promotion decisions. Tasks 6.2 and 6.3 require a matched comparison and a handoff, even if an individual budget is missed. The fail-closed and migration obligations in M001 and M004 are unchanged.

`dev/active/catalogue-guard-cost-reduction/` plan, tasks, context (re-baselined 2026-12-06); `docs/internal/SECURITY_OVERVIEW.md` (catalogue assertions); `src/Explore.Persistence/Security/ProviderPrimitives/PostgresContractAttestationSql.cs`, `PostgresPrivilegeGuard.cs`, `PostgresMixedSettingsContract*.cs`; `tests/Event.Persistence.IntegrationTests/MixedSettingsNativeContractTests.CatalogueGuard.cs`; `dev/_journal/journal.md` (2026-12-02); `eng/enforcement/temporaries.json` and `eng/tools/Explore.AssuranceAudit/Governance/Census.cs` (ratchet mechanisms); measured profiles, the CI TRX analysis and full-tree duplication counts summarised in plan §2.1 (2026-12-06); PostgreSQL documentation via Context7 (event triggers, custom parameters, `SECURITY DEFINER`, `WITH`) and Tavily research on CTE planning, drift-detection practice and strangler-fig migration (plan R-1…R-6); `docs/internal/INVARIANTS.md` entries cited in plan §5.G2.

## Missing Evidence

Independent security review of the rewritten guards and the rule library; CI-runner measurements after the change; other PostgreSQL versions' plans; stakeholder input from self-hosters on write-latency tolerance (not required for the decision, noted as uncertainty); primary-source confirmation of the industry-practice claims (vendor and practitioner articles only).

## Context Inventory

Repository: pre-release, no users; PostgreSQL with row-level security; statement-level guard triggers per contract; Testcontainers fixtures; required Security Integration Tests lane; PR #100 merged. Decisions already made by the user (2026-12-06): Option B; the recommended long-term solution over any cheap short-term one; no backward-compatibility constraint; invariants may be amended through an ADR and the registry when they obstruct long-term maintainability. The owner authorized the separate guard cost PR and combined verification on 13 December.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-06 | none | draft | Planning intake (shared evidence packet supplied by `implementation-plan`) | Plan sections 2–5 |
| 2026-12-06 | draft | current / plan-aligned | First-draft triad (one PR) revalidated: F001–F003 mapped | `dev/active/catalogue-guard-cost-reduction/` (first draft) |
| 2026-12-06 | current | stale | Refresh trigger: user direction changed scope and provider authority (long-term consolidation across the persistence layer, invariants amendable, three PRs) | Re-baselined plan §0 |
| 2026-12-06 | stale | current / plan-aligned | Re-baselined triad revalidated: F001–F004 map to scenarios and tasks in plan §9 | `dev/active/catalogue-guard-cost-reduction/` (re-baselined) |
| 2026-12-10 | current | stale | Ownership and measurement tasks changed | Restoration alignment |
| 2026-12-13 | stale | current / plan-aligned | F001–F004 retain coverage. M002 and M003 require separate cost and lane evidence without changing the restoration budget. | Tasks 2.2–5.4 and 6.1–6.3 |
| 2026-12-15 | current | stale | The maintainer deferred the model and migration. | Former three-PR mapping |
| 2026-12-15 | stale | current / plan-aligned | Rechecked the four mitigations against the bounded plan. No reduction in live verification, negative coverage or hard limits. | Plan §§3–7 and 9; current restart ledger |

## Planning Handoff
- Workstream: catalogue-guard-cost-reduction
- Status: current
- Reviewed input: December 15 bounded cost-reduction plan and restart ledger.
- Findings and mitigations: `IVSD-F001` -> `IVSD-M001`; `IVSD-F002` -> `IVSD-M002`; `IVSD-F003` -> `IVSD-M003`; `IVSD-F004` -> `IVSD-M004`
- Required plan mappings: F001/M001 → R1/R2/R4 and unchanged denials; F002/M002 → R3/R5, cost and matched setup; F003/M003 → exact-head handoff with hard misses and unrun checks disclosed; F004/M004 → no model migration, no loss of freshness, `EG-1` before any change. S6 is not applicable to this delivery.
- Escalations required before: implementation only if `EG-1` triggers (`DG-1` Outcome B); none before planning approval
- Refresh triggers: any plan change that introduces caching or any writable security state, that relaxes a check, role or grant, that reduces how often a global rule is verified, that lowers the ≥ 8× target or the rule-of-three/differential-proof requirement, that raises a ceiling or the lane guardrail without measurement, that adds a user-visible behaviour, or that changes which contracts are in scope.
