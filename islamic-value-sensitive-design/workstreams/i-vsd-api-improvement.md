# ISLAMU Event: Pre-Release Core API Contract, I-VSD Planning Report

Last Updated: 2026-12-05

## Review Metadata
- Mode: planning
- Subject: Re-baseline of the paused api-improvement programme into a truthful, correctable and verifiable pre-release core API contract
- Workstream: api-improvement
- Report kind: planning report
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-05 (planning triad as unified by the 2026-12-04 Senior CTO review; `develop` commits `cead6dcf1d`..`f57262b7bf` delivering `PR-FOUNDATION`; source lines listed under Evidence Reviewed)
- Reviewed input: `dev/active/api-improvement/api-improvement-plan.md` §3 (`R1`–`R20`), §6 (3 PR scopes since the 2026-12-05 re-scope, previously 5; Phases 1–14), §9.1–§9.2, §10, §17; `dev/active/api-improvement/api-improvement-tasks.md` I-VSD trace table and `PR-FOUNDATION Delivery Reconciliation`; Git commits `cead6dcf1d`, `0b6d169a43`, `3dab51daa4`, `8a04ed04f7`, `f57262b7bf`; `UserController.cs`; `GetUserOrganizationsRequestHandler.cs`; `IdempotencyMiddleware.cs`; `RateLimitingExtensions.cs`
- Supersedes: this report's 2026-12-03 `current` revision (Wave 1 only), stale since 2026-12-04

Final design binding: [plan](../../dev/active/api-improvement/api-improvement-plan.md) §3 and §9, [ledger](../../dev/active/api-improvement/api-improvement-tasks.md) phases 1–14 and the steward decision of December 3. The plan uses these IDs exactly: findings `IVSD-F001` to `IVSD-F004`, mitigations `IVSD-M001` to `IVSD-M004`, requirements `R1` to `R20`, and phases 1 to 14 grouped into three pull requests (five until the 2026-12-05 re-scope).

---

## Executive Summary

**Recommendation: the unified Waves 1–3 plan is plan-aligned. The four existing findings still hold, no new finding is needed, and the remaining two PR scopes may proceed one at a time under the escalation gates below.**

The api-improvement programme turns the pre-release API into a core contract that independent adopters can build on. On December 4 a Senior CTO review expanded it from three to five serial pull requests. On December 5 the user consolidated the remaining four into two, without changing any phase, requirement, mitigation or gate:

- **`PR-FOUNDATION`** (Phases 1–3, open as PR #99): one native OpenAPI pipeline, error media types that match the server, three audience-scoped documents, a per-operation support declaration, `GET /api` discovery, a problem-code registry and blocking lint.
- **`PR-CONTRACT`** (Phases 4–12, formerly `PR-ROUTES`, `PR-HTTP-CORE` and `PR-ENVELOPES-DX`):
  - Phases 4–5: canonical plural `kebab-case` URLs, `/api/users/me/...` for self-service, and synchronized route matchers in the BFF and API middleware.
  - Phases 6–9: strong `ETag`↔`If-Match`, one platform-wide failure policy (`400`/`404`/`409`/`412`/`422`), required-header parity, erasure receipt isolation, bounded actor paging, fail-closed filters, the draft-session `Location`, and IETF rate-limit headers.
  - Phases 10–12: `camelCase` query parameters, unified pagination, clean wire envelopes, PATCH presence semantics and open response enums.
- **`PR-RELEASE`** (Phases 13–14): conditional availability from the merged `EVENT-6898` pilot, version pinning, cache isolation, immutable release baselines and retirement notices.

The expansion was material because it touches privacy (erasure receipts), trust boundaries (path-matched authentication and tenant bypasses), recovery semantics (failure categories) and adopter continuity (URL renames). This revalidation re-read the expanded design against the same four provider responsibilities:

- **Say only what is true** (`IVSD-F001`).
- **Never widen authority or disclosure while correcting the contract** (`IVSD-F002`).
- **Tell a person how to recover from a failure** (`IVSD-F003`).
- **Give adopters continuity they can verify** (`IVSD-F004`).

Every new mechanism maps to one of those findings, its mitigation, named requirements and owning phases (plan §9.1). The review also re-read source and found evidence that strengthens two findings:

- **The membership read is subject-bound today.** `GetUserOrganizationsRequestHandler` rejects any `userId` that isn't the caller's. The 2026-12-03 report listed this trace as missing evidence.
- **The erasure receipt is stored in plaintext today.** `DELETE /api/user` has neither `[SuppressIdempotencyResponseStorage]` nor `[ProtectIdempotencyReplay]`. `IdempotencyMiddleware` therefore persists the `202` body, including the one-time erasure `Receipt`, in plaintext in `IdempotencyRecords` until the record expires. Plan `R6` and Phase 7 (`WB-1`) already require zero rows for this route, so the plan is right. Until `PR-CONTRACT` (Phase 7) lands, though, this is a live privacy defect, not a hypothetical one.

`PR-FOUNDATION` evidence (seven-artifact determinism, 783 architecture tests, 57 generated-contract tests, 56 OpenAPI integration tests) shows part of `IVSD-M001` and `IVSD-M002` implemented. The public document contains no `private` operations, every error is declared `application/problem+json`, and every controller carries a typed support declaration. Three gaps remain open:

- The `R1` check that no `core` workflow depends on a `private` or `preview` operation isn't implemented.
- The `GET /api` root doesn't yet link the support catalogue, the problem registry or the docs, as `R20` lists.
- The agent seeded the `core` classifications by rule, and owners haven't confirmed them.

None of these blocks the next PR. All three block the first supported release tag.

Plan-aligned means that the requirements and named PRs cover each mitigation. It doesn't assure implementation, runtime behaviour, scholarly acceptability or approval of a public release.

---

## Scope

In scope:

1. Contract truth: CI trigger paths, a single native OpenAPI pipeline, audience-scoped documents, per-operation support declarations, problem+json error media types, blocking lint and root discovery (Phases 1–3).
2. URL hierarchy: canonical plural `kebab-case` routes, `/api/users/me/...`, admission subject binding, and synchronized BFF and middleware route matchers (Phases 4–5).
3. HTTP protocol core:
   - strong `ETag`↔`If-Match`;
   - a single failure policy;
   - required-header parity;
   - erasure receipt non-storage;
   - bounded actor and membership paging;
   - fail-closed discovery filters;
   - the draft-session `Location`;
   - rate-limit normalization and IETF headers (Phases 6–9).
4. Wire shape: `camelCase` query parameters, pagination, clean envelopes, PATCH presence semantics, open response enums and summaries (Phases 10–12).
5. Release:
   - conditional availability consuming the merged `EVENT-6898` pilot;
   - version pinning;
   - OutputCache isolation;
   - immutable baselines;
   - SDK and webhook guides;
   - retirement notices (Phases 13–14).

Out of scope:
- any new draft persistence or expiry;
- any new erasure identifier, or a disclosing erasure header or status surface;
- any new membership mutation;
- reimplementing the feature-flag pilot;
- payment authority (ADR-022);
- scholarly or legal rulings.

---

## Claim Boundary

This is I-VSD design reasoning about provider responsibility. It is not:
- a *fatwa*;
- a legal opinion;
- a security certification;
- a service commitment;
- proof that any change works.

This revalidation read the plan, the task ledger and the cited source lines on `develop`. It ran no build, test or HTTP request of its own. The `PR-FOUNDATION` verification figures quoted here come from the delivery reconciliation recorded in the task ledger by the implementing session on 2026-12-05.

Remote Plane state and the merge status of `EVENT-6898` weren't checked against the server.

---

## Findings

### `IVSD-F001`: Published Contract Claims Must Match What The Server Serves

- **Lifecycle:** open (partly mitigated by `PR-FOUNDATION`)
- **Severity:** high
- **Claim type:** contract truthfulness

**Who is affected and what can go wrong.** Independent adopters and integrators who generate clients from the published schema or read the support catalogue. Before `PR-FOUNDATION`:
- 3,493 error responses were documented with 21 different media types, including `image/png`, while the server emits `application/problem+json`.
- 476 JSON operations also advertised `text/plain`. As a result, 472 generated client calls sent `Accept: text/plain`.
- Two OpenAPI pipelines (Swashbuckle and native) could disagree.
- Contract CI didn't watch the real generator inputs.

Some problems remain, and later phases own them:
- Required `If-Match` and `Idempotency-Key` headers are documented as optional (Phase 7).
- Disabled discovery filters are silently ignored (Phase 8).
- Command failures can return `200 OK` (Phase 6).
- Query parameters are mixed `PascalCase` (Phase 10).

**Provider-controlled decision.** What the schema declares, which operations carry a support promise and to which audience, what a filter means when it can't be applied, and whether CI watches the real artifacts.

**Mechanism.** Delivered (`PR-FOUNDATION`):
- one native pipeline;
- 100% `application/problem+json` on `4xx`/`5xx`;
- no `text/json`, and `text/plain` only for `string` actions;
- a typed `[ApiSupport(level, audience, owner)]` declaration on every controller, enforced by an architecture test and by the fail-closed inventory tool;
- three documents (`islamu-event`, `public-v0.1`, `operator-v0.1`) filtered by that declaration;
- an exported support catalogue and problem registry;
- blocking Spectral lint on all three documents.

Planned:
- required-header parity (Phase 7);
- fail-closed filters (Phase 8);
- no `200` on failure (Phase 6);
- `camelCase` queries and clean envelopes (Phases 10–11);
- unchanged-client and raw-HTTP release replay (Phase 14).

Replacing the plan's hand-kept `operation-support.json` with the in-code attribute is an architecture detail that keeps the provider-controlled behaviour the same. Both fail closed, and the attribute can't drift from the code. It therefore doesn't invalidate this finding.

**Ethical reasoning.** *Sidq* (truthfulness) and *amanah* (trusteeship). A published promise is held in trust for people who can't verify it themselves.

**Evidence and limits.**
- `PR-FOUNDATION` commits `3dab51daa4` and `8a04ed04f7`.
- Tests: `ApiContractArchitectureTests.CommittedOpenApi_ErrorResponses_MustDeclareOnlyProblemJson`, `EveryControllerAction_MustDeclareAnEffectiveApiSupport` and `OpenApiAudienceIsolationTests`.
- Earlier source anchors: `UserController.cs` `If-Match` and `Idempotency-Key` enforcement (lines 271, 290, 317–332).
- Limits:
  - The agent seeded the `core` classifications by explicit rules, and owners haven't confirmed them. That conflicts with the plan's boundary "never classify an operation `core` without owner/tests" until owner review happens.
  - The `R1` check that no `core` workflow depends on a `private` or `preview` operation is not implemented.
  - Spectral runs only in CI, so this review didn't observe it.

### `IVSD-F002`: Correcting The Contract Must Not Widen Authority Or Disclosure

- **Lifecycle:** open
- **Severity:** high
- **Claim type:** privacy and authority preservation, plus one verified live defect

**Who is affected and what can go wrong.** Users, members, tenant organizers and people requesting account erasure. Waves 2–3 add four ways a contract correction could widen authority or disclosure by accident:

1. **Route renames can strand guards.** The BFF (`EventBffRequestEnricher`, `CircuitAccessTokenService`, `SetupSecretForwardingHandler`, `BffStorageEndpoints`) and the API middleware (`ApiTenantResolutionMiddleware`, `ApiTenantPostAuthenticationMiddleware`, `TenantLifecycleAccessMiddleware`, `AuthenticationExtensions`) grant anonymous exemptions, forward setup secrets and bypass tenant resolution by matching URL paths. If a route is renamed and its matcher isn't, an endpoint can silently become unauthenticated or lose its tenant.
2. **Self-service routes without an ID can unbind admission.** `ProfileCollectionAdmissionMiddleware` binds the admission subject to `RouteValues["id"]`. Under `/api/users/me/...` that route value no longer exists, so the subject must come from the authenticated principal before the body is bound.
3. **Shared caches can cross principals.** OutputCache must partition by tenant, principal, version, `Accept` and `Prefer`, or one person's representation can be served to another.
4. **Erasure receipts are stored.** The one-time erasure receipt is a capability for reading erasure status. It is currently persisted in plaintext in generic idempotency storage.

Item 4 is not hypothetical. `UserController.DeleteUser` (`DELETE /api/user`, lines 312–339) has neither `[SuppressIdempotencyResponseStorage]` nor `[ProtectIdempotencyReplay]`. `IdempotencyMiddleware.InvokeAsync` (lines 58–79 and 360–382) therefore captures the `202` body and persists it in plaintext through `IIdempotencyRepository.CompleteAsync`. That body is `PrivacyErasureStartDto(Status, Receipt, ReceiptExpiresAtUtc)`.

The same file already uses `[SuppressIdempotencyResponseStorage]` on two other actions (lines 85 and 260), so the safe pattern exists. This review read the source and did not reproduce the defect at runtime.

**Provider-controlled decision.**
- Whether each corrected contract keeps exactly the authority and disclosure the server allows today.
- Whether path-based guards and route renames share one authority.
- Whether one-time privacy receipts ever reach generic storage.

**Mechanism.**
- **Phase 2 (delivered):** the public document contains no `private` operations, and an architecture test plus `OpenApiAudienceIsolationTests` guard it. The analytics relay `/api/a/t` stays `private`. The anonymous `GET /api` links only to public entry points, and `AnonymousRoot_NeverLinksPrivateAdministrationSurfaces` guards it.
- **Phase 4:** admission self-binding (`resolvedCurrentUserId == admission.SubjectId`, `403` before body consumption). Canonical `/api/users/me/...` removes path tokens that invite insecure direct object reference (IDOR) attempts, and adds no mutation.
- **Phase 5:** BFF and middleware matchers consume centralized route constants, or parity assertions in `Event.Architecture.Tests`, and fail closed.
- **Phase 7:** `[SuppressIdempotencyResponseStorage]` on erasure, zero `IdempotencyRecords` rows, and `Cache-Control: private, no-store`.
- **Phase 9:** the live `/api/a/t` rate-limit path fix. `RateLimitingExtensions.cs` line 740 matches `/api/analytics`, not `/api/a`.
- **Phase 8:** tenant-strict actor paging.
- **Phase 13:** OutputCache isolation. Availability adds discovery, never authority.

**Ethical reasoning.** *Hifz al-'ird* (protection of dignity and privacy) and *'adl* (the same rules for every caller).

**Evidence and limits.**
- `GetUserOrganizationsRequestHandler.QueryAsync` throws `AuthorizationException` when `request.UserId != currentUserId`. The membership read is therefore subject-bound, which closes the 2026-12-03 gap at source level. The read is still unbounded (`GetMembershipsByUser`); `R3` covers that.
- Erasure storage evidence is cited above.
- No runtime evidence. The route-matcher parity guard, the admission self-binding and cache isolation are all planned, not delivered.

### `IVSD-F003`: Failures And Retries Must Tell People How To Recover

- **Lifecycle:** open (partly mitigated by `PR-FOUNDATION`)
- **Severity:** medium
- **Claim type:** recovery and *rahmah*

**Who is affected and what can go wrong.** Organizers who create draft sessions or configure participation, users who request erasure, and every client that meets an error.

Before `PR-FOUNDATION`, clients couldn't rely on the error media type. Some generated client methods would have thrown while parsing an error body; the change fixed five of them.

What remains:
- The draft-session `201 Location` points at a collection.
- Participation conflicts and onboarding requirements are reported as validation errors.
- Some command failures return `200 OK`.
- Some reads return `204` where `404` is meant.
- Stale writes can't be told apart from malformed ones.
- `429` responses lack standard recovery headers.

**Provider-controlled decision.** Where `Location` points, which HTTP category each failure gets, and what each retry contract promises.

**Mechanism.**
- **Phase 3 (delivered):** a machine-readable problem registry (`schemas/api-problem-codes.v1.json`), pinned to the C# catalogue by a test, with every error declared `application/problem+json`.
- **Phase 6:** the platform-wide `CommandFailurePolicy`:
  - `400` input;
  - `404` not found, fixing five `204` operations;
  - `412` stale strong `ETag`/`If-Match`;
  - `409` domain or erasure conflict;
  - `422` required onboarding.

  Stale writes never auto-rebase.
- **Phase 7:** replay contracts per operation.
- **Phase 8:** the draft `Location` targets the managed item.
- **Phase 9:** `429` responses carry `RateLimit`, `RateLimit-Policy` and `Retry-After`.
- **Phase 13:** accepted work survives a later disable.

**Ethical reasoning.** *Rahmah* (mercy) and *ihsan* (excellence). When something fails, the person should still have a way forward.

**Evidence and limits.**
- `PR-FOUNDATION` commit `8a04ed04f7` and `ProblemCodeRegistryTests`.
- The 2026-12-03 anchors (`EventSessionController.cs` lines 192 and 321–324) weren't re-read; Phase 4 route renames will move them.
- The participation mapper is still cited from the audit.

### `IVSD-F004`: Adopters Need Migration Continuity They Can Verify

- **Lifecycle:** open
- **Severity:** medium
- **Claim type:** continuity and *amanah*

**Who is affected and what can go wrong.** Self-hosters and independent adopters who upgrade on their own schedule. Waves 2–3 deliberately break URLs, query parameter names and envelopes before the first supported tag. That is the right moment, because no external adopter exists yet (the "greenfield" posture). After the tag, the same breaks would strand clients.

Remaining risks:
- Actor collections ignore `PageNumber` and `PageSize`.
- Two pagination models coexist.
- Version pins drop on same-service links.
- The breaking-diff policy accepts a changelog entry as permission to break.

**Provider-controlled decision.** When breaking changes happen (all before the first supported tag), what a supported line guarantees and for how long, how retirement is announced, and what evidence qualifies a release.

**Mechanism.**
- **Phases 2–3 (delivered):** lean, audience-scoped documents, with unreferenced schemas pruned (public 537 operations and 2.43 MB; operator 229 operations and 0.95 MB). Stable `operationId`s are exported in the support catalogue.
- **Phases 4–5 and 10–11:** clean URLs, query names and envelopes, done once before v1.
- **Phase 8:** bounded, deterministic paging with unique ID tie-breakers.
- **Phase 13:** universal `api-version` propagation.
- **Phase 14:** immutable multi-document baselines tested against an unchanged SDK and raw HTTP, plus RFC 9745 `Deprecation` and RFC 8594 `Sunset` notices that need no telemetry.
- **Before release:** a Steward-funded overlap window blocks the first supported tag.

**Ethical reasoning.** *Amanah* and *'adl*. Adopters should get continuity they can check, not continuity they have to take on trust.

**Evidence and limits.**
- Plan §6 and §10, and `PR-FOUNDATION` artifacts under `schemas/`.
- `EVENT-6898` merge status wasn't checked remotely.
- The `GET /api` root doesn't yet link the support catalogue, problem registry or docs listed in `R20`, because those files aren't served at runtime yet.

---

## Recommendations

| Finding | Mitigation | Plan requirements | Owning phases | Delivered so far |
|---|---|---|---|---|
| `IVSD-F001` | `IVSD-M001`: CI watches the real artifacts. Every operation has an explicit support level, audience and owner. One native pipeline with problem+json errors. Schema-required headers match runtime. Unavailable restrictive filters fail closed. No `200` on failure. Support claims need owner and test evidence. | R1, R4, R8, R15, R16, R17, R18, R20 | 1–3, 6–8, 10–12, 14 | Phases 1–3 (local commits) |
| `IVSD-F002` | `IVSD-M002`: Every correction keeps today's authority and disclosure. Erasure receipts never reach generic storage. Admission binds to the authenticated subject. Path-based guards share one route authority and fail closed. No `private` leak into external documents. Tenant and principal cache isolation. Availability adds discovery, not authority. | R2, R6, R10, R14, R17, R19 | 2, 4–5, 7–9, 13 | Phase 2 audience isolation |
| `IVSD-F003` | `IVSD-M003`: `201 Location` targets the managed item. Failures are categorized by recovery action (`400`/`404`/`409`/`412`/`422`/`429`) with a machine-readable registry. Replay contracts are published per operation. Accepted work survives a disable. | R5, R7, R9, R10, R15, R19 | 3, 6–9, 11, 13 | Phase 3 registry |
| `IVSD-F004` | `IVSD-M004`: Breaking cleanup is done once before v1. Collections are bounded and deterministic. Version pins propagate. Release qualifies on merged pilot evidence. Supported-line baselines are immutable. Notices are durable and need no telemetry. The support window waits for Steward approval. | R3, R11, R12, R13, R14, R17, R18, R20 | 2–5, 8, 10–14 | Phases 2–3 lean documents |

Additional recommendations from this revalidation:

1. **Treat the erasure receipt storage as a live defect in `PR-CONTRACT`.** Phase 7 already owns the fix. Since the December 5 consolidation, the fix reaches `develop` when `PR-CONTRACT` merges, after Phases 10–12, rather than with a separate HTTP-core pull request. Under the pre-release posture (no deployment and no user data) nobody is exposed meanwhile. If anyone deploys before then, ship Phase 7's erasure packet ahead as its own pull request. Its red-phase test should assert zero `IdempotencyRecords` rows for `DELETE /api/users/me`, on the first call and on a replay. It should also assert that the receipt never appears in logs. Owner: `platform-security`.
2. **Before the first supported tag**, record the owners' confirmation of every `core` classification. Also implement the `R1` check that no `core` workflow depends on a `private` or `preview` operation. Owner: `platform-api` (catalogue), with each controller owner.
3. **Before the first supported tag**, either serve the support catalogue and problem registry and link them from `GET /api`, or narrow `R20` explicitly. Owner: `platform-api`.

Rejected alternatives:
- **Freeze all 1,066 operations equally.** The audit recommends a named supported core instead.
- **Introduce `/api/v1` URLs.** The existing non-URL versioning is kept.
- **Reimplement pilot availability inside this programme.** `PR-RELEASE` depends on the pilot's accepted evidence instead.
- **Assume a fixed retirement window.** The plan requires an explicit, funded Steward commitment instead.
- **Keep Swashbuckle beside the native pipeline.** Two pipelines can disagree about what is promised (`INV-OAS-001`).
- **Keep a hand-maintained `operation-support.json` beside the code.** It would be a second source of truth for the same promise, and it can drift.
- **Encrypt the erasure receipt in idempotency storage (`[ProtectIdempotencyReplay]`) instead of not storing it.** Plan `R6` chose non-storage. Encryption would still keep a one-time capability at rest, with no recovery benefit the authorized status route doesn't already give.

---

## Stakeholders

- Independent adopters and integrators.
- Self-hosting operators.
- Organizers.
- Users requesting erasure.
- Tenant members.
- The Project Steward (support window and capacity).
- Contract owners named in `ApiContractOwners`: `platform-api`, `platform-security`, `platform-web`, `platform-operations`.
- Maintainers of supported lines.

## I-VSD Principles And Domains

| Principle | Findings |
|---|---|
| *Sidq* and *amanah* | `IVSD-F001`, `IVSD-F004` |
| *Hifz al-'ird* and *'adl* | `IVSD-F002` |
| *Rahmah* and *ihsan* | `IVSD-F003` |

Domains: API contracts, privacy, trust boundaries, UX and defaults, release governance.

## Validation Gaps

- **No runtime evidence for Phases 4–14.** Every mechanism they own describes planned behaviour.
- **Erasure receipt storage is verified by source reading only.** It wasn't reproduced over HTTP.
- **`PR-FOUNDATION` evidence comes from the implementing session's reconciliation.** Three integration classes (`ProblemDetailsContractTests`, `WebPushPublicConfigurationContractTests`, `EventResourceUploadHttpTests`) fail at host start or tenant-lease seeding, and that failure is attributed to the test stack. `NotificationControllerTests` hung. Spectral wasn't run locally.
- **The `R1` core-workflow dependency check is not implemented.**
- **The participation failure mapper and the discovery filter description weren't re-read in source.**

## Escalation Needed

- **Before each remaining PR is implemented:** route the plan back here if an edit:
  - adds draft persistence, an erasure identifier, a disclosing erasure header, or a membership mutation;
  - weakens a BFF, onboarding, admission or authentication route guard;
  - stores a one-time privacy receipt anywhere;
  - widens any authorized or cached visibility.
- **Before `PR-RELEASE` qualification:** `EVENT-6898` must be merged and reconciled.
- **Before the first supported release tag:**
  - The Project Steward chooses and funds a specific overlap, with owner, capacity and a notice channel that needs no telemetry.
  - Owners confirm the `core` classifications.
  - The `R1` dependency check exists.
  - The `R20` discovery links are served or the requirement is narrowed.
- **Scholarly or legal escalation:** none required. Nothing here asks for a religious-legal ruling.

## Evidence Reviewed

**Plan and ledger**
- `dev/active/api-improvement/api-improvement-plan.md`: §3 (`R1`–`R20`), §6, §8, §9.1, §9.2, §10, §17.
- `dev/active/api-improvement/api-improvement-tasks.md`: I-VSD trace table (lines 95–98), phase headings 1–14, and `PR-FOUNDATION Delivery Reconciliation`.

**`PR-FOUNDATION` commits on `develop`**

| Commit | Scope |
|---|---|
| `cead6dcf1d` | Temporaries ledger test |
| `0b6d169a43` | CI trigger repair |
| `3dab51daa4` | Native multi-document OpenAPI, problem+json, support declaration |
| `8a04ed04f7` | `GET /api`, problem registry, blocking lint |
| `f57262b7bf` | Docs |

**Source**
- `src/Explore.API/Controllers/UserController.cs`: lines 85, 236–255, 260, 312–339.
- `src/Explore.Application/Features/Users/Handlers/Queries/GetUserOrganizationsRequestHandler.cs`: lines 31–52.
- `src/Explore.Application/DTOs/PrivacyErasure/PrivacyErasureStartDto.cs`.
- `src/Explore.API/Middleware/IdempotencyMiddleware.cs`: lines 33–79, 125–132, 360–382.
- `src/Explore.API/Extensions/RateLimitingExtensions.cs`: lines 735–743.

**Carried forward from 2026-12-03**
- `dev/report/pre-release-api-contract-audit.md`.
- `EventSessionController.cs`: lines 192 and 321–324.
- `event/work/active-feature-flag-lifecycle.yaml` (`EVENT-6898`).

## Missing Evidence

- Runtime HTTP evidence for erasure storage, admission binding and cache isolation.
- The current participation failure mapper.
- A local Spectral run.
- Remote Plane state and the merge status of `EVENT-6898`.
- Owner sign-off on the seeded support classifications.

## Context Inventory

- I-VSD report contract v1.
- Integration contract (planning mode, revalidation step 5).
- The `implement-tasks` reconciliation block for `PR-FOUNDATION`.
- The plane-compose plan-tracking protocol.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-03 | none | draft | Initial binding from the brief | Brief and local tracking files |
| 2026-12-03 | draft | draft | Correction against the audit and source; claims that rested on the brief alone were removed | Audit report, cited source lines, task ledger |
| 2026-12-03 | draft | current | Plan-aligned; all four mitigation mappings reviewed against `R1`–`R13` and the PR ledger; no operational certification | Root triad and steward intake |
| 2026-12-04 | current | stale | The Senior CTO review unified Waves 1–3 into 5 PR scopes (Phases 1–14, `R1`–`R20`) with material privacy, routing, BFF, ETag, error-contract, envelope, OpenAPI-isolation and rate-limit changes | Updated root triad (`dev/active/api-improvement/`) |
| 2026-12-05 | stale | current | Planning-mode revalidation of the unified triad. All four findings re-evaluated against `R1`–`R20` and Phases 1–14. Membership subject binding verified in source. Erasure receipt plaintext storage verified as a live defect already owned by Phase 7. `PR-FOUNDATION` delivery evidence bound. No new finding; disposition `plan-aligned`. | This revision; `develop` `f57262b7bf` |
| 2026-12-05 | current | current | User re-scope of PR boundaries only (five scopes to three: `PR-FOUNDATION`, `PR-CONTRACT` = Phases 4–12, `PR-RELEASE`). No phase, requirement, mitigation, owner or gate changed. Re-evaluated the one timing-sensitive item: the Phase 7 erasure-receipt fix now lands after Phases 10–12. No exposure under pre-release posture; an earlier hotfix pull request is the fallback if a deployment appears first. Not material. | Re-scoped triad (`dev/active/api-improvement/`, 2026-12-05) |

**Refresh and revalidation.** The December 3 revision covered Wave 1. The December 4 expansion made it stale. This December 5 revision re-evaluated every finding against the expanded design, rather than only changing `Last Updated`. It also records which mitigations `PR-FOUNDATION` has delivered.

## Planning Handoff
- **Workstream:** api-improvement
- **Status:** current / plan-aligned
- **Reviewed input:** the unified Waves 1–3 plan (`R1`–`R20`, Phases 1–14, three PR scopes after the 2026-12-05 re-scope), the task ledger trace table, and the `PR-FOUNDATION` commits `cead6dcf1d`..`f57262b7bf`.
- **Findings and mitigations:** IVSD-F001 -> IVSD-M001; IVSD-F002 -> IVSD-M002; IVSD-F003 -> IVSD-M003; IVSD-F004 -> IVSD-M004
- **Required plan mappings (verified present in plan §9.1 and the tasks trace table):**

  | Mitigation | Requirements | Phases |
  |---|---|---|
  | M001 | R1, R4, R8, R15, R16, R17, R18, R20 | 1–3, 6–8, 10–12, 14 |
  | M002 | R2, R6, R10, R14, R17, R19 | 2, 4–5, 7–9, 13 |
  | M003 | R5, R7, R9, R10, R15, R19 | 3, 6–9, 11, 13 |
  | M004 | R3, R11, R12, R13, R14, R17, R18, R20 | 2–5, 8, 10–14 |

- **Escalations required before:**
  - **Implementation of each later PR:** any added draft persistence, erasure identifier or disclosing header, stored privacy receipt, membership mutation, weakened BFF, onboarding, admission or authentication route guard, or widened authorized or cached scope.
  - **Release:**
    - Steward approval of the support window;
    - merged and reconciled `EVENT-6898` evidence;
    - owner confirmation of the `core` classifications;
    - the `R1` dependency check;
    - the `R20` discovery links served or narrowed.
- **Refresh triggers:**
  - changes to PR scopes or phases;
  - support levels, audience splits or the window;
  - URL hierarchy and BFF or middleware route matchers;
  - admission subject binding;
  - collection bounds, filter semantics, membership or erasure contracts, including receipt storage;
  - strong ETag, `Location`, wire envelopes, query parameters, rate-limit headers or failure mappings;
  - OutputCache partitioning;
  - pinning, availability or notice durability;
  - the pilot dependency.
