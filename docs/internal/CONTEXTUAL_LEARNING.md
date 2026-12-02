# Private Learning State And Authored Practice

> **Audience:** Developers and operators
> **Status:** Implemented across backend, Blazor UI, GuideFlow 1.0.1 tour host, announcement editions, four-provider migrations, moderation actor erasure unlinking, and dedicated PostgreSQL `TenantRetirement`; remaining live hosted QA, 400% zoom, fresh RTL, screen-reader, and human comprehension follow-ups are explicitly deferred in local `dev/backlog/`
> **Contract Updated:** 2026-12-02; architectural decisions graduated to [ADR: Contextual Learning Orchestration](adr/ADR-contextual-learning-orchestration.md)

Four-provider storage and migration verification (SQLite, PostgreSQL, MySQL, MariaDB, and SQL Server) plus dedicated PostgreSQL `TenantRetirement` contract tests and full `Event.Architecture.Tests` (705/705) have been exercised locally on freshly created disposable stores. Retained pre-release development store upgrades are not an accepted rollout path. Remaining live hosted browser QA beyond Shell/Help (including `NormalAi`, actual 400% browser zoom, fresh RTL, and live announcement/tour coexistence), screen-reader testing, and human comprehension acceptance remain explicitly deferred follow-ups in local `dev/backlog/` rather than claimed complete here.
> **Source Anchors:** `src/Explore.Domain/Learning/`, `ILearningRepository`, `ILearningPrivacyErasureStore`, `PrivacyErasureApplier`, `TenantRetirementDbContextFactory`, `docs/internal/adr/ADR-contextual-learning-orchestration.md`

## Delivery Boundary

The workstream includes the private learning backend, an authenticated learning
hub and six isolated authored exercises, including shared-chat simulation.
Permanent Help and private self/member panels consume the existing scoped
learning contract; tenant guidance has a dedicated policy editor.
Rendered tours use server-authored plans and semantic progress through the
scoped coordinator and mounted GuideFlow host. Accessibility, comprehension
and final renderer admission remain release gates; component tests and the
recorded Studio/Event Management browser checks do not complete those gates.

Learning is optional. An authenticated, active tenant member may learn in self
context without publishing, organization administration or event-creation
authority. An actor context requires current membership in that actor's actual
tenant placement. Learning never grants production authority, changes provider
readiness or completes tenant provisioning.

## Private Practice Presentation

`/learning` lists owned practice and the currently available server-authored
recipes; `/learning/demo/{practiceId}` opens an existing private exercise.
The rendered recipes are event details, sessions/program, ticket capacity,
attendees/team, publication lifecycle and AI example review.

Pages defer transport until authenticated interactive rendering. A scoped
generated-client facade retains canonical tenant/account/context identity,
cancels replaced work and rejects late responses even when the transport ignores
cancellation. Static rendering does not read or embed private practice.
Opening an address never starts an exercise or recreates a removed source.

`MainLayout` consumes the facade's `RequiresContextRefresh` signal after shell
preferences and dock layout have hydrated. It binds the tenant before dock
hydration opens that consumer, so synchronous ownership notifications cannot
start a duplicate initial read. Later owner invalidation requests one fresh
context; a delayed response for the former actor cannot restore its guidance.
The facade consumes the signal before transport. A failed read therefore does
not turn ordinary renders or route changes into a retry loop; another explicit
invalidation is required.

Choices and confirmation submit closed server-defined actions with one intent,
scope stamp and observed learner/practice revisions. A valid receipt is not a
fresh capability: the facade rereads actual HAL resources before publishing the
new display. False or malformed receipts retain truthful state; cancellation
after a write attempt requires explicit reconciliation in the same scope.
Reentrant completion notifications cannot return superseded success.

Actions follow received HAL links rather than local roles or capability flags.
No production-creation relation is currently advertised by learning HAL, so the
UI does not invent one or convert example state into production data. Existing
workspace creation remains a separate action. Frontend route/lifecycle details
belong in [BLAZOR.md](BLAZOR.md#private-authored-learning).

## Shared Chat Simulation Boundary

`DemoAiConversation` composes the actual `AiConversationComposer`,
`AiConversationTimeline`, `AiProposedActionCard` and `AiActionResultCard`.
It does not mount `AiAssistantRail` or initialize its live bootstrap, history,
provider requests or conversation creation. Its presentation DTOs contain no
production identifiers, AI HAL grants or provider payload.

The shared components require an explicit `AiPresentationMode` to enable
interaction. An unspecified mode retains readable content but exposes neither
live controls nor action/navigation callbacks. Hosts supply typed
`AiActionPresentation` and `AiActionResultPresentation` values; result cards no
longer infer an event address from `ResultResourceId`. The live rail derives
action affordances from normal AI HAL and explicitly supplies its real event
destination. Confirmation still uses the displayed action version and a fresh
idempotency key.

The simulation derives affordances from current private learning HAL and the
authored recipe transitions. Acceptance or rejection first submits a closed
Choose action; explicit confirmation submits Confirm. A fresh private receipt
and resource read supplies the result, without a production resource ID.
Result navigation remains within private learning. Reset and clearing remain
owned by the surrounding practice surface.

The composer accepts temporary text only to recognize an authored choice.
Unsupported input offers the fixed examples instead of invoking a model. Raw
text is neither submitted in learning requests nor added to normal conversation
history. Uploads, actor selection, references and capability controls are
available only in explicit live mode. Scope/practice replacement and disposal
clear temporary input; awaited callbacks recheck the current facade and practice
before publishing local state or following a result.

Component outbound tripwires establish the browser-client boundary, not server
side-effect absence. The existing closed catalogue, compiled dependency guards,
native learning save inventory and HTTP database effect-count witnesses provide
separate backend evidence. Full programme/provider and hosted accessibility
acceptance remain open.

## Permanent Help And Private Profile Panels

`LearningContextHelp` is a native disclosure composed by the actual `NavMenu`
and the hidden-chrome layout branch. Its public explanation requires no private
learning read. Authenticated users receive organizing/collaboration explanations;
administration destinations come from the existing shell's advertised settings
scopes and are not rendered into static public HTML. A missing tenant does not
create an instance-owned learner row.

Each Help text block uses native `dir="auto"` independently of the disclosure
and its positioned container. Translated Arabic and retained English fallback
copy therefore choose their own paragraph direction without changing the shell's
RTL layout. Dynamic scope names retain their existing `bdi` isolation.

`PrivateLearningPanel` remains separate from the actor's public representation.
Initial rendering exposes a public-safe placeholder only. Interactive admission
reads the current user's resource to identify the personal actor, or checks the
current shell's managed actors for a member context. Viewing an actor or
supplying a tenant identifier is not admission. The selected acting context must
match before the scoped facade reads private learning.

Preferences, private practice links and source controls use the current private
context and HAL. Suppression, hiding and pin preferences are submitted as closed
values, not optimistic local successes. Pending administrator orientation is
explicit self-acknowledgement of the authored notice; suppression/hiding do not
acknowledge it or conceal its pending state. Scope replacement and disposal
cancel retained work and prevent former-owner data or callbacks from returning.

## Tenant Guidance Editor

`/settings/admin/learning` uses the existing tenant-administrator route guard and
is linked from both native settings layouts. The page reads private data only
after interactive rendering. Editing follows the policy resource's `edit`
relation, independently of learning eligibility, so an authorized administrator
can re-enable disabled guidance.

The draft contains only the closed availability, invitation/manual audiences,
requirement policy and four-family overrides. It is separate from the received
resource. A save snapshots those values and the observed nullable `Guid`
concurrency stamp; an absent stamp represents the server's default document,
not a guessed revision. A changed write stamp alone is insufficient: the facade
requires matching fresh policy and context reads under the original owner.
Conflicts and unconfirmed writes retain the draft, prevent resubmission and
require explicit discard/reload without replay.

The page also consumes `LearningRequirementNotice`, shared with the private
profile panel, outside its policy form and edit-disabled fieldsets. Current
personal requirement status and acknowledgement follow the private context,
not policy-edit authority. Suppressing invitations or hiding optional practice
does not hide a pending notice. Only an explicit current self-context action
with supported material and its own HAL relation can acknowledge it.

This editor changes guidance policy only. Real readiness, inherited controls,
production permissions and other learners' private state retain their existing
owners. Hosted accessibility and the unadmitted renderer are separate programme
gates, not conclusions from component tests.

## Instance Administration Entry

Instance Getting started exposes directory management only when the received
status advertises `manage-tenants`. Its UI destination is the registered
`InstanceAdminRoutes.Tenants` (`/admin/instance/tenants`), not the retired
`/admin/tenants` address. This is instance administration, not tenant learning
authority or access to private learner records.

## Truthful Public Event Search

`EventList` describes the accepted temporal query rather than claiming that the
tenant has no event history. Its default query is `UpcomingAndOngoing`; filtered,
past and all-event results retain their own empty-state meaning. Completed
zero-result searches are distinct from loading, failed/recovering requests and
truncated traversal.

The past-results action and the return to upcoming/ongoing results both use the
existing discovery endpoint. They change only the temporal view, retaining
search, actor, format and age filters. Existing curated destinations remain
available. No archive endpoint, synthetic event card or additional permission
is introduced. Component HTTP tests verify actual requests and return results;
hosted visual and accessibility assurance remains open.

## Single Announcement Bar Browser Scope

`UserSettingsService` obtains anonymous tenant identity from
`IPublicExperienceService` and stores preferences through `user-settings.js` as
`user_settings:<tenant-ID-N>:<canonical-setting-key>`. Missing or empty tenant
identity refuses browser access. Closed category mappings select registered
namespaces; category reset removes only that tenant's matching namespace.
Ambiguous old unscoped markers are neither read nor migrated. Authenticated
preferences use the existing API and never import anonymous markers.

Authentication and public-settings notifications invalidate the service's
generation and cache. Async reads and mutation results from an earlier
generation are discarded, and a changed generation stops remaining batch
writes. Cache epochs are separate from account/tenant context generations;
mutations invalidate again on settlement so an overlapping precommit read
cannot remain cached after a successful save. `PublicExperienceService`
installs its verified settings and availability before notifying changes to
tenant identity or announcement fields. Equivalent refreshes do not notify.
Unavailable transitions notify once, and the bar does not recursively refetch
while handling that transition.
Settings refreshes and `ResetCache` advance a settings-specific generation.
Only the current request may install or invalidate a snapshot and notify;
older success, missing-identity or failure completions return no settings.
The gate also rechecks ownership after synchronous notification callbacks, so a
reentrant refresh or reset cannot expose the superseded identity to its caller.

`AnnouncementBar` loads preferences after its first interactive render,
subscribes to account/settings changes and invalidates pending work on disposal.
A replacement settings load blocks dismissal of the previous observation.
The preference service shares one module acquisition; disposal rejects later
work and releases a pending import once it completes, exactly once.

`AnnouncementClientService` consumes the generated `IAnnouncementsClient`.
Authenticated dismissal uses the private self resource and its HAL action,
not a generic settings batch. Anonymous markers remain local under the
tenant-scoped dismissed-edition key and are never merged into an account.
Generic settings paths neither read nor write the protected announcement slots.
An uncertain mutation is reconciled by reads, never automatically replayed.
Only a confirmed result for the still-current account, tenant and observation
may hide the bar. After change callbacks run, dismissal reports success only if
it still owns the displayed state. A newer read that replaces the display
supersedes that success even if the dismissal identity is unchanged. Component
mocks do not certify actual-host behavior.

Dismissal transport ownership survives public-settings invalidation and remains
bound to its captured announcement identity. A refreshed view may display a
replacement edition, but it cannot dispatch the same pending dismissal again.
An unconfirmed attempt records uncertainty for the original tenant, owner and
material edition, whether the replacement read completes before or after
settlement. Once the pending operation settles, a tenant override remains
independently dismissible, and removing it does not clear uncertainty for the
inherited edition. A source epoch change
alone does not change dismissal identity. The bar offers reconciliation only
for the displayed identity, and an explicit read can clear only uncertainty
for that identity already recorded when the read started.
The anonymous marker read result distinguishes a successful empty read from
unavailable storage, cancellation or a lost browser scope. An unavailable read
cannot clear uncertainty. Pending and uncertain guest operations retain their
tenant-local storage identity through sign-in and sign-out, separately from
authenticated account operations. A late guest completion cannot update an
account display; returning to that guest storage still requires the original
operation to settle and an explicit successful read to reconcile it.
Guest writes share one browser marker slot per tenant, so a replacement edition
may display immediately but cannot start another dismissal until the prior guest
write settles. Settlement releases that tenant's busy state without applying the
old marker or transferring its uncertainty to the replacement edition. This gate
belongs to the scoped service and does not claim coordination across browser tabs.
Publication keeps its pending write gate through public refresh too.
An attempted publication that is canceled or uncertain requires an explicit
source read before publishing can be offered again. Late cancellation fences
only the source still owned by that attempt after change callbacks; it does not
invalidate a newer explicit source read. Authentication replacement invalidates
the former account's ownership.

## Announcement Material Editions And Source Ownership

The publication group is a coordinated source value, not independently
replaceable enabled/message/link/revision scalars. Instance and tenant groups
each retain an opaque source epoch, including an empty tenant tombstone after
override removal. Publishing changed material or explicit redisplay issues a new
material edition; visibility and lock transitions preserve that edition while
advancing the affected source epoch.

Resolution selects a complete owner publication. A disabled tenant publication
suppresses instance fallback. Removing that publication resumes inheritance;
an instance lock can mask the tenant source without destroying it. Dismissal
identity is `(current tenant, selected owner, material edition)`, while admission
also verifies the captured source epochs. Thus same-edition hide/show or
remove/restore cycles reject an old observation without redisplaying content
already dismissed under the same identity.

The private command binds the current authenticated user and selected tenant
server-side. It compares the observed publication and expected persisted marker
inside the acquired original settings frame. An already-matching marker returns
without rewriting its row or audit fields; stale observations and marker
conflicts do not write. Ordinary reset cannot erase this specialized marker.
Legacy integer markers are neither interpreted as editions nor backfilled.

Source-specific publication requests capture their original source and carry an
explicit change. Onboarding without announcement intent cannot republish
inherited material. Configuration artifacts carry semantic changes, not runtime
epochs, editions or private markers. C# owns compilation, decisions and private
completion; provider primitives supply the acquired storage boundary.

Announcement import admission also requires an internally issued ownership
reference for the exact store object. The native factory registers its selected
owner, issuer and original authority with concrete validation/completion
callbacks; a public factory forwarding a genuine subject cannot attest a fake
store. Joined proofs and finalizers retain that reference and recheck the live
native owner. The weak-key registry records provenance, not cached successful
authorization or permission to reuse an ended credential lifetime.

The C10b verification ledger records actual commands and remaining acceptance
gates. API schema generation and source compilation alone do not certify HTTP,
generated-client serialization, native provider behavior or hosted UI.

## C04 Semantic Tour Contract

`LearningExperienceCatalog` owns tour material version **2** independently of
`LearningLessonCatalog` and the `learning-core` practice pack, which remain version
**1**. `LearningTourPlanResolver` selects currently applicable steps from the
authored family inventory. `GetLearningTourPlanQueryHandler` serves the private
named-family plan; [API Architecture](API.md#private-contextual-learning) owns its
exact transport fields. A plan is a captured context, not permission to execute
later, and its `TargetKey` is presentation metadata, not an executable selector,
route or expression. No current renderer or UI readiness follows from this catalog.

Event guidance recognizes the creating personal actor's current user as well as
the existing event assignment permissions. A creator need not receive a second
event-role assignment merely to open guidance for their own private draft.
`HumanLearningEventAuthority` supplies the same predicate to
`HumanLearningContextReader` and `HumanLearningMutationPreparation`. Both retain
the original selected-tenant event and actor facts, reject deleted events and
deleted or suspended creating actors, and validate the acquired image again at
final admission. This adds no administrator override or production permission.

Semantic identity is `(StepKey, StepVersion)`, not ordinal position, instruction
copy or target layout. `LearningTourDefinition.AuthoredSteps` retains the full
authored identity inventory while `Steps` contains only applicable identities.
`LearningTourProgress.CarryCompatibleEvidence` carries matching authored evidence
across retained versions even when a step is temporarily omitted from the
applicable plan. Reordering or omitting a step does not erase its evidence; a new
key/version is new work. `CurrentCoverage` is computed against the current
applicable identities and is separate from historical `Outcome`. A preserved
`Completed` or `Skipped` outcome does not prove current coverage. `Complete`
requires evidence for every applicable identity.

`ClaimSemanticTour` binds the accepted plan fingerprint, policy-source stamp,
context key and optional event to the active claim. `RecordSemanticTourAction`
requires those same accepted bindings for claimed actions. Only new explicit
`Progress` renews the 120-second claim; duplicate progress cannot keep it alive.
`Skip` and `Snooze` may dismiss an unclaimed invitation when no live claim exists.
Claim-bound `Skip`, `Interrupt` or `Snooze` can release an owned claim after its
source becomes unavailable or is removed, using its accepted bindings rather
than requiring that removed source to become available again. This cleanup
neither restores preview authority nor accepts progress/completion against a
stale plan.

Suppression, snooze, skip and existing coverage require explicit `Replay` for a
manual claim. Replay preserves historical completed/skipped outcomes and
compatible evidence; nothing automatically replays a tour. Learning remains
optional and is not a hard production gate.

The coordinator uses its accepted receipt to recognize coverage already
recorded for the current family, material and semantic step version. Next can
display that covered step's successor without resubmitting Progress or renewing
the claim. New coverage still requires an accepted server write, and the
original claim must remain live even when advancing over existing coverage.

## Typed Tenant Policy Storage

`LearningGuidancePolicyCodec` is the single strict schema1/
`learning-guidance:1` serializer. It decodes already-acquired document sources
without I/O or authority decisions. Absence returns the immutable Domain default;
malformed or unsupported stored documents fail closed. Canonical serialization
compares policy meaning independently of provider JSON property order or spaces.

`LearningGuidancePolicyReader` resolves the captured document and instance-only
edit-control facts for the private GET. A dedicated closed
`HumanLearningPolicyMutationPreparation` retains the original command, human,
credential, selected tenant, support and authorization route. Its persistence
store compares original document absence/presence and instance control before
Guid CAS, then verifies the accepted semantic/audit image through physical
Serializable settlement and receipt consumption. It neither relaxes the
read-only learning retention lease nor borrows branding provisioning authority.

PostgreSQL guidance storage rights are limited to the selected tenant's
`tenant.learning_guidance`: SELECT/INSERT and UPDATE of payload, stamp and update
audit columns only. No DELETE or immutable identity/key update is granted.
Historical PostgreSQL receipts, not current assurance (server-provider
acceptance is deferred to the backlog above): the actual Runtime positive read
reached the intended42501 denial before these rights were authored. Private policy HTTP checks passed48/48 on their selected
fixture. The post-change actual PostgreSQL Runtime permission/isolation witness
passed, including three privilege-drift rejection/restoration cases.
Credential-only access remains a storage boundary, not proof of original
human authorization. C# preparation/store owns that authorization and workflow.

Intersections with the existing tenant-creation catalog are explicitly
recognized through source-owned guidance column and policy descriptors and an
optional absent-or-complete catalog proof. This recognition adds no Global
creation grant or bootstrap document key. The proof rejects partial rights,
extra mutable columns, grant options, inherited/PUBLIC authority and policy
drift. Fanout consumes the creation proof transitively, so checking only its
direct source relations misses this dependency. A clean C04 fixture passed;
the C05 mismatch was diagnosed before repairing this exact intersection.
The new actual-role tamper/isolation gate passed; full provider and hosted
acceptance are separate.

The branding export read contract composes the same guidance storage owner.
Its catalogue requires the guidance installation to be wholly absent or
complete, independently of whether Runtime still has any document-column
rights. Only the exact direct Runtime guidance grants receive the column-rights
recognition; inherited or PUBLIC rights, grant options, extra columns and policy
drift remain rejected. A leftover guidance policy after all its column grants
are removed is a partial installation, not an absent one. Branding content still
comes through the constrained branding-view owner under forced tenant RLS;
direct Runtime document reads remain limited to that tenant's guidance key.

The effective-policy resolver/store/representation extension passed targeted
Application and HTTP checks. It distinguishes automatic invitation observations from
action eligibility: non-replay Start and Progress/Complete accept current
invitation or manual policy eligibility; explicit Replay requires manual
eligibility. Accepted source stamps and current original-human facts remain
mandatory. Practice uses global enabled/manual-audience rules, with no invented
tour-family mapping. Denial precedes learning-row creation; cleanup remains
available. These checks do not certify rendered learning surfaces.

## Administrator Requirement Evidence

The C05 acknowledgement source adds a separate closed intent to the existing
original-human learning owner. It requires current tenant administration,
required policy, current source/scope/revision and server-authored
`tenant-admin-orientation` material1. It uses the existing learner root rather
than creating a setup aggregate or borrowing a policy-write grant.
Shared-space creation and tombstones do not govern this private evidence.

`LearningRequirementAcknowledgement` retains tenant/root identity, requirement
key/material, acknowledgement time, policy-source provenance and bounded latest
intent/fingerprint. Reacknowledgement reuses the current child's identifier;
current and previous authored material are retained, at most two rows.
Current material stays satisfied after unrelated policy changes, but every
submission and exact replay still requires current authority and source custody.

`HumanLearningMutationStore` derives the permitted acknowledgement transition
from an independently loaded persisted baseline before capturing its completion
image. It compares all retained child scalars, rejects extra evidence or changes
during unrelated intents, and checks the persisted image again after saving and
at final admission. This extends the existing original physical transaction,
identity-erasure exclusion and receipt-consumption mechanism.
The eight Application cases passed. Eleven of fourteen API cases passed on the
initial assembled run; the remaining fixture defects were repaired and four
focused cases passed, including the affected parameter pair. SQLite erasure
passed four cases. Native schema/client regeneration and seven parsed-contract
checks passed. No unchanged suite rerun or hosted acceptance is implied.

Four natively generated `AddLearningGuidancePolicy` cohorts add the child table,
tenant-qualified parent FK and unique tenant/root/key/material index. SQL Server
uses physical NoAction and ordered deletion; other providers use cascades.
This generation receipt is not a database upgrade or full provider acceptance.

## Domain Ownership And Bounds

`TenantLearningSpace` is the tenant's single `learning-core` material-version-1
source. Its unique tenant key resolves concurrent first starts. Removal is a
durable tombstone: a read must not reconstruct the source, and recreation must
be an explicitly authorized operation. `RemovedAtUtc` retains the last removal
even after explicit recreation.

`UserLearningState` belongs to one tenant and one resolved internal `User.Id`,
not a provider subject, device identifier or administrator-supplied owner. It
owns private preferences, tour progress and practice. Tenant identifiers reject
reassignment. No practice-to-production user/actor/event foreign key is added;
actor context is a canonical scalar key.

There are four tour families: Shell, Studio, EventManagement and NormalAi. Each
authored inventory has at most 32 semantic steps and retains only the current and
previous material versions: at most eight tour progress rows and 256 semantic
step-evidence rows per learner. One learner has at most one active claim across tabs. The inactivity
deadline is 120 server seconds. Only an advancing explicit progress step renews
it; retries, unchanged steps, preference writes and practice activity do not.
An invitation may be skipped or snoozed without claiming. Other actions are claim-bound.
Manual replay preserves the earlier completed/skipped outcome.

Practice uses canonical `self` or `actor:{guid:D}` context keys, at most 20
contexts, six recipe keys per context, 1 KiB per record and 128 KiB per learner.
State consists of bounded action/choice identifiers and integers, never arbitrary
prompts or production payloads. An owner can clear a practice in an orphaned
context without regaining preview authority.

Caller-supplied UUIDv7 identifiers and explicit UTC times are retained across the
one original attempt. Exact retained operation receipts are idempotent; changed
payloads conflict. Receipt retention is bounded to the aggregate's latest intent
and each retained child's latest intent, not an unlimited request journal.

## EF Persistence And Isolation

Learning roots, tour progress, semantic step evidence and practice carry the named tenant filter. Repository reads include
explicit tenant and internal-user predicates; knowing a practice UUID does not
authorize its retrieval. Queries do not create either root.

Root `Revision` values and practice `Revision` are application-managed `long`
concurrency tokens. Insert uniqueness is a separate conflict path from EF
update/delete token mismatches. `LearningWriteConflict` contains the narrow
provider exception classification; handlers must receive a typed conflict,
not a provider-specific error or a silent retry.

PostgreSQL's existing migration composition installs fixed learning storage
rights through `PostgresLearningPermissions`. Runtime has CRUD on the five
learning relations under the existing forced tenant RLS. The established Global
erasure purpose receives only SELECT/DELETE on learner roots, with a
purpose-specific all-tenant RLS policy; child disposal follows the foreign-key
cascade. It receives neither practice-detail access nor insert/update authority.
Because the declared Global login is NOINHERIT, the installer grants those two
fixed root rights directly as well as to the existing erasure role. The root RLS
policy still requires current membership in that erasure purpose; direct table
rights do not preserve row visibility after purpose membership is revoked.
The committed erasure fact, exact subject and retained exclusion remain C#
authority. Compromise of that erasure database credential can read/delete learner
roots across tenants; this is the documented application-owned persistence
trade-off, not a second SQL workflow or a subject grant supplied by the client.

Tour and practice rows reference their learner through the composite
`(TenantId, UserLearningStateId)` key. Semantic step evidence references its tour
through the composite tenant/tour key. These relationships enforce child tenant
consistency without a second production-owner cascade route. SQL Server uses
NO ACTION constraints and explicit ordered deletion: steps precede tours and
practices, which precede learner roots. The other providers use the configured
foreign-key cascades. No actor or production user is deleted by learning.

The generated `AddTenantLearningState` migration cohorts belong to the primary,
SQLite, SQL Server and MySQL migration owners. MariaDB consumes the MySQL cohort
but requires independent execution evidence. Migrations and snapshots are
generated artifacts; edit entities/configurations and regenerate instead.

The C04 `AddSemanticLearningSteps` cohorts were generated natively for all four
catalogs. The original SQL Server scaffold exposed a pre-existing owned
foreign-key metadata defect; a separate generator correction and empty physical
checkpoint resolved it before regenerating the learning-only cohort. The other
three cohorts were regenerated after merging develop so their target models
retain upstream mutation-evidence metadata. Complete Up/Down inspection found
only learning changes, and all four catalogs have model-agreement receipts.
These are model-only checks, not physical deployment or full-history migration
acceptance. SQLite migration execution is covered by the current 22/22 SQLite
acceptance; physical server-engine migration is deferred. No database upgrade or
reset is claimed.

## Common Erasure Boundary

`ILearningPrivacyErasureStore` does not grant erasure authority or record
coverage. Its caller is the existing protected erasure workflow.
`PrivacyErasureApplier` first verifies retained recognition and fences the
internal subject. It then purges learning across tenants and proves absence
inside that original transaction, before either its coverage return or native
PostgreSQL return.

Covered retained replay must enter this common applier too. Skipping directly
from retained coverage would leave later private learning rows unexamined.
An absence failure aborts settlement; a rollback retains both the prior learning
rows and the prior coverage state. Provider/native-role and both race-order
evidence remain mandatory before backend completion.

## Closed Simulation Contract

The immutable wire contracts live in `Event.Wire.Contracts/Learning`, namespace
`ISLAMU.Wire.Contracts.Learning`. This follows the project's `ISLAMU` root;
introducing a root `Event` namespace shadows the existing Domain `Event` type.
Enums accept exact named strings only, not numbers or numeric strings. Requests
reject unmapped ownership/effect fields, and published collections snapshot
their inputs. HAL extension data remains available.

`LearningLessonCatalog` owns finite transitions and reconstructs authored
presentation from the persisted machine state:

| Recipe | Allowed choices |
| --- | --- |
| `event-details` | `in-person`, `online` |
| `sessions-program` | `single-session`, `two-sessions` |
| `ticket-capacity` | `capacity-12`, `capacity-24` |
| `attendees-team` | `attendee`, `helper` |
| `publication-lifecycle` | `keep-draft`, `preview-publication` |
| `ai-example-review` | `accept-example`, `reject-example` |

Start/reset persist step 0, selection persists step 1, and confirmation persists
the authored result step 2. Receipts explicitly identify simulation and the
absence of production effects. No live provider, conversation/history, outbox,
production event/order/attendee repository or external-effect dependency belongs
in this execution path.

## Original Human Settlement And Exposure

`HumanLearningMutationPreparation` retains one privately issued intent reference,
original request/principal/credential, selected tenant and stable candidate
identifiers/time. It observes native principal, support and optional event
sources, then acquires and validates them under the store's physical owner.
Event management uses the native owner/manager and explicit update,
registration-management or check-in-management projection, not attendance or
event-creation permission. Support and machine authority cannot replace self.

`HumanLearningMutationStore` uses the existing
`ExecuteOriginalOwnerIdentityMutationAsync` recognition scope and
`IOriginalOwnerSettlementBoundary`. Co-located SQLite retained authority is the
physical owner; separate authority encloses the selected primary owner. This
retains the single-attempt semantics while adding original retained-gate custody,
disposal and opaque receipt consumption. It does not widen the instance tenant
preference port or introduce a generic caller-supplied transaction delegate.

The expected EF scalar image is captured before saving and compared against
no-tracking persisted roots/children during final admission. Native source
validation and terminal credential, event-assignment and claim clocks run at the
actual commit. Nonlearning changed entities are rejected. Exceptions after a
settled receipt remain unknown outcomes instead of becoming a safe-to-retry
business rejection.

For separate authority storage, source authorization linearizes at the primary
database commit. The store switches the authority's final synchronous check to
original mutation-reference, request, principal, tenant and credential-lifetime
custody only after consuming the issuing owner's exact committed receipt.
Source leases still require the original Serializable transaction before that
commit; they are not reused after their transaction locks have been released.
The retained identity gate and asynchronous custody checks remain active through
authority completion. A later custody failure remains an unknown outcome and
must not trigger mutation replay.

Preparation truncates candidate transition time to microsecond precision shared
by the supported providers. Image comparison canonicalizes UTC kind but does not
discard timestamp values. The expected tracked-entity inventory is also retained
before saving, so an additional owner or entity introduced by a save extension
cannot become an unnoticed `Unchanged` entry after persistence.

Private reads hold the original retained-authority gate through settlement and
reject authority-first user-erasure facts even while local account, membership
and learning rows still exist. Principal facts include organization/group
placement suspension; final source comparison therefore fences that revocation
without requiring event publishing authority.

The native shell's Studio setting/managed actors and normal-AI configuration
readiness supply contextual tour availability. Credential readiness resolves
before physical ownership, never by opening an AI conversation under a database
transaction. Synthetic AI review is independent of live provider readiness.

`ILearningSourceRetention` observes the actual selected tenant's workspace
settings, guidance document (including actual absence) and policy/governance
sources. `LearningSourceRetention` acquires their issuer-bound lease on the
original selected Serializable owner and retains the source image, connection,
transaction and human lifetime through final admission. Revalidation compares
the actual source image; a caller's expected fingerprint or detached
`LearningSourceFacts` cannot replace the lease. Normal-AI capability is observed
outside the transaction, not a credential-validity lease or a guarantee that a
provider will remain callable. Original human credential validity remains a
separate terminal admission check.

Before exposing `/api/learning`, the native Application/API slice must prove
current human and tenant authority, exact selected-context/original-transaction
custody, retained erasure exclusion, completion-image validation and terminal
credential/claim deadlines. Closed commands must not accept caller delegates or
a reusable authorization grant.

Private GET handlers must require the current human despite controller-level
`[AllowAnonymous]`, return `no-store`, and expose only server-authorized HAL
actions. Writes use `[Authorize]`; support sessions, machine credentials,
foreign/stale scopes and stale revisions must fail closed. Generated OpenAPI and
clients follow those verified routes, not hand-maintained parallel DTOs.

The route and retry details are documented in
[API Architecture](API.md#private-contextual-learning). Scope stamps partition
late responses; they are not grants. A mutation receipt includes affected `Id`,
scope stamp, learner/resource revisions and only its authorized private state.

The [operator guide](../public/documentation/readme/getting-started/contextual-learning.md)
describes the adopter boundary. The task context records actual commands,
evidence and open gates; source structure alone is not acceptance.

## Verification And Release Readiness

### Current C04 Evidence And Limits

This semantic contract has targeted backend verification, not release
certification. No UI has shipped; no hosted assurance or final provider/migration
assurance is complete.
The current reported passing evidence is 14 semantic Domain cases and 27
migrated original Domain cases rerun after dead ordinal removal. The eight-case
final-admission class also passes, including native injected-child rollback.
Earlier evidence includes seven SQLite model cases. These narrow receipts do not
establish all actual-role behavior or the full provider matrix.

On disposable SQLite storage, the initial and semantic generated cohorts
round-tripped Down/Up twice. The check verifies all five tables, current columns
and unique indexes, unchanged unrelated tables, and empty migration history.
It executes native generated operations without fabricating earlier migration
receipts; the separate full-history gate remains required.

The native read-purpose correction passed all 13 learning HTTP contract cases
on SQLite, including authenticated, private plan reads without materializing
learner or policy rows. Separate bounded runs passed nine operation cases,
four race cases, two lifecycle cases and two actor-context cases. Four
generated-learning contract cases passed after
native schema/client regeneration. Those checks guard the named plan route,
closed action/snooze enum tokens, source-bound semantic inputs, and populated
plan HAL shape; the generated client also compiled in Release. These receipts
do not prove PostgreSQL source retention or the full provider matrix.

The nine-case actual-role run failed during fixture setup, before source-retention
assertions. A focused retry and an untouched-baseline probe both reproduced
PostgreSQL `42501` on `authority_counter` during genuine Local account enrollment.
The selected co-located Runtime authority storage-permission profile remains an
unresolved prerequisite; no original-human source-issuer assertion Red or Green
is claimed from those setup failures. A separate storage-only test, using the
fixture's genuine restricted Runtime tenant factory without human authentication,
reached the intended missing-retain-function rejection. The fixed retain-only
entrypoints are implemented in the existing ordinary/mixed catalogs. Five
storage-only cases passed with the actual Runtime login: successful original
Serializable retention, reader-role restrictions, and wrong-tenant/isolation
rejections. The mixed reader role grants only the closed learning retain/read
routines, not mixed-settings writes, direct document-table access or Global role
membership. An additional actual-Runtime probe confirmed direct guidance-table
SELECT is denied. The implementation therefore uses a fixed selected-tenant
guidance projection with exact native body/ACL attestation. Its absence/direct
table denial case and full six-field document image/foreign-tenant rejection
case pass. Two deterministic independent-backend anchor-exclusion cases also
pass: ordinary and mixed anchors reject exclusive acquisition while Runtime
retains them and permit it after settlement.
These entrypoints retain revision anchors and issue no settings or learning
mutation authority. The original co-located fixture failure above remains a
historical, separately quarantined receipt.

The dedicated external privacy-authority profile subsequently passed both real
original-human cases: retained-source acquisition/validation and rejection after
an independent guidance insertion. Separate login prerequisites preserved
birth-data restrictions and passed eight actual-role continuity cases. Setup
now precedes the tests' unchanged 60-second source-operation deadline.

Native guidance command construction also exposed repeated expected-body
generation at about 15.5 seconds per call. `PostgresMixedSettingsContract` now
memoizes only expected attestation SQL using a weak context key and immutable
five-login enrollment key. The context fixes model/schema/provider inputs;
sequential EF context use remains required. No database state, readiness result,
guidance image, tenant, principal or transaction is cached. Every invocation
still executes live body/hash/catalog/role/grant checks. An actual Runtime
cold/warm-read witness passed, then independently changed the installed routine
through the owned fixture's bootstrap Migrator and verified exact body-drift
rejection. This is not restricted-Migrator or full-provider certification.

After the develop merge, targeted Application learning cases and the corrected
client clock cases compiled and passed; the older compilation failures below
remain historical receipts, not current assertions. Fresh API export, native
client generation and Release compilation passed, as did all four semantic
generated-contract cases. Main owns execution, the triad's exact commands and
transient monitor IDs, final assurance and commits.
No database upgrade or reset is claimed. Pending evidence must not be inferred
from generated artifacts, earlier
counts or source inspection.

### Renderer Admission And Contribution Ledger

GuideFlow 1.0.1 is selected following the developer's 2026-10-31 confirmation of
MIT and instruction to retain it. Selected-graph and hosted conformance remain
execution gates. On 2026-10-30, exact 1.0.1 catalog
metadata declared MIT/net8.0, and a streaming archive digest matched the catalog
SHA512. This is provenance evidence, not dependency or hosted-behavior admission.
The [source-free admission record](../../dev/active/contextual-tenant-onboarding/contextual-tenant-onboarding-renderer-admission.md)
contains sources, integrity evidence, notice/graph limits and remaining checks.

| Evidence class | Current disposition |
| --- | --- |
| Verified renderer capability | Exact native package restore and Release component compilation; deterministic core/host lifecycle tests. Actual browser behavior remains unverified |
| Documented, not verified on the pinned artifact | Earlier public-API research records lifecycle/cancellation, navigation/state, async content and optional local storage |
| Reproduced generic gap | None; no missing hook or contribution is inferred |
| Event-owned responsibility | Tenant policy, HAL/authorization, original identity, claims, progress, erasure and presentation arbitration |
| Accepted/deferred action | Developer confirmed MIT and retained exact 1.0.1 on 2026-10-31; install and implement against the supplied GuideFlow interface skill, then verify graph, host modes and accessibility |

The earlier metadata audit changed no package input or lockfile. No upstream message was sent. Subsequent
implementation must receive the sanitized requirements in a fresh context;
the research context expanded a README usage example and is not an
implementation context from that point onward.

The client now registers one scoped `LearningOnboardingCoordinator`, a
`LearningTargetRegistry` and a narrow renderer bridge to `LearningTourHost`.
Actual layout/Studio/event-navigation/AI owners publish post-render element
references with their current context generation and remove departed targets.
The shell binds authenticated private learning only after resolving its tenant;
public prerender does not load that state.

The server's current `tour-plan` HAL relation gates reads and renderer mounting.
Due-family observations cause a fresh automatic **invitation read**, never an
automatic claim. Explicit Start claims; accepted semantic progress controls
Next. Skip and the closed snooze durations use the original source without
claiming an unstarted tour. Help replay requests a fresh plan before explicit
start. Current-scope, target, policy, expiry and disposal fences prevent old
continuations from opening or writing in a replacement context. Renderer
persistence is disabled and navigation cannot substitute for server progress.

Native package locks and the [dependency decision](legal/dependencies/guideflow.md)
record exact 1.0.1. Selected local host verification uses Standalone SQLite with
Environment authority. The selected testing authority now passes native startup;
normal setup, mandatory password replacement and persistent authenticated
administration are verified. The host serves the selected renderer CSS and
JavaScript module, but those metadata checks do not certify overlay execution,
keyboard/focus behavior or accessibility. Missing authority still fails closed;
the local testing receipt is not production restore-custody evidence.

### Historical Backend Receipts (Before C04 Semantic Changes)

The following receipts are preserved as historical evidence, not current C04
release proof. In particular, earlier generated-schema/client and provider
passes do not certify the changed semantic wire contract or migration cohort.

The backend has real HTTP, database and restricted-role evidence. This is not a
green whole-solution release: independently reproduced baseline failures still
block the complete provider and architecture gates. No warning, assertion or
native authority check was suppressed to obtain the scoped results.

Fresh Release builds of the Persistence integration, API integration and
Architecture test projects passed with project references enabled:

```bash
dotnet build tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release --no-restore --verbosity quiet --nologo --tl:off
dotnet build tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --no-restore --verbosity quiet --nologo --tl:off
dotnet build tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release --no-restore --verbosity quiet --nologo --tl:off
```

| Surface | Observed evidence | Boundary |
| --- | --- | --- |
| Domain | 27 learning cases passed, including the observed confirmation-step Red and its repair. | Pure in-memory state and bounds, not native authorization. |
| HTTP | All 30 distinct learning cases passed. After the privacy-owner move, all 4 actual race/pool cases and both retained-erasure order cases passed again. | The native HTTP fixture uses SQLite; this does not prove the full human writer on every engine. |
| Generated contracts | Final rebuilt-capture suite passed 27/27 in one run, including the 3 learning schema cases. An earlier missing-assets setup failure was corrected by the required restore. | Exact generated JSON shapes, operation IDs and closed enum tokens; no hand-edited schema/client. |
| Architecture | All 5 new learning boundary cases passed. Affected authorization, naming and provider-boundary reruns contain no learning or `TenantRepository` violation. | The full suite is still blocked by the 7 baseline failures described below. |
| SQLite | 9 provider cases, 4 erasure cases and the generated-cohort round trip passed; final erasure rerun passed 4/4. | The full historical migration chain remains blocked before learning. |
| PostgreSQL 16 | 8 provider cases, 4 erasure cases and both full-history and generated-cohort migration cases passed. | Tenant retirement uses the existing fully enrolled PostgreSQL 18 fixture and is a separate storage-owner check. |
| PostgreSQL 18 restricted roles | All 3 Runtime/Global cases passed: actual tenant RLS, retained-fact root purge, and denied child-detail/insert authority. | Native retained-role setup uses the current model; it does not certify the retained context's historical migrations. |
| PostgreSQL 18 tenant retirement | The actual repository path fails `discovery_traversal_runtime_table_access` before learning deletion. The unchanged positive traversal case fails identically on untouched `develop`. | Blocked existing native discovery contract, not a passing learning cascade or a reason to change credentials. |
| SQL Server | All 9 provider cases, 4 erasure cases and the generated-cohort round trip passed. After primitive extraction, final erasure 4/4 and tenant retirement 1/1 passed again. | The full historical migration gate remains baseline-blocked. |
| MySQL / MariaDB | Both 15-case gates were physically attempted; both stop at the same pre-existing schema failure. | No learning runtime or migration pass is claimed for either engine. |

The existing anonymous adversarial review identified admission ordering, retained
read exclusion, placement suspension, provider timestamp precision, save-time
write inventory and affordance consistency concerns. The implemented repairs
retain the native owners rather than bypassing their guards. HTTP regression
cases prove successful settlement and deterministic rejection/rollback; they do
not turn unexecuted provider scenarios into passing evidence. The complete
release review remains blocked while the baseline gates below are red.

### Reproduce The Targeted Runtime Gates

Use the freshly built test executable, a private results directory and exact
TUnit filters. Native provider fixtures require the explicitly selected
`Database__Provider` and approved environment-injected Migrator configuration.
SQLite also requires a persisted local path in `Database__Database`; the fixture
creates its own unique disposable database instead of modifying that source.
Never put credentials into a command committed to the repository.

```bash
dotnet tests/Event.API.IntegrationTests/bin/Release/net10.0/Event.API.IntegrationTests.dll --treenode-filter '/*/*/*Learning*/*'
dotnet tests/Event.Persistence.IntegrationTests/bin/Release/net10.0/Event.Persistence.IntegrationTests.dll --treenode-filter '/*/*/*LearningProviderContractTests/*' --minimum-expected-tests 9 --maximum-parallel-tests 2
dotnet tests/Event.Persistence.IntegrationTests/bin/Release/net10.0/Event.Persistence.IntegrationTests.dll --treenode-filter '/*/*/*LearningErasureTests/*' --minimum-expected-tests 4 --maximum-parallel-tests 2
dotnet tests/Event.Persistence.IntegrationTests/bin/Release/net10.0/Event.Persistence.IntegrationTests.dll --treenode-filter '/*/*/*LearningMigrationRoundTripTests/*' --minimum-expected-tests 2 --maximum-parallel-tests 2
dotnet tests/Event.Persistence.IntegrationTests/bin/Release/net10.0/Event.Persistence.IntegrationTests.dll --treenode-filter '/*/*/*LearningPostgresPermissionsTests/*' --minimum-expected-tests 3 --maximum-parallel-tests 2
dotnet tests/Event.Architecture.Tests/bin/Release/net10.0/Event.Architecture.Tests.dll --treenode-filter '/*/*/*LearningDependencyBoundaryTests/*' --minimum-expected-tests 5
```

Native fixture startup and fresh compilation took minutes, exceeding the nominal
fast-loop targets. Preserve independent passing slices and rerun only cases
affected by a subsequent change or a corrected setup; do not hide cold-start
costs or label a generated-cohort pass as a full migration-chain pass.

### Quarantined Baseline Gates

On November 1, 2026 the explicitly requested functional Standalone testing host
made the SQLite source-owner rebuild defect a direct startup prerequisite.
The native generator repair now passes all four focused real-engine cases
(including rejection of existing invalid ownership) and the genuine
`GeneratedLearningMigrationAppliesTwiceDownAndUpWithRealSchemaObjects` case.
Historical generated migrations remain unchanged. The earlier failure below is
preserved as its baseline receipt, not the current SQLite result. The separate
repeated-generation SQL-equality check still fails on the unchanged pre-repair
binary and remains quarantined; its assertion was not weakened. This does not
certify the unrun server engines or hosted audience/accessibility behavior.

The final source assurance rerun on October 31, 2026 passed SQLite provider
contracts (9/9), semantic persistence (7/7), erasure (4/4) and the generated
three-migration learning cohort (1/1). The separate full-chain case again failed
before learning setup with the foreign-key mismatch recorded below: 21/22 total,
not full SQLite migration acceptance. Each class ran separately through
`dotnet tests/Event.Persistence.IntegrationTests/bin/Release/net10.0/Event.Persistence.IntegrationTests.dll`
with `--treenode-filter "/*/*/*<Class>/*"`, its exact minimum count (9, 7, 4 or 2)
and `--maximum-parallel-tests 1`, selecting `Database__Provider=Sqlite` and the
Environment authority. The final four server-engine runs remain unexecuted
because approved Migrator inputs are absent; earlier receipts do not certify
the final source on those engines.

Each failure below was physically reproduced on untouched `develop` at
`20737e450db0df748b3e5737bcb3405f54c37cd8`. Repair belongs in a separate
workstream; the learning backend does not weaken these gates.

| Existing failure | Effect on acceptance |
| --- | --- |
| `tests/Event.Application.UnitTests/Features/SetupLive/SetupLiveApplyContractTests.cs:6` repeats a using directive (`CS0105`). | Application tests cannot compile; the authored learning unit slices remain unrun. |
| SQLite migration `20261019145153_AddNativeModerationSourceOwners` has an `ef_temp_ie_event_report_signals` / `ie_event_report_external_links` foreign-key mismatch. | Fresh historical migration cannot reach the learning cohort. |
| SQL Server `ExploreDbContext` reports pending model changes. | Full historical SQL Server migration acceptance is blocked. |
| MySQL and MariaDB reject `CREATE TABLE ie_moderation_child_age_policy_sources` with `ERROR 1118` (row too large). | Common schema setup blocks all 15 learning cases on each engine. |
| Existing Global retained-subject workflow fixture fails `tenant_lease_not_bound` before learning assertions. | Its two integrated workflow cases are not certified by the separate passing restricted-role learning tests. |
| `CoLocatedPrivacyErasureAuthorityDbContext` reports pending model changes. | Current-model native-role setup is not historical migration proof for retained authority. |
| Untouched architecture suite passes 682/689, with 7 moderation/legacy authorization-inventory, naming, raw-EF/direct-ADO/provider and PII-inventory failures. | The complete architecture gate remains red. Initial feature run passed 686/694; subsequent scoped repairs remove the learning-specific deltas without rewriting baseline inventories. |
| Existing positive `PostgresDiscoveryTraversalTests.OrdinaryRuntimeCapturesReferencesAndReadsThemWithoutPrivateTableAccess` fails `55000: discovery_traversal_runtime_table_access`. | Native PostgreSQL tenant retirement cannot reach learning deletion. Its reservation primitive requires the enrolled Runtime login and forbids direct table rights, while the existing repository subsequently performs direct discovery-row deletes. Switching to Migrator cannot satisfy that Runtime-only contract. |

The enrolled native PostgreSQL fixture uses version 18. Its existing `MAINTAIN`
privilege contract fails on version 16 (`22023`); successful primary-model
PostgreSQL 16 migrations must not be described as native-role acceptance on 16.
The provider storage contract uses the selected Migrator and real
`TenantRepository.Delete`; only the separate Runtime/Global tests establish
restricted-login authority.
