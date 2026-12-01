# ISLAMU Event — Feature Flag Lifecycle & Payments Organizer-Onboarding Pilot — I-VSD Planning Report

Last Updated: 2026-12-01

## Review Metadata
- Mode: planning
- Subject: Feature flag taxonomy, lifecycle, governance and graduation for ISLAMU Event, delivered pilot-first by gating only the start of organizer Stripe Connect payment onboarding
- Workstream: feature-flag-lifecycle
- Report kind: planning report
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-01 (payment authority clarification; no new runtime evidence)
- Reviewed input: `develop` (`1c8ad8cb1c`); `dev/report/feature-flags-strategy-and-lifecycle-report.md`; ADR-022; `EventTicketingController` and `OrganizerPaymentConnectionLinkPolicy` source; plan `dev/active/feature-flag-lifecycle/feature-flag-lifecycle-plan.md` (requirements R1–R9, §5–§9) the rewritten ledger `feature-flag-lifecycle-tasks.md` (read in full), and the resume context `feature-flag-lifecycle-context.md`. All three triad files and the source report existed when the links were checked.
- Supersedes: none (revises the 2026-11-29 initial draft of this same report)

---

## Executive Summary

ISLAMU Event already has working feature-flag primitives (an OpenFeature adapter, a four-key client flag registry, one authenticated hydration endpoint) but no taxonomy, owner, removal date, audit trail or graduation discipline. It also already has a live paid-event workflow: organizers start Stripe Connect onboarding through `EventTicketingController` and a server-authored HAL link. The maintainer chose to adopt the lifecycle report **pilot-first**. The pilot is not a general "payments" switch and not a new controller. It is a release gate on one operation: whether an authorized organizer may **start** new payment onboarding.

This revalidation read the written plan against the first draft and corrected the draft's factual errors. The draft had described the organizer-connection resource as hypothetical and the payment context as an open question. The repository already contains `EventTicketingController` (route `api/events/{eventId}/ticketing/payment-connection`, `[Authorize]`, classified `Authenticated`) and `OrganizerPaymentConnectionLinkPolicy`, which emits the self link and a start-onboarding link that requires the `ManagePaidEventCommerce` permission at event and tenant scope. ADR-022 (read in full this pass) fixes `OrganizerDirect`, direct charges in the organizer's connected-account context, no administrator fallback merchant, immutable historical recipient snapshots, onboarding return URLs as navigation only, and provider truth through signed webhooks and reconciliation. Paid-event commerce is Tier 0 under the governing intent; that is settled and is not an open question in this report.

Against that corrected baseline, the plan's nine requirements address the four findings. R3 narrows only the start action when the gate is off. R4 leaves existing status reads, return and refresh navigation, reconciliation and webhook processing untouched. R5 makes client flag values discovery hints that never gate an action, because the server alone offers the action through its HAL link. R8 allows automation only to narrow under a rollback rule a human authorized beforehand. R9 removes only the temporary release gate and keeps history and permanent controls. The rewritten task ledger carries the same boundaries: Phase 2 tests a disabled stale start, an authorized status read and late provider evidence after disable; Phase 3 renders actions from HAL and clears stale client state; Phase 5 limits automation to a pre-authorized narrowing; Phase 6 removes only the temporary gate. All four triad links resolve. No approval is claimed or implied here; the plan, ledger and context all record user approval as still awaited, and CTO review as not done.

Status meaning: `current` with `plan-aligned` means the plan, ledger and context address the mapped findings as written on 2026-11-29. It does not mean the pilot works, passes tests, has a CTO review, or is approved to implement or enable. Any refresh trigger below makes this report `stale` until it is revalidated.

---

## Scope

In scope for provider-responsibility evaluation:

1. **Flag model and catalog.** Temporary versus permanent lifetimes, atomic granularity, owner, removal date, default and client visibility, and configuration-seeded local evaluation so self-hosters opt in.
2. **The pilot capability.** Admission of a **new** organizer payment onboarding start (`POST .../payment-connection/onboarding`) and the discovery of that action. Reading payment-connection status, onboarding return and refresh navigation, reconciliation, signed webhook intake, checkout, refunds and payouts are explicitly not gated by this pilot.
3. **Rollout and exposure.** Deterministic tenant-level cohorts, opt-in by self-host policy, and what the client payload may reveal.
4. **Post-pilot governance (`PR-CONTROL`).** Durable, attributable, authorized flag changes and bounded automation.
5. **Graduation (`PR-GRADUATE`).** Removal of the temporary release gate after one full clean release cycle.

Out of scope: any other payments flag, runtime agent toggling of Tier 0 capabilities, a hosted flag vendor, and scholarly or legal rulings (governed by ADR-022 through ADR-024 and the paid-event payments consultation).

---

## Claim Boundary

This is I-VSD design reasoning about provider responsibility. It is not a *fatwa*, a legal opinion, a Stripe approval, a security certification, or proof that any code, test or operational control exists. Statements about the repository reflect `develop` at `1c8ad8cb1c` as read on 2026-11-29. The lifecycle report's industry evidence was not re-verified here. No build, test or runtime exercise was performed, and the planned flag infrastructure does not yet exist. Where this report relies on the plan's own source-grounding table (for example, the plan's statement that no production call to `LoadFlagsAsync` was found), it says so and does not claim to have re-derived it.

---

## Findings

### `IVSD-F001`: A Flag Mistaken For Authorization Lets An Unpermitted Start Through

**Who is affected and what can go wrong.** Organizers, attendees and the instance operator. If the gate were the only thing standing between a caller and onboarding, an organizer from another tenant, an actor without paid-commerce permission, or a caller using a stale link or a direct non-HTTP command could reach onboarding. The risk is subtle because a flag looks like a safety control, so reviewers may stop asking the real authorization question.

**Provider-controlled decision.** Whether flag state may grant, widen or substitute for authorization. The provider controls that boundary; organizers do not.

**Mechanism.** The start operation already has its authorization path. `EventTicketingController` is `[Authorize]` with `EndpointClassification(Authenticated)`. The start-onboarding link is emitted by `OrganizerPaymentConnectionLinkPolicy`, which requires `AuthorizationActions.Events.ManagePaidEventCommerce` against the event resource with the tenant scope and typed `EventAuthorizationFacts` (organizer and actor identities). This matches ADR-022: the event organizer actor is the commercial authority, `OrganizerDirect` binds charges to that actor's connected account, and no tenant-admin or instance-admin fallback merchant exists. A rollout decision is therefore an additional **restriction** on top of this path. `GET /api/features/my-flags` is authenticated but evaluates without passing tenant or user context, so authentication there is not targeting. The plan's R3 states the controlling contract: availability may narrow but never grant authorization; a disabled start is indistinguishable from unavailable functionality; direct non-HTTP callers obey the same admission rule; anonymous and cross-tenant callers learn nothing about the target.

**Ethical reasoning.** *Amanah* (trusteeship): authority over a path that leads to a merchant account must not be hidden behind an availability switch. *Adl* (fairness): the same server-side rules apply to every cohort.

**Evidence and limits.** Read this pass: `EventTicketingController` (attributes, route, `GetPaymentConnection`, `StartPaymentOnboarding`, return and refresh handlers), `OrganizerPaymentConnectionLinkPolicy`, ADR-022. Not independently verified: the command-handler authorization body and the Cerbos policy set; the plan cites them, and enforcement is proven only when the plan's tests run.

### `IVSD-F002`: Switching Starts Off Must Not Strand Organizers Or Rewrite Money Authority

**Who is affected and what can go wrong.** Organizers who already hold or are mid-way through a Stripe Connect connection, and buyers whose future payments depend on that account. If "off" hid the status, blocked return and refresh navigation, or shut down reconciliation and webhook processing, an organizer's real Stripe state would become invisible and unrecoverable, and delayed provider evidence could be dropped. If re-enabling created a second account or changed the historical merchant, money authority would be rewritten.

**Provider-controlled decision.** What "off" does to existing state, and whether recovery is a defined path.

**Mechanism.** ADR-022 settles the invariants: an onboarding return URL is navigation only; readiness comes from account retrieval, capabilities and reconciliation; duplicate, delayed and out-of-order provider evidence is normal input and must be idempotent or reconciled; historical recipient, country, currency, profile and policy snapshots are immutable; connected-account replacement affects only future publication and payment. The plan's R4 applies this to the flag: an admitted start may finish and reconcile; duplicate or late evidence creates no second account and does not change the historical recipient; with the gate off an authorized organizer can still inspect status; checkout, refunds, payouts and inbox processing are not switched by this key. `OrganizerPaymentReadinessReconciliationService` and `StripeConnectIncomingWebhookHandler` have owners independent of the start operation (per the plan's evidence table; the lifecycle report's suggestion to switch reconciliation off with onboarding is rejected by the plan). R9 keeps this property through graduation: removing the temporary gate must leave behavior unconditional and history intact.

**Ethical reasoning.** *Amanah* and *Sidq* (truthfulness): the provider must not present a capability as gone while obligations created under it exist. *Rahma*: organizers who relied on the feature are not abandoned.

**Evidence and limits.** Read: ADR-022 in full; the controller's return and refresh handlers; plan R4 and §5. Not read this pass: ADR-023, ADR-024, `docs/internal/PAYMENTS.md` and the paid-event payments consultation. Recovery behavior is a plan obligation and an untested one until its scenarios run.

### `IVSD-F003`: Cohorts, Client Hints And A Stale UI Can Expose Membership, Treat Organizers Unequally, Or Offer A Dead Action

**Who is affected and what can go wrong.** Organizers inside and outside a rollout cohort, self-hosters, and anyone reading the client flag payload. Three problems share one mechanism.

1. **Privacy.** Targeting dimensions include tenant. If rules, user lists or identifiers reach the client, the payload reveals who is in a test group.
2. **Fairness.** Percentage buckets can systematically favor or exclude tenants without a stated reason.
3. **Stale or wrong UI.** The client's flag dictionary is a hint. Per the plan's source-grounding, hydration failure does not clear a previously populated dictionary, and no production call to `LoadFlagsAsync` was found. A positive hint left over from a previous session or tenant could show an action the server will refuse, or hide one it would allow.

**Provider-controlled decision.** What the client may know, how cohorts are chosen and disclosed, and which side is authoritative.

**Mechanism.** The action is offered only by the server: `OrganizerPaymentConnectionLinkPolicy` emits the start-onboarding link, so, per AGENTS rule 6 and the HAL rules, that link's presence is the single source of truth for the affordance. The plan's R5 states it directly: the client receives only public decision results; only the server may offer the start action; client hints **never gate actions**. A client boolean is discovery only (for example, whether to look for the link). When the authorized start link is absent, neither keyboard nor pointer can start from Studio, and direct navigation cannot bypass R3. The plan also requires discarding late responses by identity and tenant generation, clearing positive state on failure or scope change, and private no-store responses. For cohorts, R2 requires a deterministic, stable tenant-level assignment from a trusted self-host policy, deny precedence, no browser attributes, email or religious attributes, and golden vectors across instances. HAL link policies are synchronous, so the plan requires precomputed facts instead of a blocking flag lookup there.

**Ethical reasoning.** *Sirr* (privacy): cohort membership is information about people and organizations. *Adl*: cohorts need stated, defensible criteria; self-hosters opt in by configuration. *Sidq*: the interface must not promise what the server refuses.

**Evidence and limits.** Read: `FeaturesController`; plan R2, R5 and §5. The statements about hydration behavior and the missing production call site come from the plan's evidence table and were not independently re-searched. Cohort fairness cannot be judged until a real cohort exists.

### `IVSD-F004`: Automation May Detect And Narrow, But A Named Human Keeps The Decision

**Who is affected and what can go wrong.** The maintainer and organizers. If automation could enable, widen or delete a payment-onboarding gate without an identifiable approver, nobody would be answerable; if toggles left no audit record, an incident could not be reconstructed; if graduation deleted audit or decision history along with the gate, accountability would be erased.

**Provider-controlled decision.** Who may change or remove flag state, how it is recorded, and what automation may do alone.

**Mechanism.** The plan fixes the boundaries. In the pilot, state changes are deployment or configuration changes by an identified operator; there is no runtime writer yet, so there is no un-audited toggle (R6, §7). `PR-CONTROL` (R7, R8) then adds durable, versioned, idempotent, attributable changes. R8 limits automation: an allowlisted alarm may only **narrow** the approved capability, once, under a rollback rule a human authorized beforehand, and it may never broaden; without approval for the exact Tier 0 change it alerts or proposes only; an agent cannot approve its own proposal or restore production after an alarm; unapproved, stale or flapping signals are rejected or held with an auditable reason. R9 requires a human to approve a dedicated removal after one full release cycle at 100% with agreed SLOs and no attributable Sev-1/Sev-2; it removes the temporary release gate, its configuration and its off-path tests only, keeps the permanent safety control and immutable audit history, and searches active executable and configuration references only, so historical ADRs, changelog and audit evidence remain truthful.

**Ethical reasoning.** *Amanah* and *Shura*: authority over a money-adjacent capability needs an answerable steward and reviewable decisions. *Israf*: unbounded flags and stale gates are waste, hence the flag budget.

**Evidence and limits.** Read: plan R7–R9, §5, §7, §8. Not verified: that any of the control surface exists (it does not). The rewritten ledger names the permanent consumer for `PR-CONTROL` as the shared new-AI-work admission ceiling (Phase 5, packet 5A), not a payments capability, with narrowing-only rollback and no ability to enable an otherwise forbidden AI use. AI consent and disclosure concerns are outside this report's evidence; the plan's §9 requires renewed intake if AI approval changes. The ledger tags I-VSD IDs on Phase 1 and Phase 2 packets only; plan §9 is the full mapping authority.

### Finding Index

| ID | Lifecycle | Severity | Claim type | Principle / Domain | Stakeholder | Provider-controlled decision | Evidence | Validation | Mitigation | Plan requirements |
|---|---|---|---|---|---|---|---|---|---|---|
| `IVSD-F001` | open | High | Trust / authorization boundary | Amanah, Adl; authorization, Tier 0 payments | Organizers, attendees, operator | Whether flag state can grant or substitute for authorization | Controller, link policy, ADR-022 read | Source read; no runtime test | `IVSD-M001` | R2, R3, R7 |
| `IVSD-F002` | open | High | Obligations / recovery | Amanah, Sidq, Rahma; payments, data integrity | Organizers, buyers | What "off" does to existing status, navigation, reconciliation and recipient snapshots | ADR-022 read; plan R4, R9 | Source read; ADR-023/024 and PAYMENTS.md not read | `IVSD-M002` | R4, R6, R9 |
| `IVSD-F003` | open | Medium | Privacy / fairness / UI truthfulness | Sirr, Adl, Sidq; privacy, HAL | Organizers, self-hosters | Client payload, cohort criteria, authoritative side | Controller, link policy; plan R2, R5 | Source read; hydration claims from plan | `IVSD-M003` | R1, R2, R5, R6 |
| `IVSD-F004` | open | Medium | Accountability / automation | Amanah, Shura, Israf; governance | Maintainer, organizers | Who may change or remove a flag; what automation may do alone | Plan R7–R9, §5, §7, §8 | Plan read; no control surface exists | `IVSD-M004` | R1, R6, R7, R8, R9 |

---

## Recommendations

- **`IVSD-M001`: Flags narrow availability, never grant permission, and apply to the start only.** Gate only the admission of a new onboarding start (HTTP, native command and HAL link). Keep the existing `ManagePaidEventCommerce` event-scope authorization and the typed facts in force; the gate adds a restriction. Off-state start returns normal not-found problem details with no onboarding URL, no new account operation and no provider-side creation. Use a trusted tenant identifier rather than an empty or default wildcard, and fail closed when scope or policy authority is missing. Prove it with a boundary-coverage test across HTTP, native command and stale link. *Trade-off:* a second check beside normal authorization. *Cannot rule out:* a future gated path someone forgets, which the coverage test addresses.

- **`IVSD-M002`: "Off" stops new starts only and preserves everything else.** Leave status reads, onboarding return and refresh navigation, reconciliation, signed webhook intake, checkout, refunds and payouts unaffected. An already admitted start may complete and reconcile idempotently, with no second account and no change to a historical recipient. Re-enabling must not replay a stale operation to obtain a fresh onboarding link. Graduation removes only the temporary gate, never history. Provide an operator runbook for restore-to-dark that verifies every serving replica and drains accepted work, and never roll back to an older ungated binary that reopens admission. *Trade-off:* off is not a clean reset. *Cannot rule out:* provider-side drift, which existing reconciliation handles.

- **`IVSD-M003`: The server alone offers the action; client values are hints.** The start action appears only through the server-authored HAL link; a client flag value never enables or gates an action, and a missing link disables Studio's start for both keyboard and pointer. Keep the client payload to public decision booleans derived from the catalog, discard late responses on identity or tenant change, clear positive state on failure or scope change, and send private no-store responses. Choose cohorts by deterministic tenant-level assignment from a trusted self-host policy, opt-in and off by default, with no sensitive attributes and a stated criterion. Keep telemetry free of tenant or user identifiers that would reveal cohorts. *Trade-off:* a short window of hint staleness remains possible. *Cannot rule out:* operator opt-in favoring tenants the operator trusts, acceptable only if disclosed.

- **`IVSD-M004`: Humans decide; automation only narrows under pre-authorized rules.** Require owner, removal date, safety fallback and review policy at registration. In the pilot, change state only through operator configuration with no runtime writer. In `PR-CONTROL`, record actor, UTC time, old and new revision and value, and reason for every change; allow an allowlisted alarm to narrow once under a rollback rule a human authorized in advance; never broaden, never self-approve, never restore after an alarm, and alert or propose only for Tier 0 changes lacking exact approval. In `PR-GRADUATE`, a human approves a dedicated removal after one full clean release cycle at 100%, removing the temporary gate, key, configuration, public projection and off-path tests, and keeping the permanent safety control and immutable audit and decision history. *Trade-off:* slower than full automation. *Cannot rule out:* approval without reading, which review discipline addresses.

**Rejected alternatives.** (a) A single `payments-enabled` flag or gating the whole ticketing controller and worker: rejected because it strands unrelated ticket flows and accepted work; the plan restricts only new onboarding admission. (b) A hosted flag service from day one: rejected because it makes self-hosted release depend on a vendor; the OpenFeature seam is kept. (c) Startup-only booleans forever: acceptable for the pilot, but unable to promise bounded live rollback across replicas, hence `PR-CONTROL`. (d) Arbitrary agent access to provider writes: rejected for lack of authority, audit atomicity and flapping protection. (e) No flags: rejected because it removes the kill switch and staged exposure.

---

## Common Overlooked Failures And Outcomes

| Overlooked failure | Possible bad outcome | Provider question | Responsible outcome |
|---|---|---|---|
| Treating the flag as the access check | Unpermitted start through a direct command or stale link | Does every gated boundary also run normal authorization? | Gate narrows; `ManagePaidEventCommerce` still decides |
| Gating more than the start | Organizer cannot see an existing account; late provider evidence is dropped | What exactly does "off" block? | Only new starts; status, navigation, reconciliation and webhooks continue |
| Re-enable replays an old operation | A fresh onboarding link or second account for an already-served organizer | Is re-enable idempotent against existing operations? | An admitted operation finishes once; later callers cannot replay it |
| Client hint treated as permission | A button appears that the server refuses, or an action is wrongly hidden | Which side is authoritative? | The server's HAL link alone; hints never gate |
| Stale client state across tenant or session | Previous actor's positive hint remains | What clears client state? | Generation check, clear on failure or scope change |
| Cohort data in the payload or logs | Membership of a test group becomes visible | What does the client need? | Public decision booleans only; no tenant or user identifiers in telemetry |
| Graduation deletes history | Audit evidence and decision trail lost | What does removal delete? | Only the temporary gate; history and permanent controls remain |
| Automation widens or self-approves | No one answerable for a money-adjacent change | Who authorized the rule? | Pre-authorized narrowing only; humans approve everything else |

---

## Stakeholders

- **Organizers** (pilot users): need status visibility and a truthful, recoverable onboarding path; their historical recipient must never change.
- **Buyers and attendees**: not exposed by the pilot, but protected by ADR-022's immutable snapshots and provider-truth rules.
- **Self-hosting instance operators**: opt in by configuration, own incident restore-to-dark, and need a runbook.
- **Maintainer (provider steward)**: accountable for flag decisions, the flag budget, approvals and graduation.
- **Contributors and AI agents**: may detect staleness, propose diffs and, in `PR-CONTROL`, narrow under pre-authorized rules; may not decide.
- **Stripe (external provider)**: its connected-account state is provider truth; local flags never override it.

---

## I-VSD Principles And Domains

| Principle (as used in prior ISLAMU Event reports) | Where it applies here |
|---|---|
| *Amanah* (trusteeship) | `F001`, `F002`, `F004`: authority over a path to a merchant account is a trust |
| *Sidq* (truthfulness) | `F002`, `F003`: status and UI must not promise or hide what the server does |
| *Sirr* (privacy) | `F003`: cohort and targeting data stay off the client and out of telemetry |
| *Adl* (fairness) | `F001`, `F003`: same server rules for every cohort; stated criteria |
| *Rahma* (care for those relying on the service) | `F002`: organizers with existing obligations are not abandoned |
| *Shura* (accountable consultation) and *Israf* (waste) | `F004`: reviewable decisions, flag budget |

Domains: Tier 0 paid-ticketing commerce, authorization and tenancy, privacy and telemetry, HAL affordances, release engineering, agentic governance. This mapping is design reasoning, not a scholarly ruling.

---

## Validation Gaps

- No implementation of the flag catalog, admission gate, control surface or rollout exists; every mitigation is a planned obligation, not an observed control.
- ADR-023, ADR-024, `docs/internal/PAYMENTS.md` and the paid-event payments consultation were not read.
- The command-handler authorization body, Cerbos policy set and reconciliation service source were not read by this review; they are cited from the plan.
- The plan's hydration claims (no production `LoadFlagsAsync` call, failure not clearing state) were not independently re-searched.
- The ledger tags I-VSD IDs only on the Phase 1 (`001,003,004`) and Phase 2 (`001,002`) packets; Phases 3–6 rely on plan §9 for the finding mapping. This is a traceability convenience gap, not a contradiction.
- The AI-assistant availability consumer chosen for `PR-CONTROL` was not reviewed for consent or disclosure behavior; the ledger's own text limits it to narrowing.
- Cohort fairness cannot be assessed until a real cohort is defined; no organizer or self-hoster validation has occurred.

---

## Escalation Needed

- **Before planning approval:** the maintainer's approval of the plan (the plan records it as awaited; this report grants none) and the existence of the triad context file.
- **Before `PR-PILOT` implementation:** none new beyond plan approval; Tier 0 treatment of the paid-ticketing subset is settled, and the pilot cohort is deterministic tenant-level opt-in by trusted self-host policy.
- **Before `PR-CONTROL`:** the maintainer must name which rollback rules an alarm may execute without a human present, and who authorizes them; the ledger also requires resolving the approved alarm receiver, the signed machine identity and the shared new-AI-work admission owner at readiness. Any change to AI approval or consent behavior requires renewed intake (plan §9).
- **Before release or enablement:** Stripe configuration evidence, legal and Islamic-finance review where applicable, and owned incident operations remain governed by ADR-022 through ADR-024; the pilot substitutes for none of them.
- **Before `PR-GRADUATE`:** evidence of one full clean release cycle at 100% and a human removal decision.

---

## Evidence Reviewed

- `dev/report/feature-flags-strategy-and-lifecycle-report.md` (sections 2.5, 3, 4.3, 5, 6, 7, 8, 10, 11, 12, 13, Appendix A).
- `docs/internal/adr/ADR-022-paid-event-commerce-and-stripe-connect.md` (read in full).
- `src/Explore.API/Controllers/EventTicketingController.cs` (class attributes, route, payment-connection and onboarding handlers; route and attribute lines read, handler bodies not read).
- `src/Explore.API/Hateoas/Policies/OrganizerPaymentConnectionLinkPolicy.cs` (read in full).
- `src/Explore.API/Controllers/FeaturesController.cs`, `src/Explore.Application/Contracts/Services/IFeatureFlagService.cs`, and existence of `OpenFeatureFlagService.cs`, `FeatureStateContainer.cs`, `FeatureFlagClientService.cs`, `ApiHostServiceCollectionExtensions.cs` at `1c8ad8cb1c`.
- `dev/active/feature-flag-lifecycle/feature-flag-lifecycle-plan.md`, the rewritten `feature-flag-lifecycle-tasks.md` and `feature-flag-lifecycle-context.md` (all read; the context file was read through its resume and boundary sections and its research register).
- `.agents/contract/intents.yaml` entry `registration-data-collection` and rules `payments-commerce`, `api-hateoas`, `work-criticality-matrix`.
- I-VSD `report-contract.md`, `integration-contract.md`, `report-templates.md`, `reader-first-reports.md`.

---

## Missing Evidence

- ADR-023, ADR-024, `docs/internal/PAYMENTS.md` and the paid-event payments consultation.
- The bodies of `CreateOrganizerPaymentOnboardingLinkCommand` handling, `OrganizerPaymentReadinessReconciliationService` and `StripeConnectIncomingWebhookHandler`.
- Any implementation, test run, rollout record or operator runbook for the pilot.

---

## Context Inventory

- **Maintainer decisions recorded:** pilot-first scope; `PR-PILOT` covers R1–R6 (catalog and configuration, organizer admission, Studio and rollout); `PR-CONTROL` covers R7–R8 after the pilot; `PR-GRADUATE` covers R9 after one full clean release cycle; Tier 0 treatment of paid ticketing is not in question; no programme-specific verification override.
- **Reviewed base:** `develop` at `1c8ad8cb1c`. The working tree held unrelated uncommitted agent-context changes this report does not depend on.
- **Triad:** [plan](../../dev/active/feature-flag-lifecycle/feature-flag-lifecycle-plan.md) · [context](../../dev/active/feature-flag-lifecycle/feature-flag-lifecycle-context.md) · [tasks](../../dev/active/feature-flag-lifecycle/feature-flag-lifecycle-tasks.md).
- **Source report:** [Feature Flags Strategy & Lifecycle Report](../../dev/report/feature-flags-strategy-and-lifecycle-report.md).
- **Correction history:** the initial draft called the organizer-connection resource hypothetical and left Tier 0 treatment open; both were wrong and are fixed here.

---

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-11-29 | none | draft | Initial planning intake for the pilot-first flag lifecycle programme | `develop` `1c8ad8cb1c`; lifecycle report revision 2026-11-29 |
| 2026-11-29 | draft | draft | Revalidation against the written plan (R1–R9); factual corrections for `EventTicketingController`, `OrganizerPaymentConnectionLinkPolicy`, ADR-022, R3/R4 scope, client hints, R8 and R9 | Plan, ADR-022 and source read this date; status held at `draft` because the triad context file did not yet exist and the ledger was being rewritten |
| 2026-11-29 | draft | current | Triad complete: plan, rewritten ledger and context all exist and every report link resolves; ledger re-read in full; mappings re-checked against R1–R9 | Plan §9 mapping, ledger Phases 1–6, context resume pointer; disposition `plan-aligned` |

---

## Planning Handoff

Revalidated December 1 against the [revised authority scenarios](../../dev/active/feature-flag-lifecycle/feature-flag-lifecycle-plan.md#authority-scenarios). For IVSD-F001/M001, operator selection of a tenant is neither consent to offer paid events nor permission for an individual organizer. Tasks 2.1–2.2 require the free-only case before release, and task 6.2 keeps that denial after graduation. For IVSD-F004/M004, tasks 1.2 and 4.1 distinguish deployment access from the later scoped grant: an instance-admin login alone is insufficient in either phase. The assessment remains plan-aligned, not evidence that these protections have shipped.
- Workstream: feature-flag-lifecycle
- Status: current
- Reviewed input: `develop` `1c8ad8cb1c`; plan R1–R9 (§3, §5–§9); rewritten ledger Phases 1–6; context; ADR-022; controller and link policy source
- Findings and mitigations: `IVSD-F001` -> `IVSD-M001`; `IVSD-F002` -> `IVSD-M002`; `IVSD-F003` -> `IVSD-M003`; `IVSD-F004` -> `IVSD-M004`
- Required plan mappings (revalidated against plan §9 and R1–R9): `IVSD-F001`/`M001` -> R2, R3 (PR-PILOT phases 1–2) and R7 (PR-CONTROL phase 4); `IVSD-F002`/`M002` -> R4 (PR-PILOT phase 2) and R9 (PR-GRADUATE phase 6); `IVSD-F003`/`M003` -> R2, R5, R6 (PR-PILOT phases 1 and 3) and R7 (PR-CONTROL phase 4); `IVSD-F004`/`M004` -> R1, R6 (PR-PILOT), R7, R8 (PR-CONTROL phases 4–5), R9 (PR-GRADUATE). R3 is limited to the start action; R4 leaves status, return and refresh navigation, reconciliation and webhooks untouched; R5 makes client values hints only; R8 permits only pre-authorized narrowing; R9 removes only the temporary gate.
- Escalations required before: implementation (maintainer approval of the plan; CTO review not done); PR-CONTROL (authorized rollback rules, alarm receiver, signed machine identity, AI admission owner); release or enablement (ADR-022 to ADR-024 reviews); PR-GRADUATE (clean release cycle evidence)
- Refresh triggers: any change to which operation the pilot gates; choosing a different permanent consumer than the new-AI-work admission ceiling, or any change to AI consent or approval behavior; any gate on status reads, navigation, reconciliation, webhooks, checkout, refunds or payouts; a client value gating an action; adding targeting data to the client payload; any runtime writer or agent write path; automation that broadens or restores; graduation deleting history or a permanent control; changes to merchant authority or recipient snapshots; a mitigation, gate or task mapped from an `IVSD-*` ID changing
