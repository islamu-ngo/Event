# I-VSD Report: Catalogue Guard Cost Reduction

Last Updated: 2026-12-13

## Review Metadata
- Mode: planning
- Subject: PostgreSQL catalogue guards (statement-level triggers that re-verify the security catalogue before protected writes) and the cost of that verification
- Workstream: catalogue-guard-cost-reduction
- Report kind: planning workstream report
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-13
- Reviewed input: 10 December ownership amendment on repository base 9dbb268a6d. The evidence section identifies the exact reviewed inputs.
- Supersedes: the 2026-12-06 first-draft revision of this report (same path)

## Executive Summary

Every write to a security-sensitive table in the database first triggers a re-check of the whole security catalogue: which roles exist, what they may touch, whether any guard function was replaced. That check protects tenants' and users' data against silent privilege drift, so it must stay. It is also expensive: on a database shaped like the test database it costs 0.1–0.9 seconds of database CPU per write, which is why the required security test lane runs for hours, and why a self-hoster on modest hardware pays the same price on every write.

The plan makes each check cheaper by rewriting two measured hotspots in the shared SQL generators, and keeps every property that gives the check its value: it is still evaluated fresh on every write, it rejects exactly the same drift with the same error, and it adds no writable security state. A cost ratchet and equivalence controls make the improvement durable and make a quietly narrower check detectable. The main provider-responsibility risk is exactly that — a faster check that looks at less — so the mitigation is built into the order of work (controls first, rewrite second, mutation check to prove the controls can fail). `plan-aligned` means the plan implements these mitigations; it is not proof that the rewritten guards are equivalent, which only the Phase 1–4 tests can establish.

The plan has since been widened, at the user's direction, from a two-predicate fix into a long-term programme: the knowledge of how to verify a catalogue is hand-copied across more than eighty persistence files, so the programme introduces one declarative contract model and rule library and migrates the contracts onto it in reviewable waves, proving at each step that the new guard decides exactly like the old one. This creates a second provider-responsibility risk (`IVSD-F004`): a large consolidation of security SQL can itself introduce errors through a wrong abstraction or a big-bang change. The mitigations are structural (rule of three, a differential harness over a mutation corpus, one contract per commit, a ratchet that only goes down) and the one design question that could reduce how often a global rule is verified (`DG-1`) is decided by measurement and by the user, never by the agent.

No religious-legal determination is involved and no scholarly escalation is needed. One engineering-design escalation is recorded (`EG-1`): any change that reduces how often a global rule is verified, or that reuses a verification result across a possible catalogue change, requires an ADR, adversarial review and a Decision Brief to the user. The user's 2026-12-06 authorisation covers amending invariant *wording* through an ADR; it does not pre-approve a measured trade-off.

## Scope

This review covers fresh permission checks, equivalent rejection behaviour, the cost budget and the later migration to shared rules. This PR changes the two shared generators and any measured residuals. The restoration workstream owns test fixtures, CI budgets and promotion. Product behaviour, grants, other database providers and deployment policy remain outside this change.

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
- **Owner / next validation:** implementing agent; Phase 1 coverage map and mutation check; adversarial review at handoff.
- **Escalation boundary:** if the cost target cannot be met without relaxing a check or freshness → `EG-1` (user decision, adversarial review, ADR).

### IVSD-F002 — The cost of verification is carried by contributors and self-hosters
- **Lifecycle:** open (accepted) · **Severity:** medium · **Claim type:** stakeholder burden
- **Principle / domain / stakeholder:** avoiding waste and unfair burden (*isrāf*, justice in access) / operations and self-hosting / contributors on ordinary hardware, maintainers waiting hours on a required check, operators of small instances
- **Provider-controlled decision:** whether the guard cost is measured, budgeted and kept down, and how the lane's time limit is set.
- **Explanation:** a required security check that takes more than two hours discourages review and tempts people to bypass or ignore it; the same guard cost slows every guarded write for operators who cannot add hardware. This is a stewardship duty toward the people who build and run the software, and it must not be solved by moving the burden elsewhere (for example by sharding the lane onto more machines while production stays slow).
- **Evidence:** plan §2.1 (82 s of 99 s setup in guard functions; 41 tests = 72.7 of 81.8 summed minutes on CI); measured, one machine, CI extrapolated.
- **Mitigation:** `IVSD-M002`.
- **Owner / next validation:** implementing agent; cost ratchet; PR-GUARD-COST Tasks 6.2 and 6.3 (local lane evidence and the CI run).
- **Escalation boundary:** none.

### IVSD-F003 — Claims about speed and about the lane must be measured and disclosed honestly
- **Lifecycle:** open (accepted) · **Severity:** medium · **Claim type:** transparency
- **Principle / domain / stakeholder:** truthfulness and accountability in reporting / governance and operations / reviewers, maintainers who set required checks
- **Provider-controlled decision:** how the result is reported, and what is done if the target is missed.
- **Explanation:** the tempting failures are to report a speed-up from one fast machine as a CI fact, to raise the lane's time limit until the check is green, or to leave the "projected" lane time in a document as if it were measured. Each one misleads whoever relies on the required check. The plan therefore reads the lane's duration from the real CI run and sets guardrails from it, discloses checks it did not run, and routes a missed target back to the user.
- **Evidence:** historical projection only (24–38 min). The December 10 amendment requires measurement against restoration’s unchanged budgets, `INV-VERIFY-002`.
- **Mitigation:** `IVSD-M003`.
- **Owner / next validation:** implementing agent; PR acceptance gate.
- **Escalation boundary:** a missed target → `EG-1`.

### IVSD-F004 — A long-term consolidation of security SQL can itself create the harm it removes
- **Lifecycle:** open (accepted) · **Severity:** high · **Claim type:** design risk
- **Principle / domain / stakeholder:** stewardship across time — leaving the next maintainer a system they can verify (*amānah* toward future contributors and the tenants they serve) / architecture and governance / contributors and reviewers, tenants and their members (indirect), instance operators
- **Provider-controlled decision:** how the verification knowledge is consolidated, in what order, and how much evidence a migrated contract needs before its old guard is deleted; and whether any rule's verification frequency may ever be reduced.
- **Explanation:** the duplicated catalogue SQL is a real maintenance burden — every fix or optimisation must be repeated by hand and proven separately, and the same idiom appears in 84 to 125 files. Replacing it with one rule library is the right long-term move, but the files only *look* alike: each contract encodes slightly different security decisions, and a rule that quietly unifies two of them is an invisible security change. A big-bang rewrite would be unreviewable. Separately, a consolidated, faster guard tempts a second shortcut — verifying some rules less often — which is a legitimate layered design in industry practice (admission plus scheduled drift detection) but is a change of security semantics, not an optimisation.
- **Evidence:** plan §2.1 E-9/E-10, R-1, R-5, R-6; the existing declarative `PostgresPrivilegeGuard.Contract` records show the abstraction is already partly present; evidence level: repository facts and research (medium for industry sources).
- **Mitigation:** `IVSD-M004`.
- **Owner / next validation:** implementing agent; PR-GUARD-MODEL Phases 1–4 (harness, rule-of-three review, `DG-1`); adversarial review per PR.
- **Escalation boundary:** `DG-1` Outcome B and any design reusing a result across a possible catalogue change → `EG-1` (user decision).

## Recommendations

| ID | Mitigation | Rationale |
|---|---|---|
| `IVSD-M001` | Keep freshness (no cached or memoised observation, no writable security state); write equivalence controls first and prove they can fail; rewrite only the two measured generators plus profiled residuals; never delete or weaken an existing drift test; adversarial review at handoff. | Makes "cheaper" and "same checks" separately verifiable. |
| `IVSD-M002` | Add a cost ratchet (median of five, ceiling 1.5× achieved, never raised); fix the shared generators so every contract benefits; measure per guard family; record the result in the ADR and docs. | Keeps the benefit durable and visible to those who bear the cost. |
| `IVSD-M003` | Compare cost per guard, startup, reset, scenario and full lane timings separately. Supply the actual run IDs, floors and artifacts to restoration. Leave its timeouts unchanged. Record every missed target and unexecuted check. | A faster reset alone cannot establish that permission checks got cheaper or that the required lane is healthy. |
| `IVSD-M004` | Record the decision and invariants first (ADR, `INV-PERSIST-004`/`-005`); extract a shared rule only when at least three contracts share the knowledge and a differential harness over a mutation corpus proves identical decisions; migrate in a strangler-fig order with one contract per commit, a registered expiring temporary (`TMP-GUARD-001`) and a census ratchet that only goes down; decide verification frequency only through `DG-1` with measurement, ADR, adversarial review and a Decision Brief. | Makes the consolidation reviewable and reversible, keeps every step provably equivalent, and keeps any security-semantics change visible. |

- **Rejected alternatives:** per-transaction/session caching (breaks the documented and tested freshness; a custom session variable is settable by any role per the PostgreSQL documentation; stale within a transaction); event-trigger "catalogue epoch" caching (PostgreSQL event triggers do not fire for role definitions or memberships, which the guards inspect); admission-only verification via `login` triggers (PostgreSQL 17+ only, pooled connections; reachable solely through `DG-1`); Option A (bypass triggers in test reset: leaves production cost and hides drift behaviour from tests); Option C (shard the lane: moves the burden, production unchanged); editing 125 files in place (multiplies review burden); a big-bang rewrite (unreviewable). The user chose Option B on 2026-12-06 and directed the long-term solution.

## Stakeholders

Tenant organisers and members whose data the guards protect (indirect); instance operators and self-hosters (write latency); contributors and reviewers (waiting on a required check); maintainers (CI budget and trust in the gate); future agents executing the plan.

## I-VSD Principles And Domains

Stewardship and trustworthiness (*amānah*) for data and a fail-closed control; avoidance of waste (*isrāf*) and fairness of burden for contributors and operators; truthfulness in reporting. Domains: architecture, data governance, operations and self-hosting, governance and accountability. Not applicable: content moderation, AI/ranking, monetization, marketing, UX defaults, accessibility, localization (no user-facing change).

## Validation Gaps

- Equivalence of the rewritten predicates and of the rule library is not yet demonstrated; it is established by PR-GUARD-COST Phase 2–5 tests and the PR-GUARD-MODEL differential harness (the plan's central assumption).
- Per-statement profiles exist only for the mixed-settings guard; other families have function-level timings.
- CI lane duration after the fix is unknown until the pull request's run.
- No independent adversarial review of any rewritten SQL or of the rule library has happened yet.
- The end-state cost target (≤ 25 ms per guarded statement) is an estimate until `DG-1` measures it.

## Escalation Needed

- Scholarly: none.
- Engineering/user decision `EG-1`: required for `DG-1` Outcome B (reducing how often a global rule is verified) or any design reusing a verification result across a possible catalogue change. It needs the ADR, adversarial-review evidence and a Decision Brief to the user.

## Evidence Reviewed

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

## Planning Handoff
- Workstream: catalogue-guard-cost-reduction
- Status: current
- Reviewed input: 10 December ownership amendment on repository base 9dbb268a6d. The evidence section identifies the exact reviewed inputs.
- Findings and mitigations: `IVSD-F001` -> `IVSD-M001`; `IVSD-F002` -> `IVSD-M002`; `IVSD-F003` -> `IVSD-M003`; `IVSD-F004` -> `IVSD-M004`
- Required plan mappings: `IVSD-F001`/`M001` -> S1.1, S1.2, S2.1–S2.4, S6.1; PR-GUARD-COST Tasks 2.2, 3.1, 3.2, 4.1, 4.2; PR-GUARD-MODEL Phases 1–3; `EG-1`. `IVSD-F002`/`M002` -> S3.1; PR-GUARD-COST Tasks 2.3, 3.1, 4.1, 5.2, 5.3, 6.2, 6.3; PR-GUARD-MODEL Phase 4. `IVSD-F003`/`M003` -> S5.1; PR-GUARD-COST Tasks 6.2, 6.3; every PR acceptance gate; `EG-1`. `IVSD-F004`/`M004` -> S6.1, S6.2; PR-GUARD-COST Tasks 1.1, 1.2; PR-GUARD-MODEL Phases 1–4; PR-GUARD-MIGRATION waves; `DG-1`; `EG-1`.
- Escalations required before: implementation only if `EG-1` triggers (`DG-1` Outcome B); none before planning approval
- Refresh triggers: any plan change that introduces caching or any writable security state, that relaxes a check, role or grant, that reduces how often a global rule is verified, that lowers the ≥ 8× target or the rule-of-three/differential-proof requirement, that raises a ceiling or the lane guardrail without measurement, that adds a user-visible behaviour, or that changes which contracts are in scope.
