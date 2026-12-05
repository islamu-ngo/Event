# ISLAMU Event: Pre-Release Core API Contract, I-VSD Planning Report

Last Updated: 2026-12-04

## Review Metadata
- Mode: planning
- Subject: Re-baseline of the paused api-improvement programme into a truthful, correctable and verifiable pre-release core API contract
- Workstream: api-improvement
- Report kind: planning report
- Report status: stale
- Disposition: revalidation-required
- Evidence cutoff: 2026-12-03 (main checkout working tree; audit report; source lines listed under Evidence Reviewed; marked stale on 2026-12-04 after Senior CTO triad refinements)
- Reviewed input: `dev/report/pre-release-api-contract-audit.md`; `dev/active/api-improvement/api-improvement-tasks.md` and `dev/active/api-improvement/api-improvement-plan.md` §3/§9 (final design revalidation); `UserController.cs`; `EventSessionController.cs`; `event/work/workitems.yaml` Epic `EVENT-6855`; `event/work/active-feature-flag-lifecycle.yaml` (`EVENT-6898`)
- Supersedes: none (replaces this report's earlier brief-only draft from the same day)

Final design binding: [plan](../../dev/active/api-improvement/api-improvement-plan.md) §3 and §9, [ledger](../../dev/active/api-improvement/api-improvement-tasks.md) phases 1–8 and the steward decision of December 3. The plan uses these IDs exactly: findings `IVSD-F001` to `IVSD-F004`, mitigations `IVSD-M001` to `IVSD-M004`, requirements R1 to R13, and phases 1 to 8.

---

## Executive Summary

The api-improvement programme was paused. It's being re-baselined as the pre-release core API: the named set of workflows that independent adopters will be invited to build on. The source audit (`dev/report/pre-release-api-contract-audit.md`) is read-only. It found concrete mismatches between what the published contract promises and what the server does. Three serial pull requests carry the work:

- **PR-CATALOG** (phases 1 and 2): fix the contract CI trigger paths, then give every operation a support classification and an identity map.
- **PR-CORE** (phases 3 to 6): bounded actor discovery and picker; correct header contracts on the self user and the membership read; restrictive event filters that fail closed; the draft session `Location` and participation failure contracts.
- **PR-RELEASE** (phases 7 and 8): pinning and availability, qualified against merged and reconciled evidence from the feature-flag pilot `EVENT-6898`; then immutable evidence per supported line and honest, durable notices.

The four findings all come back to one point: a published contract is a promise to people who can't see inside the provider. The contract should say only what's true (`IVSD-F001`). Correcting it must not widen anyone's authority or what they can see (`IVSD-F002`). A failed or uncertain request should tell the person how to recover (`IVSD-F003`). Adopters need continuity they can check for themselves (`IVSD-F004`).

None of the mismatches is a demonstrated security leak. They're contract-truth and recovery defects: a client generated correctly from the project's own schema can send requests the server rejects, or misread what a response means.

The Project Steward sets and funds a specific minimum overlap before the first supported release; no fixed duration is assumed. The clock starts only when a working replacement and migration guide are both available.

Plan-aligned means that the behavioral requirements and named PRs cover each mitigation. It is not assurance of implementation, runtime behavior or public-release approval.

---

## Scope

In scope:

1. Contract CI trigger paths and operation classification (phases 1 and 2).
2. Actor collection bounding and the first-party picker (phase 3).
3. Header contracts on the existing self user write and erasure request, plus the existing authorized membership read (phase 4).
4. Event discovery filters that are requested but unavailable (phase 5).
5. The draft session create `Location` and the participation failure mapping (phase 6).
6. Availability and pinning, qualified against the pilot's merged evidence (phase 7).
7. Immutable supported-line evidence, retirement policy and notices (phase 8).

Out of scope: any new draft persistence or expiry, any new erasure identifier, header or status-reporting surface, any new membership mutation, reimplementing the feature-flag pilot, payment authority (ADR-022), and scholarly or legal rulings.

---

## Claim Boundary

This is I-VSD design reasoning about provider responsibility. It isn't a *fatwa*, a legal opinion, a security certification, a service commitment, or proof that any change works. The audit was read-only and didn't certify all 1,066 operations at runtime. This review read the cited source lines in the main checkout's working tree and ran no build, test or HTTP request. Tracking facts come from local Plane Compose files and weren't checked against remote Plane.

---

## Findings

### `IVSD-F001`: Published Contract Claims Must Match What The Server Serves

**Who is affected and what can go wrong.** Independent adopters and integrators who generate clients from the published schema or read the catalog. Today the schema describes the `If-Match` on `PATCH /api/user/{id}` and the `Idempotency-Key` on `DELETE /api/user` as optional. The actions reject a request without them. Event discovery describes module-dependent and custom-property filters as **silently ignored** when they're disabled, so a client can show results as "matching" a criterion the server never applied. The contract CI watches `nswag.json` and `Clients/EventApiClient.g.cs`, but the real generator files are `nswag.pertag.json` and `Clients/EventApiTagClients.g.cs`. A change to the real files can skip the regeneration gate.

**Provider-controlled decision.** What the schema declares as required, what a filter means when it can't be applied, which operations carry a support promise, and whether CI watches the real artifacts.

**Mechanism.** Phases 1 and 2 fix the trigger paths and give every operation an explicit disposition: supported, preview, or not part of the external contract. Phase 5 makes an explicitly requested restriction that's unavailable fail closed with a documented problem, instead of quietly widening the results. The support catalog promises only what tests and owners back up.

**Ethical reasoning.** *Sidq* (truthfulness) and *amanah* (trusteeship): a published promise is held in trust for people who can't verify it themselves.

**Evidence and limits.** Audit rows "User writes", "Event discovery filters" and "Contract CI". Source: `UserController.cs` lines 271 and 290 (`If-Match` required at runtime) and lines 317 and 330 (UUIDv7 `Idempotency-Key` required). The filter description and CI paths are cited from the audit and weren't re-read here.

### `IVSD-F002`: Correcting The Contract Must Not Widen Authority Or Disclosure

**Who is affected and what can go wrong.** Users, members and tenant organizers. Contract fixes change wire shapes, and a fix can widen authority by accident. One example is a paging change that returns rows outside the caller's scope. Another is a filter change that turns into "union" rather than "narrow". A third is a membership change that adds write paths, or an erasure change that adds headers or identifiers revealing who someone is or what state their request is in. This is a risk to guard against during the change. It isn't a defect the audit observed.

**Provider-controlled decision.** Whether each corrected contract keeps exactly the authority and disclosure the server allows today.

**Mechanism.** Bounded actor collections (phase 3) page only within the existing authorized scope. The membership read `GET /api/user/{userId}/organizations` stays `[Authorize]`, and no membership mutation is added (phase 4). Filters may only narrow results (phase 5). Erasure keeps the existing `Idempotency-Key` request header and the existing authorized receipt, with no new identifier or disclosing header. Availability (phase 7) adds discoverability only, and HAL links stay the only source of action affordances.

**Ethical reasoning.** *Hifz al-'ird* (protection of dignity and privacy) and *'adl* (the same rules for every caller).

**Evidence and limits.** `UserController.cs` lines 235 to 252 (`[Authorize]` membership read, current user resolved before the query). Whether the handler limits `userId` to the caller wasn't traced in this review. The plan's phase 4 tests have to show that the existing authorization is preserved. This review doesn't certify it.

### `IVSD-F003`: Failures And Retries Must Tell People How To Recover

**Who is affected and what can go wrong.** Organizers who create draft sessions or configure participation, and users who request erasure. `POST /api/eventsession/drafts` returns `201 Created`, but its `Location` points to the managed **collection** (`GetManagedEventSessionsByEvent`), not the new draft. A draft might not be visible on public routes, so a client that follows `Location` can't find what it just created. Participation configuration maps a real attachment conflict and onboarding-required failures into the validation category. That tells clients to fix their input when the right move is to refresh, resolve a conflict, or finish onboarding. After a timeout, the person needs to know whether a request took effect and whether it's safe to send it again.

**Provider-controlled decision.** Where `Location` points, which HTTP category each failure gets, and what each retry contract promises.

**Mechanism.** Phase 6 points the `201 Location` at the existing managed item route (`GetManagedEventSessionById`). There's no new draft persistence or expiry. Phase 6 also separates invalid input, stale write, domain conflict and required onboarding using the shared failure-mapping pattern. Phases 4 and 6 document the retry contract for each operation. Erasure keeps its existing asynchronous `202` and the authorized receipt route, and the plan pins what a repeated intent returns.

**Ethical reasoning.** *Rahmah* (mercy) and *ihsan* (excellence): when something fails, the person should still have a way forward.

**Evidence and limits.** `EventSessionController.cs` lines 321 to 324 (collection target) and line 192 (the item route that already exists). `UserController.cs` lines 311 to 338 (`202`, `AcceptedAtRoute(GetPrivacyErasureStatus)`). The participation mapping is cited from the audit.

### `IVSD-F004`: Adopters Need Migration Continuity They Can Verify

**Who is affected and what can go wrong.** Self-hosters and independent adopters who upgrade on their own schedule. Today the breaking-diff policy accepts an API changelog entry as permission to break. That's acceptable before release. After release, it means an old client can break with only a note to explain it. Actor collections advertise `PageNumber` and `PageSize`, but the handler ignores them. An adopter who asks for page two gets the same collection, and a large tenant can't page through it reliably. Availability that changes by tenant or cohort is useful only if the contract says how to discover it and what stays stable.

**Provider-controlled decision.** What a supported line guarantees, how long it lasts, how retirement is announced, and what evidence qualifies a release.

**Mechanism.** Phase 3 makes growing collections genuinely bounded, with deterministic ordering. Phase 7 keeps the existing non-URL versioning (`0.1`, media-type parameter, `api-version`, `X-Api-Version`) and qualifies availability against the **merged and reconciled** `EVENT-6898` pilot evidence. The pilot isn't reimplemented: its accepted contract is a prerequisite for PR-RELEASE. Phase 8 archives the released OpenAPI, the generated client, examples and the catalog for each supported line. It tests the unchanged old client against new candidates, and it publishes `Deprecation` notices with a migration link. A `Sunset` header is added only when there's a real date.

**Ethical reasoning.** *Amanah* and *'adl*: adopters should get continuity they can check, not continuity they have to take on trust.

**Evidence and limits.** Audit rows "Actor discovery" and "Contract CI", and sections 3, 5 and 6. In the local tracking file, `EVENT-6898` is In Progress. It isn't merged, so PR-RELEASE can't be qualified yet.

---

## Recommendations

| Finding | Mitigation | Plan requirements |
|---|---|---|
| `IVSD-F001` | `IVSD-M001`: CI watches the real generator artifacts; every operation has an explicit disposition; schema-required headers match runtime; unavailable restrictive filters fail closed; support claims need evidence | R1, R4, R8 |
| `IVSD-F002` | `IVSD-M002`: every correction keeps today's authority and disclosure; membership stays an authorized read with no new mutations; erasure adds no new identifiers or disclosing headers; availability adds discovery, not authority | R2, R6, R10 |
| `IVSD-F003` | `IVSD-M003`: `201 Location` targets the existing managed item; failures are categorized by recovery action; retry contracts are published per operation; erasure keeps its existing `202` and authorized receipt | R5, R7, R9, R10 |
| `IVSD-F004` | `IVSD-M004`: bounded, deterministic collections; pins on the existing versioning; release qualification on merged and reconciled pilot evidence; immutable supported-line baselines; durable notices; the support window waits for steward approval | R3, R11, R12, R13 |

Rejected alternatives:
- Freezing all 1,066 operations equally. The audit recommends a named supported core instead.
- Introducing `/api/v1` URLs. The existing non-URL versioning is kept.
- Reimplementing pilot availability inside this programme. PR-RELEASE depends on the pilot's accepted evidence instead.
- Assuming a fixed retirement window rather than requiring an explicit funded steward commitment.

---

## Stakeholders

Independent adopters and integrators, self-hosting operators, organizers, users requesting erasure, tenant members, the Project Steward (support window and capacity), and maintainers of supported lines.

## I-VSD Principles And Domains

*Sidq* and *amanah* (`IVSD-F001`, `IVSD-F004`), *hifz al-'ird* and *'adl* (`IVSD-F002`), *rahmah* and *ihsan* (`IVSD-F003`). Domains: API contracts, privacy, UX and defaults, release governance.

## Validation Gaps

- The plan file doesn't exist yet. R1 to R13 were checked against the task ledger only, and the ledger's trace table still uses the short IDs `IVSD-F01` to `F04` with different phase groupings. The parent will align it.
- The membership handler's subject check, the participation mapper and the filter description weren't re-read in source.
- No runtime evidence. Every mechanism above describes planned behavior.

## Escalation Needed

- **Before release:** the Project Steward chooses and funds a specific overlap before first supported publication; without that evidence the release is blocked.
- **Before implementation:** route the plan back here if it adds draft persistence, erasure identifiers or disclosing headers, or membership mutations, or if it widens any authorized scope.
- **Before PR-RELEASE qualification:** `EVENT-6898` must be merged and reconciled.

## Evidence Reviewed

- `dev/report/pre-release-api-contract-audit.md` (sections 1, 3, 5 and 6).
- `src/Explore.API/Controllers/UserController.cs`: lines 235 to 252, 271, 290, 311 to 338.
- `src/Explore.API/Controllers/EventSessionController.cs`: lines 192 and 321 to 324.
- `dev/active/api-improvement/api-improvement-tasks.md`: requirement trace and PR registry.
- `event/work/workitems.yaml` and `event/.plane/state.json`: `EVENT-6855`.
- `event/work/active-feature-flag-lifecycle.yaml`: `EVENT-6898`.

## Missing Evidence

The plan file, the handler-level authorization trace for membership, the participation failure mapper, the actor handler, CI workflow files, the pilot's merged evidence, and remote Plane state.

## Context Inventory

I-VSD report contract v1, the integration contract (planning mode), and the plane-compose plan-tracking protocol.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-03 | none | draft | Initial binding from the brief | Brief and local tracking files |
| 2026-12-03 | draft | draft | Correction against the audit and source; claims that rested on the brief alone were removed | Audit report, cited source lines, task ledger |

| 2026-12-03 | draft | current | Plan-aligned; all four mitigation mappings reviewed against R1–R13 and the PR ledger; no operational certification | Root triad and steward intake |
| 2026-12-04 | current | stale | Senior CTO review unified Waves 1–3 into 5 PR scopes (Phases 1–14, `R1`–`R20`): erasure receipt non-storage + `409 privacy_erasure_request_conflict`, canonical plural `kebab-case` URLs & `/api/users/me/...`, `ProfileCollectionAdmissionMiddleware` self-route binding, synchronized BFF/middleware route matchers (`WB-6`), strong `ETag`↔`If-Match` parity (`WB-7`), platform-wide `CommandFailurePolicy` (`400`/`404`/`409`/`412`/`422`), wire envelope & `camelCase` query normalization, Swashbuckle decommissioning + 3-doc native OpenAPI isolation (`WB-8`), `GET /api` discovery, and IETF rate-limit headers | Updated root triad (`dev/active/api-improvement/`) |

**Refresh and revalidation.** On December 3 the original Wave 1 plan and ledger were revalidated in planning mode. On December 4 the Senior CTO review expanded and unified Waves 1–3 across 5 PR scopes (`R1`–`R20`, Phases 1–14) with material privacy, routing, BFF, ETag, error-contract, envelope, OpenAPI-isolation, and rate-limit changes and marked this report `stale`; run planning-mode I-VSD revalidation against the refined triad before implementation starts. Changing only `Last Updated` never makes it current.

## Planning Handoff
- Workstream: api-improvement
- Status: stale / revalidation-required
- Reviewed input: pre-release API audit; plan §3 and §9, task ledger, and the explicit steward-sets-window decision (prior to 2026-12-04 Waves 1–3 unified CTO expansion).
- Findings and mitigations: IVSD-F001 -> IVSD-M001; IVSD-F002 -> IVSD-M002; IVSD-F003 -> IVSD-M003; IVSD-F004 -> IVSD-M004
- Required plan mappings (to revalidate against expanded triad): M001 -> R1, R4, R8, R15, R16, R17, R18, R20; M002 -> R2, R6, R10, R14, R17, R19; M003 -> R5, R7, R9, R10, R15, R19; M004 -> R3, R11, R12, R13, R14, R17, R18, R20
- Escalations required before: implementation (planning-mode I-VSD revalidation of the 5-PR Waves 1–3 triad; any added draft persistence, erasure identifier or disclosing header, membership mutation, weakened BFF/onboarding/auth route guard, or widened scope); release (steward approval of the support window; merged and reconciled `EVENT-6898` evidence)
- Refresh triggers: changes to PR scopes or phases; support classes, audience splits, or the window; URL hierarchy & BFF route matchers; collection bounds, filter semantics, membership or erasure contracts; strong ETag, `Location`, wire envelopes, query parameters, rate-limit headers, or failure mappings; pinning, availability or notice durability; the pilot dependency
