# I-VSD Report: Test Suite Restoration

Last Updated: 2026-12-11

## Review Metadata
- Mode: planning
- Subject: the repository's automated test suite and CI lanes. They are the evidence that protections for tenants, users and reporters still hold.
- Workstream: test-suite-restoration
- Report kind: planning workstream report
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-06
- Reviewed input: working-tree triad `dev/active/test-suite-restoration/` (plan, tasks, context), CTO-refined revision of 2026-12-06 ("CTO Review: Applied & Aligned (2026-12-06)", findings `CTO-01`–`CTO-14`), plus the user's approval of the plan's five recommended decisions on 2026-12-06. Programme: an expedited exposure-defect PR only if triage confirms one, then `PR-SUITE-TRUTH`, `PR-INTEGRATION-GREEN` and `PR-SUITE-QUALITY`.
- Supersedes: the same report's earlier 2026-12-06 assessment of the pre-CTO draft (history in Review Lifecycle)
- Delivery mapping revalidated 2026-12-11 against the consolidated plan §§ 3, 5–7 and 9 and the final acceptance ledger. `PR-SUITE-TRUTH` landed via #101; the remaining integration, quality, CI speed and servicing phases share `PR-RESTORATION-FINAL`. No stakeholder, production authority, escalation or assurance protection changed. The evidence cutoff above applies to the original findings, not to the delivery mapping; this refresh is not runtime validation.

## Executive Summary

**What the plan does.** The tests are how this project knows that one tenant cannot see another's data, that authorization decisions hold, and that moderation reports are handled with the care promised to the people who file them. For seven weeks the required CI check stopped at its first failing step, so most of those tests did not run. 581 of the fast tests that do run now fail. The CTO review found a deeper problem: the roughly 10,300 integration tests, which exercise the real database protections, were never part of the required merge check. The required workflow has switched them off since 2026-04-25. A green check therefore never meant "the integration tests passed". Nobody saw either gap. This is a pre-release project with no production users yet (AGENTS.md posture), so no person has been harmed. But every protection the project will promise at release currently rests on evidence that has silently lapsed.

**Recommendation.** The refined plan is plan-aligned. It makes the merge check truthful:
- one final job always runs and refuses success if any lane failed, was cancelled, was skipped while switched on, or ran fewer tests than it declares;
- the integration lanes become part of that check once they are green.

It also gets tests their databases the way production does, so a production hardening can no longer pass unnoticed because tests used a hand-built copy. Security and privacy suspects are classified before any other work, and a confirmed exposure is fixed first, in its own pull request. A known-failing test can only be set aside as a registered, owned and expiring exception that still runs and still shows its result. Tests for tenant isolation, authorization, security and privacy can never be set aside. The user has authorised deleting tests, and each deletion must name the stronger test that now protects the same behaviour.

**What this status permits.** `current` / `plan-aligned` means the plan maps every finding below to concrete scenarios, tasks and gates. It does not mean the tests pass, that the triage is complete, or that the protections work; those are implementation and operational evidence still to come. No religious-legal determination is involved, and no scholarly escalation is needed.

**What remains open.**
- The integration lanes' failure count is unknown until the first run that reports them.
- Four security and privacy suspects are unclassified until Task 0.3.
- Making the integration lanes required raises per-pull-request CI cost. The user accepted this on 2026-12-06 over the merge-queue alternative, and the plan bounds it.

## Scope

**In scope:**
- test architecture;
- CI lane behaviour and the required check;
- quarantine policy and its ledger;
- the order in which test-revealed defects are fixed and delivered;
- any product defect the restored tests reveal;
- the contributor cost of running the suite.

**Out of scope:**
- the per-write speed of PostgreSQL catalogue guards (`catalogue-guard-cost-reduction`);
- the separate gate-manifest redesign, CodeQL, cross-workflow evidence reuse and release trust (`ci-cd-production-assurance`). Fast-lane parallelism is now in this workstream, without authority to remove or narrow any gate, floor or artifact;
- the content of any individual product fix, which is reviewed under its own intent.

## Claim Boundary

This report assesses engineering responsibilities: trust, honesty, fairness and burden in how the project produces and presents evidence about its own protections. It makes no claim about the religious permissibility of any product feature. Its evidence is design validation plus implementation traceability to the plan, not stakeholder or operational validation.

## Findings

| ID | Title | Lifecycle | Severity | Principle | Mitigation | Owner / next validation |
|---|---|---|---|---|---|---|
| IVSD-F001 | Deleting tests can silently remove protections held in trust | accepted | High | Amanah | IVSD-M001 | Implementing agent per PR; reviewer checks the deletion register |
| IVSD-F002 | A green check must mean what it says | accepted | High | Sidq | IVSD-M002 | `PR-SUITE-TRUTH` Phase 1 drill; `PR-INTEGRATION-GREEN` Phase 5 |
| IVSD-F003 | Defects the tests reveal must be fixed, not hidden, and exposures first | accepted | High | Adl, Amanah | IVSD-M003 | Task 0.3 triage records |
| IVSD-F004 | Slow, opaque suites burden contributors and volunteers | accepted | Medium | Avoiding undue burden and waste | IVSD-M004 | `PR-INTEGRATION-GREEN` Phases 1, 4, 5 measurements |

### IVSD-F001 — Deleting tests can silently remove protections held in trust
- **Fields:** lifecycle `accepted`; severity High; claim type design-risk; principle amanah (trust); domain engineering governance and evidence; stakeholders: future tenants and members, reporters, self-hosters; provider-controlled decision: which tests are deleted and how their protection is carried forward; evidence: plan R4, R1.3, § 5.G4, `.agents/rules/tests.md` *Invariant Disposition Before Deletion*; validation level 3 (implementation traceability to the plan); mitigation IVSD-M001; escalation: none.

**Situation.** Tests encode promises to tenants and users: isolation between communities, correct authorization and privacy for reporters. The user has authorised deleting "bad" tests, and many are bad: they mirror mocks or rebuild production by hand. But a bad test can still be the only evidence that a promise holds. If it is removed without a replacement, the promise silently loses its guardian, and nobody notices until a regression reaches people.

**Mechanism and mitigation (IVSD-M001).** Every deleted test gets a deletion-register row naming the stronger retained test, the semantic replacement or the intentionally removed behaviour. The CTO review strengthened this: every CI lane now declares the minimum number of tests it must run, and that floor may be lowered only in the same commit as the deletion-register row that justifies it (R1.3). A deletion is therefore visible twice, in the register and in the floor change. A mutation drill on one critical class per `PR-SUITE-QUALITY` wave proves the replacement test fails on the same injected fault.

**Why amanah applies.** The maintainers hold the project's protections in trust for people who cannot inspect them. Removing the evidence of a protection without carrying it forward is a breach of that trust, even when the removal is authorised, because the authorisation was to remove *bad tests*, not *protections*.

**Limits.** The register depends on honest review. Floors detect lost test *counts*, not lost test *meaning*: a weakened assertion keeps the count. The mutation drill covers that gap only for sampled classes.

### IVSD-F002 — A green check must mean what it says
- **Fields:** lifecycle `accepted`; severity High; claim type observed-failure (CI evidence) plus design-risk; principle sidq (truthfulness); domain engineering governance and communication to contributors; stakeholders: contributors and reviewers relying on CI, maintainers merging under a red check, future users relying on released protections; provider-controlled decisions: the required check's composition, step conditions, lane selection, quarantine policy; evidence: `test.yml:117` (`run-integration-tests: false` since `3a383a5640`, 2026-04-25), run 47653746574 (integration and provider jobs `skipped`), the fail-fast step layout in `_build-test.yml`, GitHub's documented behaviour that a skipped required job reports success, plan R1, R3, R7, D1, D4, D6; validation level 3; mitigation IVSD-M002; escalation: none.

**Situation.** Three different ways the project's signals misrepresented reality:
1. **Fail-fast masking.** The required check ran about twenty steps in one job. A whitespace-lint failure skipped every test after it for seven weeks, and the check showed a single red that said nothing about the tests.
2. **Integration lanes outside the check.** The required workflow switched the integration and provider lanes off. A green check on a pull request never included the tests that exercise row-level security, tenant leases and the real database guards, yet contributors could reasonably read green as "the suite passed".
3. **Informal quarantine.** ADR-028 told contributors to "quarantine" pre-existing failures, but no mechanism existed, and the two hand-written reliability ledgers drifted (one listed skips that no longer exist, the other was empty). In practice "quarantine" meant "ignore".

Retrying a test until it passes, or skipping it indefinitely, are further forms of the same misrepresentation.

**Mechanism and mitigation (IVSD-M002, revised by the CTO review).**
- **An always-running aggregate.** A final job keeps the required check's name, runs even when everything before it failed, and is decided by a tested command (`decide-required-check`). It fails on any lane that failed, was cancelled, or was skipped while enabled. A lane is allowed to be skipped only when the caller deliberately disabled it, and the summary says so.
- **Per-lane floors.** Every lane declares the minimum number of tests it must run, so a filter mistake or a lost test cohort cannot shrink a lane silently.
- **Promotion of the integration lanes** into the required check once they are green (`PR-INTEGRATION-GREEN` Phase 5). A parity rule then fails if anyone switches them off again.
- **Quarantine as a registered temporary.** A quarantined test carries a category and an entry in the enforced temporaries ledger (`eng/enforcement/temporaries.json`, kind `quarantined_test`) with an owner, a removal condition and an expiry. It appears in the generated Debt Register and still runs in a reported, non-gating lane. A governance test fails on an unregistered, stale, expired or critical-coverage quarantine.
- **No retries or skips.** A census family at baseline zero bans them.

**Why sidq applies.** Truthfulness covers the signals a project gives the people who rely on it, not only its words. A status that reads "passed" while most of the relevant evidence was never gathered is a misleading statement, even though no one intended it.

**Rejected alternatives.**
- Keeping integration lanes post-merge only: they rot unseen, as happened.
- Running them only in a merge queue: honest, but failures surface late, and it needs a ruleset change. The user chose required-on-PR on 2026-12-06.
- `continue-on-error` on test steps: it turns failures green.

**Limits.**
- Until `PR-INTEGRATION-GREEN` Phase 5 lands, the check is truthful about what it runs but still does not run the integration lanes on pull requests. The lane summary names them as "not enabled by the caller", so the gap is disclosed, not hidden.
- Floors are exact counts measured at one point in time.

### IVSD-F003 — Defects the tests reveal must be fixed, not hidden, and exposures first
- **Fields:** lifecycle `accepted`; severity High; claim type candidate-defect (unconfirmed); principles adl (fairness) and amanah (trust over entrusted data); domains authorization, privacy, moderation, secrets handling; stakeholders: self-hosters on the local authorization lane, hosted tenants, reporters in moderation cases, operators whose secrets pass through diagnostics; provider-controlled decisions: how failing tests are triaged, the order fixes ship in, commit classification and changelog visibility; evidence: `LocalProviderParityLaneTests` vs `cerbos/policies/islamuevent_group_member.yaml:36-43` (cause F), `ReportProviderSyncDispatcherTests.DispatchAsync_StaleNativeCaseGenerationCannotSendCurrentCaseMaterial` (cause G), `Event.Wire.Contracts.UnitTests.PublicLimitsMetadataAndPortableClosureMatchCheckedSchemasWithoutAuthority`, five "Expected to not contain <secret>" assertions in `Explore.Blazor.IntegrationTests` (context Validation Baseline), plan D5 and § 0 expedited-defect rule, tasks 0.3; validation level 3 for the process, unvalidated for the candidates themselves; mitigation IVSD-M003; escalation: none.

**Situation.** Several failing tests point at possible product defects rather than stale tests:
- **Fairness (cause F).** The local authorization lane denies a group-membership update that the Cerbos policy allows. Self-hosters and Cerbos deployments would get different answers to the same request, or one of them is over-permissive.
- **Privacy, moderation (cause G).** A stale moderation-case generation is not rejected, so current case material could be sent to a provider on the basis of outdated state. This is a privacy duty to reporters.
- **Authority leak (Wire).** A portable wire record appears to carry authority that the schema forbids.
- **Secret leaks (Blazor).** Five confidentiality assertions show a secret value present in output where it must not appear.

Rewriting any of these tests to match current behaviour would conceal the harm and make the test certify it.

**Mechanism and mitigation (IVSD-M003, revised by the CTO review).**
- The triage protocol (D5) classifies every non-structural failure with evidence before any edit. Authorization, privacy, authority and confidentiality suspects default to *defect* until evidence proves the test wrong.
- The CTO review moved that classification to the very start (Task 0.3, classification only, before any suite work).
- A confirmed **exposure** (data, case material, authority or a secret reaching someone who must not see it) ships as its own pull request ahead of the suite work: a Red regression test, the product fix, the owning intent's adversarial review, and a public `fix(privacy)` or `fix(access)` changelog entry.
- Over-denial and stale-contract findings are fixed inside `PR-SUITE-TRUTH`, still with a Red regression test and their own commit. The invalid `fix(moderation)` scope was corrected, so these fixes are classified and published correctly.

**Why adl and amanah apply.**
- **Adl:** people in the same situation should receive the same authorization decision whichever deployment option their community chose.
- **Amanah:** reporters entrust case material, and operators entrust secrets, to the system on the understanding that they reach only the intended party. A known possible exposure should not wait weeks behind unrelated refactoring.

**Disclosure note.** The project is pre-release with no production users or external adopters, so a confirmed exposure today affects test and staging data only, and fixing it in a public pull request creates no notification duty. If self-hosters or production tenants existed, coordinated disclosure would apply before a public fix.

**Rejected alternatives.**
- Every defect inside `PR-SUITE-TRUTH`: an exposure would wait for the database-seam work.
- Every defect in its own pull request: more review cycles for over-denials that carry no exposure risk.

The user approved the split on 2026-12-06.

**Limits.** At revalidation, all four were candidates, not confirmed defects.

**Task 0.3 result (2026-12-06).** None is an exposure, so there is no expedited pull request. The evidence is in the triad's context § Triage Records.
- **Cause G is a real integrity defect with a privacy dimension.** A moderation case's generation stamp never rotates after creation, so every stale-generation check is inert. A stale request sends the current case state to the tenant's own configured provider, and concurrent moderator writes go undetected. It is fixed in `PR-SUITE-TRUTH` Task 4.5 with a Red domain test and a public `fix(privacy)` entry.
- **The Blazor assertions reveal a real weakness in a defensive layer.** The BFF log boundary keeps an ambient-scope value whose name matches a message-template token. No production code currently creates such a scope. It is fixed in Task 5.3 as `fix(privacy)`.
- **The Wire assertion is a false positive.** A name-based verifier flags a moderation-consequence enum named `Credentials`. The member is renamed so the guard stays strict (Task 5.1).
- **Cause F is a stale test.** Both authorization engines deliberately agree on a group-authority boundary since `9141644d55`, so neither over-permits, and the adl concern about unequal treatment does not materialise. One product question remains for the user, not blocking: should organization admins manage membership of organization-owned groups?

The mapping to IVSD-M003 is unchanged: every defect still gets a Red regression test and its own correctly classified commit.

### IVSD-F004 — Slow, opaque suites burden contributors and volunteers
- **Fields:** lifecycle `accepted`; severity Medium; claim type design-risk with observed evidence; principle avoiding undue burden and waste (israf) of contributors' time and the organisation's resources; domain contributor experience and operational cost; stakeholders: volunteer contributors, maintainers, the NGO paying for CI minutes; provider-controlled decisions: per-test database setup strategy, lane budgets, sharding, which pull requests run integration lanes; evidence: SetupLive gate 41 tests in 63 minutes (job 146096774123), about 27 s DELETE reset per SetupLive test, the 30-minute integration budget for about 10,300 tests, plan R6, R7, D2, D6; validation level 3; mitigation IVSD-M004; escalation: none.

**Situation.** This project relies on contributors who pay with their own time and machines. Per-test database reseeding (tens of seconds each), DELETE-based resets that fire every guard trigger, and lanes that exceed their time budget waste that contribution. The CTO-refined plan adds a deliberate new cost: once green, the integration lanes run on every code-changing pull request, so contributors wait for them and the organisation pays for the CI minutes.

**Mechanism and mitigation (IVSD-M004, revised).**
- SQLite writer tests clone a production-migrated template. PostgreSQL restores one production-migrated database in place per test cluster; SetupLive remains unsharded. The fixture change retains native role, guard and isolation checks.
- Parallel CI lanes reduce the wait without skipping or sampling tests: the canonical analyzer build, lane floors, coverage and reporting remain. The replacement verifies exact-head time and complete lane results before handoff.
- Lanes get measured time budgets, sharding where a lane exceeds its budget, and bounded containers.
- Change detection keeps documentation-only pull requests from running integration lanes at all.
- PostgreSQL is aligned with the production major version, so contributors do not chase failures that cannot occur in production.

**Trade-off accepted by the user (2026-12-06).** Required-on-PR integration lanes cost more CI time per pull request than a merge queue would. In exchange, contributors learn about a failure in their own pull request rather than after it is queued or merged, which also spares other contributors' time when a broken change would otherwise land. The plan records the merge queue as the fallback if pull-request wall-clock exceeds its budget after sharding.

**Limits.** The clone cost, the sharded duration and the added minutes per pull request are not yet measured (`PR-INTEGRATION-GREEN` Phases 1 and 4).

## Recommendations

| ID | Mitigation | Rationale | Plan mapping |
|---|---|---|---|
| IVSD-M001 | Deletion register; lane floors lowered only with a register row; mutation drill on critical classes | Keep the trust that tests encode | R1.3, R4, § 5.G4; Tasks 3.x, 4.x, 5.x, `QUAL` Phase 1 |
| IVSD-M002 | Always-running aggregate with a tested decision, per-lane floors, integration lanes promoted into the required check, quarantine as an owned and expiring temporary in the enforced ledger, no retries or skips | Truthful signals | R1, R3, R7; D1, D4, D6; Tasks 1.1–1.6, 2.5–2.7, `INT` 5.1–5.2 |
| IVSD-M003 | Security-first triage; expedited pull request for confirmed exposures; Red regression test and owning-intent review for every defect; correct public classification | Fairness and privacy for affected people | D5; Task 0.3; expedited-defect section; Tasks 4.4, 4.5, 5.1, 5.3 |
| IVSD-M004 | SQLite clones, PostgreSQL in-place reset, parallel lanes with gate parity, measured budgets, bounded containers and PostgreSQL alignment | Respect contributors' time without weakening evidence | R6–R8, D2/D6/D7; `PR-RESTORATION-FINAL` phases 2, 4 and 5 |

**Rejected alternatives (summary):**
- retry-until-green;
- `continue-on-error`;
- a second hand-written quarantine ledger;
- integration lanes post-merge only;
- a merge queue instead of required-on-PR lanes (kept as the fallback);
- every defect in one programme PR.

Each is reasoned in its finding.

## Stakeholders

- Future tenants and their members.
- Reporters in moderation cases.
- Self-hosters on the local authorization lane.
- Operators whose secrets pass through the BFF and diagnostics.
- Contributors and reviewers relying on CI.
- Maintainers merging under a red check.
- The NGO funding CI.

There are no current production users (pre-release).

## I-VSD Principles And Domains

- **Amanah** (trust: F001, F003).
- **Sidq** (truthfulness: F002).
- **Adl** (fairness: F003).
- **Avoiding undue burden and waste** (F004).

Domains: engineering governance, authorization, privacy and moderation, secrets handling, contributor experience.

## Validation Gaps

- **Integration lanes unknown.** Their state is unknown until the `coverage.yml` run in `PR-SUITE-TRUTH` Phase 1 reports them.
- **Suspects unconfirmed.** Causes F and G, the Wire record and the Blazor confidentiality assertions are candidates until Task 0.3 records evidence.
- **Folder-based quarantine protection.** The critical-coverage rule recognises tests by folder (`TenantIsolation`, `Authorization`, `Security`, `Privacy`). A critical test outside those folders depends on reviewer judgement.
- **Costs unmeasured.** Clone cost, sharded duration and per-pull-request CI minutes are not yet measured.
- **No stakeholder validation.** The project has no contributor survey or CI-cost data, so the burden assessment is design reasoning only.

## Escalation Needed

None for scholarly authority. Engineering escalation:
- **Critical-coverage quarantine.** The plan forbids quarantining critical-coverage tests outright. Any proposal to weaken that rule needs explicit user approval in a Decision Brief.
- **Expedited exposure fixes.** Any confirmed exposure that cannot be fixed within its expedited PR needs a user Decision Brief before any other suite work continues.

## Evidence Reviewed

- **CI jobs:** 146096774123, 146095560149 and 146095274485; run 47653746574 (integration and provider jobs `skipped`).
- **Workflows:** `.github/workflows/{test.yml,_build-test.yml,coverage.yml,deploy-coolify-develop.yml}`.
- **Governance:** `eng/enforcement/{policy.json,ci-gates.json,temporaries.json}`; `ExploreDbContext` lease and discovery-enrollment guards; `ExploreDatabaseMigrator.MigrateAndSeedAsync`; `.agents/rules/tests.md`; ADR-028; `docs/internal/TEST_RELIABILITY.md`; `docs/internal/API_CONTRACT_TEST_DEBT.md`; `cerbos/policies/islamuevent_group_member.yaml`.
- **Local baseline:** the 2026-12-06 sweep (context Validation Baseline).
- **The CTO-refined triad:** plan §§ 0–18 including § 14.1, tasks Phases 0–5 and `INT`/`QUAL` sections, context.
- **Posture:** AGENTS.md (pre-release, zero users).

## Missing Evidence

- The integration-lane baseline.
- Task 0.3 classifications and the Phase 4 and 5 triage outcomes.
- Measured clone cost and post-promotion PR duration.
- Any stakeholder feedback on CI burden.

## Context Inventory

- **Plan:** §§ 0 (metadata, expedited-defect rule, supersessions), 1, 2.1, 2.5, 3 (R1–R7), 5 (D1–D6, 5.G1–5.G6), 7, 9, 10, 14, 14.1, 18.
- **Tasks:** Phase 0 (0.1–0.3), `PR-SUITE-TRUTH` Phases 1–5, `PR-INTEGRATION-GREEN` Phases 1–5, `PR-SUITE-QUALITY` Phases 1–4.
- **Context:** Review State, Key Decisions, Validation Baseline.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-06 | — | draft | Planning intake | Pre-CTO draft triad |
| 2026-12-06 | draft | current / plan-aligned | Planning revalidation of the draft triad | Draft triad mappings (F001→R4; F002→R1, R3; F003→D5, Tasks 4.4–4.5; F004→R6) |
| 2026-12-06 | current | stale | Senior CTO review changed the M002, M003 and M004 mappings (quarantine ledger, security-first triage and expedited fixes, integration-lane promotion) | CTO-refined triad |
| 2026-12-06 | stale | current / plan-aligned | Planning-mode revalidation against the CTO-refined triad and the user's approval of its five recommended decisions | This revision; all four findings re-evaluated, fields normalised to the report contract |
| 2026-12-06 | current | current / plan-aligned | Refresh trigger: Task 0.3 classified the F003 candidates (no exposure; two defects, two stale tests) | F003 *Task 0.3 result*; mappings unchanged |
| 2026-12-11 | current (historical input) | current / plan-aligned | One remaining delivery PR; CI-speed and PostgreSQL reset implementation mapped | Plan §§ 3, 5–7 and 9; final acceptance ledger; no claim that open lanes or budgets passed |

**Refresh triggers:**
- Task 0.3 confirms or rejects an exposure defect: F003.
- The integration baseline reveals a cohort whose protection cannot be carried forward: F001, F002.
- The plan changes the quarantine rule, the aggregate's decision rules or the integration-lane promotion: F002.
- Measured PR duration after promotion exceeds its budget, or the merge-queue fallback is invoked: F004.
- Any change to the expedited-defect rule: F003.

## Planning Handoff
- Workstream: test-suite-restoration
- Status: current
- Reviewed input: December 11 single-replacement plan and ledger, preserving the December 6 approved protection contracts
- Findings and mitigations: IVSD-F001 → IVSD-M001; IVSD-F002 → IVSD-M002; IVSD-F003 → IVSD-M003; IVSD-F004 → IVSD-M004
- Required plan mappings: see the table below and plan § 9
- Escalations required before: none for planning approval; Task 0.3 must complete before `PR-SUITE-TRUTH` implementation
- Refresh triggers: listed in Review Lifecycle

| ID | Scenario / task | Disposition |
|---|---|---|
| IVSD-F001 / M001 | R1.3, R4; § 5.G4; Tasks 3.x, 4.x, 5.x, `QUAL` Phase 1 (mutation drill) | Implement |
| IVSD-F002 / M002 | R1, R3, R7; D1, D4, D6; Tasks 1.1–1.6, 2.5–2.7, `INT` 5.1–5.2 | Implement |
| IVSD-F003 / M003 | D5; Task 0.3; expedited exposure-defect PR; Tasks 4.4, 4.5, 5.1, 5.3 | Implement |
| IVSD-F004 / M004 | R6–R8, D2/D6/D7; `PR-RESTORATION-FINAL` phases 2, 4 and 5; final-head budgets remain open | Implement and verify |
