<!-- ABOUTME: Primary documentation for the Privacy Erasure Authority, its concrete meaning, and storage topologies. -->
<!-- ABOUTME: Explains EmbeddedSqlite, CoLocated, and ExternalDatabase modes and guides self-hosters through topology selection. -->

# Privacy Erasure Authority & Storage Topologies

> **Audience:** Operators | Self-Hosters | Contributors | AI agents
> **Status:** Implemented
> **Owner:** Security / Platform
> **Last Verified:** 2026-08-27
> **Source Anchors:** `src/Explore.Application/Configuration/PrivacyErasureOptions.cs`, `src/Explore.Application/Services/RetainedAuthorityPrivacyErasureWorkflow.cs`, `src/Explore.Application/Services/PrivacyErasureApplier.cs`, `src/Explore.Persistence/Privacy/ErasureAuthority/EmbeddedPrivacyErasureAuthorityStorage.cs`, `src/Explore.Persistence/Privacy/ErasureAuthority/Repositories/EmbeddedPrivacyErasureAuthorityRepository.cs`, `src/Explore.Persistence/Privacy/ErasureAuthority/Repositories/EfCorePrivacyErasureAuthorityRepository.cs`, `src/Explore.Persistence/Privacy/ErasureAuthority/PrivacyErasureAuthorityDbContext.cs`, `src/Explore.API/BackgroundServices/PrivacyErasureStartupGate.cs`, `src/Explore.API/HealthChecks/PrivacyErasureReadinessHealthCheck.cs`

---

## 1. Concrete Meaning of Privacy Erasure Authority

The **Privacy Erasure Authority** is the single platform-wide engine responsible for orchestrating User erasure, enforcing anti-resurrection fences, maintaining payload-free audit proofs, and settling external provider side-effects.

Rather than executing ad-hoc SQL deletions, the platform operates on an **authority-first, replayable contract**:

```text
erasure request -> append authority fact (committed first)
                   |
                   v
         establish user fence
                   |
                   v
 serializable application transaction:
   +--> apply local PII hard-deletes & anonymization
   +--> update local application mirror & checkpoint
   +--> materialize protected provider outbox work
   +--> invalidate cache authority
   +--> persist receipt hash
                   |
                   v
 return 202 Accepted + short-lived receipt
                   |
                   v
 post-commit specialized provider outbox settlement
```

### Core Invariants

1. **Authority-First Ordering**: An immutable, policy-versioned authority fact is recorded and committed *before* local PII disposal or remote provider work begins.
2. **User Fencing**: Establishing a fence prevents raced writes, background workers, or cache rematerializers from recreating PII for a pending or erased subject.
3. **Atomic Local Settlement**: Local PII hard-deletes, anonymizations, actor tombstones, application mirror/checkpoint updates, and protected provider outbox materialization execute within the original serializable erasure transaction. The retained authority fact, local fence, and fenced saga/receipt state can already be committed; a failed local settlement does not undo that durable recovery intent.
4. **Truthful Asynchronous Contract**: Initial requests return `202 Accepted` alongside a short-lived `ErasureReceipt` authentication token. Status polling (`GET /api/privacy-erasure/status`) requires the receipt token and returns non-cacheable (`private, no-store`) bounded phase codes.
5. **Startup & Restore Replay**: At application startup, the startup gate replays all authority facts missing from the local checkpoint before serving traffic.
6. **Bounded Retention**: The authority publishes a PII-free high-water/floor state. Compaction deletes only an expired contiguous prefix, preserves and pseudonymizes held evidence, and advances the floor in the same transaction.

### Serialized Enrollment And Erased-Subject Fencing

Embedded authority state reads inside serialized enrollment reuse that
enrollment's original context and transaction, as retained-fact reads do.
Opening a second reader there can either block on the counter or observe its
pre-enrollment state. Reused reads neither commit nor dispose the writer;
outside enrollment they retain independently owned read contexts. An aborted
enrollment rolls back its facts and counters together.

User-detail reads check `IPrivacyErasurePresenceReader` before cache access and
again after the awaited cache read. Its persistence adapter uses the existing
independent Global factory and only the saga's subject column to answer presence;
it cannot materialize receipt hashes or workflow state. The original Runtime
profile owner and the workflow repository's transaction ownership remain intact.
A detected saga withholds the profile, and a fence observed after cache access
also evicts that cached entry. No new database grant or migration is required.

Profile materialization uses `IUserProfileReader`, not the transactional
`IUserRepository.GetUserWithDetails` aggregate query. Its Global projection reads
only identity names/email/verification/stamp and actor presentation scalars.
The fixed Global read manifest adds the required name and presentation columns;
it does not add birth-date or collection-receipt reads, email-evidence graphs,
or Runtime account privileges. Global credentials can read these declared
profile columns across accounts; application authorization controls disclosure.
Managed storage is resolved separately through the original Runtime
`IStorageObjectRepository.GetForGenericAccessAsync`, retaining the request's
tenant filters and publication checks on every live re-projection.

The expanded fixed manifest is a pre-release installation change. Old partial
enrollments remain rejected by the existing native catalogue checks; validate
against fresh development enrollment rather than adding ad-hoc grants or
relaxing attestation. No EF schema migration is introduced.

`PrivacyErasureService` establishes the sanctioned instance execution scope before
constructing the mutation workflow. It acquires Human security custody before
Discovery disclosure custody and holds both through settlement. An already
selected matching Global owner can be borrowed; stale, mismatched, or reversed
custody is rejected rather than replaced with a fresh context. Owned custody is
released in reverse order, with the execution scope released last. This storage
coordination grants no additional actor permission: the original CQS caller and
authorization policy remain authoritative. Receipt authentication and status
reads retain their existing scope and do not acquire mutation custody.

Durable intent and local disposal have distinct commit boundaries. The retained
authority fact, local fence, fenced saga/receipt metadata, and eligibility
revocation may survive an interrupted disposal. Within the erasure transaction,
private homes and profiles, authentication tokens, disclosure changes, local
coverage/checkpoint updates, and protected provider work settle together. A
failure after saving a checkpoint but before commit rolls those transaction
changes back. Replay uses the retained intent and fence to retry that work;
it must not interpret a saved but uncommitted checkpoint as completion.

The portable repository removes the exact subject's authentication tokens across
tenants, including rows hidden by ordinary business visibility, in that same
transaction. It resolves profile PII through the original context's tracked
identity before hard deletion, including residual PII belonging to an already
deleted user. The subsequent user tombstone read is profile-free and does not
require a Local identity provider. These purpose-specific operations do not
weaken ordinary repository tenant filters. The PostgreSQL native settlement
branch and its existing permission controls remain separate and unchanged.

Private-home disclosure settlement retains an immutable observation of the
original persisted subject, home IDs, tenants, and location kinds. That
observation is bound to the original context, connection, serializable
transaction, and native custody; it is storage evidence, not business
authorization. Its lifetime encloses both native save capture passes and the
held owner reread. Failure, cancellation, reset, or disposal invalidates it;
ordinary writes and unrelated locations retain their normal tenant checks.

Local disposal also retains HTTP/AI idempotency key rejection fences. Both
`UserLocationPrivacyErasureRepository` and the PostgreSQL subject-disposal policy
match canonical dashed and compact User UUID strings, set the receipt to
response-unavailable, and clear its User linkage, request metadata, fingerprints
and response payload. Only the tenant/key identity, receipt identifier and
lifetime metadata remain. Deleting the row would let another principal acquire
an already-used key after a potentially committed business effect.

The scrub executes inside the original erasure transaction. A failed settlement
rolls it back with the other local effects; replay applies the same scrub again.
Later request lookup cannot recover the erased payload or manufacture ownership:
the retained key produces a mismatch against the erased descriptor. This is
separate from the short-lived `ErasureReceipt` capability used for status polling.

`PrivacyIdentityFenceOperation` serializes external enrollment through
`IPrivacyIdentityFenceAuthority` before binding resolution and holds the
authority gate through the application commit. This gate is keyless. Ordinary
erasure appends its old internal-subject fact through `IPrivacyErasureAuthority`
before primary deletion; it does not capture reusable provider fingerprints. Sync,
instance/configured onboarding, DID bootstrap and managed external administrator
provisioning all use this gate. Native Local identity continues to use its
credential-operation receipts and User UUID fences.

Before linking to an existing user, each external writer also checks the indexed
retained subject fact under that gate. This closes the interval between retained
append and saving the primary saga: a different external key cannot join the
erased user while its primary UUID fence is not yet visible.

Dedicated SQLite holds a real write transaction. CoLocated SQLite enlists the
application context in that same connection/transaction; `EfCoreUnitOfWork`
recognizes only this explicit enlistment, while ordinary nested transactions
remain rejected. CoLocated PostgreSQL locks the authority counter row in its
transaction. External PostgreSQL retains function-only runtime privileges through
`PrivacyIdentityFenceDatabaseContract`; it does not grant raw table access.
No fingerprint secret is resolved or validated by ordinary enrollment, erasure
or startup replay.

For co-located PostgreSQL, the application Runtime identity owns the authority
connection. After migrating that model, the Migrator installs its fixed storage
contract through `PostgresCoLocatedPrivacyAuthorityStoragePermissions`. The
contract permits the mapped counter, retained intent and identity-fence
operations used by the C# authority. It does not confer schema ownership,
grant options or permissions on unrelated application tables. Counter deletion
and updates to its singleton, store identity and recovery generation remain
outside ordinary Runtime rights.

Installation and readiness reject incomplete or excessive rights rather than
repairing drift by silently expanding access. The original serialized authority
transaction, recovery gate, final custody checks and actor authorization remain
application responsibilities. Co-location shares the application credential
boundary: protection against a stolen Runtime credential requires a separately
selected authority topology, not a claim that column grants enforce C# workflow
authorization.

Recognition erasure checks subject existence with filtered `AnyAsync` after
acquiring the ordered user fences under the original identity transaction.
It does not materialize the unused `User` aggregate and its private profile.
The subject predicate, query filters and missing-subject refusal are unchanged;
the narrow erasure purpose receives no additional private-table permissions.

After the original key-lifecycle enlistment succeeds, recognition capture
explicitly adds its newly minted material rows to the EF context. Their assigned
identities remain unchanged; attaching them through an existing pending aggregate
must not turn them into updates of nonexistent rows. Completed material receipts
still return through the existing early path without regenerating their children.
The append lease verifies keys and the restore floor before the retained append.
Binding then rereads the exact retained fact and rechecks canonical material
under the same original transaction, without resolving keys against the new
authority head that intentionally precedes replay. The original settlement
deadline still applies; recovery of a previously committed fact remains separate.
For an acknowledgement lost during the same invocation, the application retains
the observed fact only as a lookup hint. Recognition reconciliation opens a fresh
identity gate, authenticates that exact retained fact and committed recovery
tuple, and commits its primary binding before releasing the gate. A sequence
beyond the current head returns to full append qualification; retention loss,
conflicting facts and changed recovery state fail closed. Borrowed SQLite
transactions remain owned by the identity gate. This is not new startup-recovery
proof; ordinary retained replay remains responsible for process restarts.
Binding and recovery require the original key obligations to exist; they cannot
reconstruct deleted custody from capture rows. A pending request whose qualified
contributions have disappeared binds the exact fact without inventing an empty
material receipt, using the same no-longer-required transition as normal append.

Tenant enrollment may attach a newly qualified continuity binding to its hidden
capture row without exposing that row to ordinary tenant queries. Qualification
captures the original context, tenant, connection and serializable transaction
before its first asynchronous read. An invocation-local permit belongs to the
exact binding object, its complete scalar values and the original qualification
deadline. Save validates those coordinates before considering an Added parent;
copying the binding or staging its parent cannot confer authority. Failed staging
revokes the invocation's permits and detaches its additions. This exception applies
only to the new binding's capture reference; tenant filters and other references
retain their existing checks.

PostgreSQL's mixed-settings authority guard resolves its fixed routine signatures
through an uncorrelated `VALUES` query in the two catalog exclusion predicates.
This keeps signature resolution independent of the scanned catalog rows while
preserving the same `NOT IN` null semantics, ownership and privilege checks.
Earlier missing-routine checks remain mandatory. Authority is still checked
within each statement; no result survives into a later statement. The normal
native-contract installation path refreshes the routine body without changing
tables, retained erasure facts, checkpoints, permissions or command timeouts.

Recognition eligibility expiry enters a zero-retry execution strategy before
acquiring either the retained identity gate or its independent primary
transaction. It refuses an ambient replaying strategy without changing the
provider's configured retry policy. Expiry reports its count only after both
owners return successful completion; a lost commit acknowledgement does not
authorize another attempt. Primary-operation and primary-disposal failures are
retained together. On shared SQLite, the identity gate remains the transaction
owner: expiry neither commits nor disposes that borrowed transaction, and a
failed pass marks the enclosing identity transaction failed. This is not an
atomic transaction across independent databases.

Recognition key-lifecycle mutations and material pruning use the same
non-replaying boundary before acquiring their identity and primary owners.
Purge-receipt expiry also uses a zero-retry scope for its own primary transaction;
it deliberately makes no external authority call, so an authority outage cannot
extend an expired proof. The configured provider retry policy remains available
to unrelated operations. Native completion failures propagate without replacing
the original transaction or silently starting another pass.

Replay validates retained floor, high-water, sequence continuity and checkpoint
identity before purging old-subject records. It does not scan reusable provider
identities and append erasure facts for a different fresh User UUID. After normal
erasure removes bindings and identity-email ownership, otherwise admissible
external authentication may automatically create a fresh account with the same
provider identity or released address. It never restores the old internal ID,
profile, permissions, private history or consent. Trusted correlation and
verified-address conflicts still apply.

Preserve the supported authority backup and compaction contract, including
`MaximumBackupHorizon + AuthorityRetentionSafetyMargin`. An unavailable authority
or invalid restore sequence still fails closed; permitting a fresh account is not
permission to bypass replay or restore erased old-subject data.

### Reserved Moderation Recognition Configuration

Standalone SQLite recognition retains an exclusive handle on its physical
primary database for the owner's lifetime and verifies exclusion with a competing open.
Linux error 11 from that competing open is a contention result, alongside the
existing sharing violation mapping. Other I/O failures still reject topology;
the change does not admit a second writer or an in-memory recognition database.

`PRIVACY_ERASURE_IDENTITY_FENCE_KEY` and
`PRIVACY_ERASURE_IDENTITY_FENCE_KEY_ID` remain optional reserved configuration for
future moderation recognition, not mandatory ordinary-erasure startup inputs.
Their approved Infisical location is `/api`. If the explicit key provider is
invoked, it requires stable Base64-encoded key material and its matching nonsecret
ID; no ephemeral key, source-code credential or silent fallback is supplied.
Live rotation remains unsupported.

The existing fingerprint payload/index contracts and key commitments are not
overwritten by keyless enrollment. They do not constitute an implemented ban
ledger, and an erasure fingerprint must not be interpreted as a sanction. Future
moderation needs its own purpose, retention and expiry contract. The accepted
future policy permits restricted authenticated sessions for existing banned
accounts, but rejects provisioning of an identity deleted during an active ban.
No banning or strike-history enforcement is activated by this correction.

### Verified Identity Email Ownership

Account correlation returns an ID and its correlation decision through
`IdentityAccountResolution`; it does not load a personal profile. Both subject
observations use the filtered identity-enrollment projection, including the
second observation inside synchronization's account transaction. Claim and
binding checks still precede account admission.

For an existing account, `IIdentityEmailMirrorWriter` prepares the email mirror
before claim reconciliation. Persistence reads only the permitted identity
fields and birth-date revision, retains their original snapshots, and exposes a
single-use prepared owner rather than a partial `UserPii`. Applying that owner
preserves the original context, tenant lease, physical connection and transaction.
Email proof changes and the mirror save share that transaction; account-stamp or
birth-date-revision conflicts refuse the save. The operation neither reads nor
writes the declaration or its collection receipt, and conflicting address
ownership preserves the existing email mirror.

`UserIdentityEmailClaim` and `UserIdentityEmailEvidence` are subject-owned PII,
not retained audit evidence. `PrivacyErasureApplier` invokes
`IUserPrivacyErasureRepository.EraseIdentityEmailOwnershipAsync` after protected
provider work has been materialized and before deleting external account
bindings or `UserPii`. `UserLocationPrivacyErasureRepository` explicitly deletes
all proofs by `UserId`, including invalidated proofs, then deletes the subject's
claims. Owner-qualified foreign keys make this subject predicate cover the
claim/binding graph without enumerating another account's evidence. The
binding-to-proof foreign key is restrictive to avoid SQL Server multiple
cascade paths; binding deletion must not precede proof disposal.

These deletes share the existing serializable settlement transaction, retained
authority fence, policy coverage and replay checkpoint. A failed settlement
rolls back claims/proofs with the other local PII while the committed authority
fact remains available for replay. Restoring a primary backup restores neither
authority nor permission to recreate PII: startup replay removes restored
claims/proofs before admitting traffic. Identity synchronization and proof
writers must honor the existing subject fence in their serialized mutation;
releasing an email claim does not release an erased subject's fence. The
machine inventory classifies the normalized address and proof linkage,
observation and activity fields as hard-delete copies.

### Managed Media Inventory

The test-only `UserPiiInventory` classifies `StorageObject.SourceUri` as a
subject-owned hard-delete copy through `StorageObject.ActorId -> Actor.UserId`.
It is optional foreign-origin provenance, not a persisted delivery URL.
`ActorPii.ExternalProfilePictureUri` and `ActorPii.ProfilePictureStorageObjectId`
are likewise hard-delete copies through `Actor.UserId -> ActorPii.ActorId`.
The inventory coverage gate resolves each named copy against EF metadata;
renamed fields must replace the old entry rather than bypass that check.

### Moderation Actor Links And Anonymous Intake History

The existing `EraseModerationCaseNarrativesAsync` settlement owns moderation
actor disposal through `EraseCaseActorsInTenantAsync`. Its retained intent,
exact local saga, Human row fence and Serializable transaction remain required.
It enumerates the complete tenant inventory, including archived tenants and
former memberships, and uses each original PostgreSQL RLS tenant partition.
Current adoption, policy availability and membership do not select the
erased subject's historical rows.

Before unlinking intake metadata, the repository validates both directions
of consumed receipt/acknowledgement ownership while the original caller IDs
remain present. It checks the tenant, trust domain, case, operation, receipt
revision and acceptance time. Missing or inconsistent pairs abort the whole
local settlement. Within each original Human/tenant/instance
ancestry/occurrence history, the earliest acceptance, with acknowledgement ID
as its tie-breaker, becomes `ErasedChargeAnchor`; later acceptances become
`ErasedDuplicate`. `AcceptedAt` and the immutable receipt, case and budget
coordinates remain unchanged. The original Human ID becomes null; no
replacement identity or actor correlation key is introduced.

Receipt disposal also clears relationship-source IDs, revisions, stamps and
facts digests. Read-grant caller and issuer disposal are independent; issuer
disposal removes its role-grant coordinate. Revocation receipts lose the
erased administrator and role coordinates. Lifetime policies lose erased
authorship while preserving their terms and revision. A later qualified
policy change records its new author through the normal revision transition.
EF constraints distinguish live actor coordinates from explicit erased states.

Live intake replay requires a live caller on both receipt and acknowledgement.
Read permission requires both surviving grant principals and the original
qualified role source. Anonymous history supplies accounting evidence, never
live authority. All unlinking shares the existing local transaction and
completion checkpoint: failure rolls back the actor transitions with the
rest of disposal; retained-authority replay resumes the original intent.
These application-owned transitions do not add a signing key or a second
accounting ledger.

For every retained intent the protected applier visits, moderation disposal
runs after subject fencing and checkpoint-mismatch rejection, before the
existing coverage early return. Thus a completed current intent cannot leave
restored actor copies merely because coverage already exists. Repeated replay
retains its checkpoint, coverage, completion evidence and provider-work/outbox
counts. Invalid original pairing still aborts the transaction, including any
earlier tenant's unlinking. Policy version and the normal replay cursor remain
unchanged. Older intents not selected by that cursor, including pruned facts,
are outside this current-intent repair; coverage for them is not new evidence
that the added actor disposal has run.

### Configuration Portability Privacy Boundary

Configuration-manifest and tenant-package exports are not subject-data export
or erasure artifacts. Their closed registry excludes PII, users, events,
registrations, orders, payments, application data, operational state, provider
bindings, topology, and all secret material. Import receipts retain UUIDs,
digests, stable codes, selected section names, fidelity state, and bounded
effect status, never configuration values or actor display data. Protected
rollback snapshots follow their own short configuration-recovery window and do
not replace erasure-authority, primary-database, or application-data retention
policies.

Legal-document portability copies reviewed Markdown source into a new target
draft. It never copies publication or user-acceptance history, so migration
cannot fabricate consent or resurrect retired legal evidence.

---

## 2. Storage Topologies: `EmbeddedSqlite`, `CoLocated`, `ExternalDatabase`

The platform workflow code is **100% identical** regardless of deployment choice. The configuration setting `PrivacyErasure:Authority:Topology` (`ERASURE_DATABASE_TOPOLOGY`) selects one of three durable persistence topologies for storing the authority ledger. The former non-durable `None` mode is rejected because its in-memory watermark could not remain consistent with the persisted replay checkpoint across restart.

| Feature / Guarantee | `EmbeddedSqlite` Mode | `CoLocated` Mode | `ExternalDatabase` Mode |
|---|---|---|---|
| **Authority Database Placement** | Dedicated local SQLite file, default `/app/data/privacy_erasure_authority.db` | Primary application PostgreSQL/SQLite database | Separate, independently managed PostgreSQL database instance |
| **Supported Primary DBs** | **All 5 providers** (PostgreSQL, SQLite, SQL Server, MariaDB, MySQL) | **PostgreSQL or SQLite only** | **All 5 providers** (Authority DB itself is separate PostgreSQL) |
| **Connection Credentials** | None; protective filesystem permissions only | Application database credentials | Structured endpoint plus separate function-only runtime and migrator roles |
| **`restoreReplayProtection` Health Flag** | `true` when its dedicated file is kept outside the primary restore | `false`; authority follows primary restore lifecycle | `true` when the external database has an independent restore lifecycle |
| **Rollback Resilience (Local Tx Failure)** | **Yes** — authority append commits before the application transaction | **Yes** — authority append commits before the application transaction | **Yes** — authority append commits before the application transaction |
| **Stale Application Restore Protection** | **Yes** — when the authority file is not overwritten by the primary restore | **No** — not guaranteed beyond primary restore fidelity | **Yes** — untouched external authority replays missing erasures against restored primary DB |
| **Concurrency Ceiling** | Exactly one writer/API replica; private cache, WAL, bounded busy timeout | Application-primary limits | Normal PostgreSQL deployment limits and function ACLs |
| **Operator Backup Units** | Primary database backup **plus** the dedicated authority-file backup | One primary database backup containing authority rows | Primary database backup **plus** an independently managed external PostgreSQL authority backup |
| **Target Use Case** | Local development, CI, and single-replica self-hosting (Default) | Single-database deployments and operationally simple upgrades | Multi-replica/HA production and independently operated compliance storage |

### Primary Database vs. Privacy Authority Compatibility Matrix

The primary application persistence (users, events, registrations, ASP.NET Data Protection keys) fully supports all five database engines. The Privacy Erasure Authority topology compatibility is as follows:

| Primary Database Provider | `EmbeddedSqlite` (Default) | `CoLocated` | `ExternalDatabase` |
|---|:---:|:---:|:---:|
| **PostgreSQL** | ✅ Supported | ✅ Supported | ✅ Supported (separate PostgreSQL instance) |
| **SQLite** | ✅ Supported | ✅ Supported | ✅ Supported (separate PostgreSQL instance) |
| **SQL Server** | ✅ Supported | ❌ Fails Closed | ✅ Supported (separate PostgreSQL instance) |
| **MariaDB** | ✅ Supported | ❌ Fails Closed | ✅ Supported (separate PostgreSQL instance) |
| **MySQL** | ✅ Supported | ❌ Fails Closed | ✅ Supported (separate PostgreSQL instance) |

#### Why does `CoLocated` only support PostgreSQL and SQLite?
The Privacy Erasure Authority is not a generic CRUD table; it requires strict engine-level concurrency and writer serialization guarantees:
- **PostgreSQL**: Implements engine-native row-level locking (`SELECT ... FOR UPDATE`), atomic monotonic sequence generators, and isolated schema migration histories (`CoLocatedPostgresPrivacyErasureAuthorityRepository`) to ensure the erasure fact commits before the application transaction.
- **SQLite**: Leverages SQLite's native single-writer, private cache, and WAL lock guarantees on the shared local database file (`EmbeddedPrivacyErasureAuthorityRepository`).
- **SQL Server, MariaDB, and MySQL**: Engine-native authority repositories with verified locking semantics, sequence generators, and atomic fences have not been implemented. Rather than allowing unverified concurrency abstractions that could risk race conditions during GDPR erasures, the platform **fails closed**. Operators using SQL Server, MariaDB, or MySQL should use `EmbeddedSqlite` (the default) or `ExternalDatabase`.

#### Why does `ExternalDatabase` require a separate PostgreSQL database?
`ExternalDatabase` is the high-compliance, multi-replica/HA deployment mode. It is architected around PostgreSQL-specific security controls:
1. **Zero-Table-Access Runtime Role**: The runtime application role has no direct table permissions (no `SELECT`, `INSERT`, `UPDATE`, or `DELETE` on raw ledger tables).
2. **`SECURITY DEFINER` Stored Functions**: Append, replay, state reads, retention evaluation, and compaction execute through hardened PostgreSQL functions with strict parameter validation and a fixed `search_path`.
3. **Role Separation**: Migration DDL runs under a dedicated `migrator` role, while runtime traffic uses the restricted `runtime` role.
4. Standardizing the external compliance server on PostgreSQL provides an enterprise-hardened, audit-ready compliance sink without maintaining parallel function-level security definitions for other engines.

#### Fail-Closed and Secret-Safe Startup Guarantee
If an unsupported combination is configured (e.g. `Database:Provider=SqlServer` with `PrivacyErasure:Authority:Topology=CoLocated`), the application **fails closed immediately in-memory during Dependency Injection composition** before opening any sockets or performing adapter/database I/O. The resulting error message clearly indicates the configuration problem and bounded remediation options, and **never exposes passwords, connection strings, host credentials, or usernames in exception traces or logs**. Unsupported or removed authority contracts have no fallback, translation, dual write, or compatibility shim.

---

## 3. Why `EmbeddedSqlite` Is The Default

The authority must survive a stale primary-database restore. A separate local
file is the smallest deployment that provides an independent restore boundary
without requiring a second database server.

### 1. Small Self-Hosting Footprint

`EmbeddedSqlite` requires no authority server or credential. It still uses the
same authority-first workflow, fencing, checkpoints, receipts, provider
outboxes, and replay gate as `ExternalDatabase`.

### 2. Architectural Integrity & Application Rollback Safety

The authority append commits through its dedicated context before the primary
application transaction. If local mutation rolls back, restart/retry sees the
retained fact and reapplies the erasure.

### 3. Independent Restore Boundary

Back up the embedded authority file separately and never overwrite it during a
primary restore. This preserves the facts needed to re-erase data resurrected
by an older primary backup.

### 4. Explicit Operational Ceiling

Embedded authority startup requires `WriterReplicaCount=1`, a local durable
path, private cache, WAL, and a bounded busy timeout. Multi-replica/HA
deployments must choose `ExternalDatabase`, while `CoLocated` is suitable when
single-database operating simplicity is preferred.

---

## 4. Self-Hoster Decision & Selection Guide

Use this decision matrix to select the right topology for your environment:

- **EmbeddedSqlite** when local one-writer, file-backed isolation is acceptable (works with all 5 primary databases).
- **CoLocated** when you want single-database operation with PostgreSQL or SQLite and do not require independent authority backup-restore.
- **ExternalDatabase** when you need isolated compliance storage and independent authority recovery on a dedicated PostgreSQL instance.

### Guidance Summary

- **Choose `EmbeddedSqlite` if**:
  - You are running local development, automated CI test suites, or single-container self-hosting (`docker-compose.yml`).
  - You run exactly one writer/API replica and can provide local durable storage.
  - You use any primary database (PostgreSQL, SQLite, SQL Server, MySQL, MariaDB).
  - You can back up and restore the authority file independently from the primary database.

- **Choose `ExternalDatabase` if**:
  - You operate enterprise multi-tenant or production SaaS environments with multiple API replicas.
  - You maintain independent backup/restore schedules for primary vs compliance databases.
  - You require absolute guarantees that restoring an application database backup from 30 days ago will automatically re-erase all accounts deleted during those 30 days upon service startup.

- **Choose `CoLocated` if**:
  - You are using **PostgreSQL** or **SQLite** as your primary database.
  - You want a single primary database with fewer components.
  - Your topology or platform operations already treat app and authority recovery together.
  - You do not require independently operated compliance database recovery.

---

## 5. Migration Ownership and History Separation

The embedded SQLite authority's `PrepareEmbeddedAuthorityRecoveryCoordinates`
and `RestoreEmbeddedAuthorityRecoveryCoordinates` corrections add its missing
store identity, revision and recovery generation. Preparation adds a nullable
identity column; restoration rebuilds the table with the final defaults and
recovery constraint. This avoids SQLite's nonconstant `ADD COLUMN` default
restriction. Startup must finish both steps before serving traffic; preparation
alone is not a qualified runtime model.

The authority-specific SQL generator fills only null store identities before
the required-column rebuild: EF otherwise explicitly copies nulls and bypasses
the expression default. Nonnull identities are never replaced; the final
constraint still rejects invalid retained coordinates. This is a storage
migration primitive; application authorization and recovery retain their existing owners.

Model defaults initialize the two counters to `1` and create a UUIDv7 using
SQLite built-ins, without a connection-registered function. Domain-created
counters retain their explicit values. This requires SQLite 3.42 or newer for
fractional Unix time. The generated rebuild must preserve retained sequence,
floor and identity-key metadata; apply through the selected authority migrator.
Reversing both generated migrations drops the new recovery coordinates, so it
is not an operational rollback after those coordinates have been adopted.

The primary `DeclareUserPiiBirthDateRevisionDefault` correction declares an
explicit `long` zero default for `UserPii._birthDateRevision`. PostgreSQL native
creation admission compares that model annotation with the exact stored default
expression and dependencies; unsupported declarations or physical drift still
fail closed. The revision remains a concurrency token, and existing private
values and revisions are not rewritten. Four generated catalogs cover
PostgreSQL, SQLite, SQL Server and the shared MySQL/MariaDB owner. They do not
change the separate privacy-authority or Data Protection catalogs.

For deployed installations, `Event.MigrationService` owns application, Data
Protection, and **exactly one** authority migration path selected by the
topology. Provider-native application and Data Protection migration assemblies
and their distinct history tables remain separate; they are not combined with
each other or with the selected authority path. The documented standalone
image is the in-process exception: it applies those same three migration
responsibilities before binding HTTP.

Application policy installation uses a separate namespace execution context with
an explicitly bound, absent tenant lease for both canonical and remapped schemas.
It retains the selected migration authority without binding or borrowing the
caller's context; authority migration histories remain separate.

The PostgreSQL `CoLocated` catalog includes the generated
`20261031102545_RestoreCoLocatedAuthorityRecoveryCoordinates` correction.
It brings `authority_counter` into agreement with `PrivacyErasureCounterConfiguration`:
`recovery_generation` and concurrency-token `revision` start at `1`, and
`store_id` receives a database-generated UUIDv7. The recovery constraint requires
positive counters and a valid UUIDv7 store identity. Existing rows receive these
defaults when the migration adds the columns; no erasure facts are rewritten.
The canonical migration model remains `islamu_event`, including when the selected
storage namespace differs. This correction does not change other authority catalogs.

Apply it through the selected migration owner before serving traffic. Its generated
`Down` reverses the schema by dropping the constraint and all three columns, but
discards recovery coordinates and store identity. It is not a data-preserving
operational rollback after adoption. Preserve matched primary/authority backups
and use the documented recovery procedure rather than downgrading the live store.

The dedicated PostgreSQL `ExternalDatabase` catalog has its own generated
`20261201093928_RestoreExternalAuthorityRecoveryCoordinates` correction. It adds
the same three model-owned recovery coordinates and constraint to
`privacy_erasure_authority.authority_counter`; the co-located migration cannot
repair this separate schema or history. Apply the dedicated EF migrations before
`ApplyExternalPrivacyErasureAuthorityContractAsync` installs authority objects.
Otherwise the installer references a missing `revision` column.

The correction preserves intent rows, sequence/floor values and identity-key
metadata. The external runtime's function-only permissions and retained-evidence
rollback guard remain unchanged. Its generated `Down` drops recovery coordinates;
it is not an operational rollback after adoption. Preserve the authority store
and follow the recovery procedure rather than resetting it or hand-patching DDL.

## 6. Retained Floor, Holds, and Recovery

`PrivacyErasureAuthorityState` contains only `HighWaterSequence` and
`RetainedFloorSequence`. The high-water mark is the greatest sequence ever
allocated. The floor is the greatest sequence whose original replay identity
is no longer required. Both values are monotonic and the floor can never exceed
the high-water mark.

Every newly appended fact receives `RetentionExpiresAtUtc` derived from
`MaximumBackupHorizon + AuthorityRetentionSafetyMargin`. Maintenance is exposed
only through the internal `IPrivacyErasureAuthorityMaintenance` boundary; there
is no public HTTP endpoint and operators must never run direct table DML.

- `EvaluateRetentionAsync` is the non-mutating dry run. It reports the expired
  contiguous prefix, held count, current floor, and projected floor.
- `CompactExpiredIntentsAsync` performs deletion, hold pseudonymization, and
  floor movement atomically under the provider's writer lock/transaction.
- The caller must explicitly supply the complete PII-free set of held authority
  sequences, including an explicit empty set when policy confirms no holds.
- An expired held row keeps its sequence and timestamps but replaces live
  intent/subject identifiers with random audit tokens. The floor may advance to
  that row, never past it in the same pass. After the hold is released, a later
  pass deletes it without moving the floor backward.
- Once compaction has run, the retained-authority lifecycle migration is
  forward-only. Recovery uses a matched primary and independently protected
  authority backup; an EF `Down` migration must not discard the floor or later
  erasure evidence.

Startup and readiness compare the primary checkpoint with this state. A
checkpoint below the floor fails closed as
`stale_restore_below_retained_floor`; a checkpoint above the high-water mark
fails as `checkpoint_ahead_of_authority`; a missing next sequence fails as
`sequence_gap_detected`. These bounded codes never include subject identifiers,
connection data, or raw exceptions.

## 7. Configuration Reference

Set the following environment variables in `.env` (or in Infisical under `/database/erasure`):

```dotenv
# Topology Selection: EmbeddedSqlite (default) | CoLocated | ExternalDatabase
ERASURE_DATABASE_TOPOLOGY=EmbeddedSqlite

ERASURE_EMBEDDED_PATH=/app/data/privacy_erasure_authority.db
ERASURE_WRITER_REPLICA_COUNT=1
ERASURE_BUSY_TIMEOUT_SECONDS=30

# CoLocated reuses primary application credentials. External-only values are required
# ONLY when ERASURE_DATABASE_TOPOLOGY=ExternalDatabase.
ERASURE_DATABASE_HOST=privacy-erasure-db
ERASURE_DATABASE_PORT=5432
ERASURE_DATABASE_NAME=privacy_erasure
ERASURE_DATABASE_TLS_MODE=Required
ERASURE_DATABASE_TRUST_SERVER_CERTIFICATE=false
ERASURE_DATABASE_RUNTIME_USERNAME=erasure_app
ERASURE_DATABASE_RUNTIME_PASSWORD=...
ERASURE_DATABASE_MIGRATOR_USERNAME=erasure_admin
ERASURE_DATABASE_MIGRATOR_PASSWORD=...
```

The embedded path must be absolute and local; URI/network paths are rejected,
busy timeout must be `1..300`, and writer count must equal one. Mount it on a
dedicated volume with restrictive permissions and back it up separately.
Compose maps these aliases to `PrivacyErasureAuthorityEmbedded:Path`,
`WriterReplicaCount`, and `BusyTimeoutSeconds`; direct .NET environment
configuration uses double underscores for those section separators.
Raw authority connection strings and `PrivacyErasure:Durability:Mode` are
unsupported and block startup.

---

## 8. Participant Admission Readiness Erasure

Participant readiness stores no answer values, names, contact details, addresses, or consent text. It retains only tenant/order/assignment/participant identifiers, a linked subject identifier, authoritative consent-record reference, bounded timestamps, and approval/revocation actor identifiers.

During local user erasure, `UserLocationPrivacyErasureRepository` clears `SubjectUserId`, completion time, consent reference, and consent-grant time before unlinking the registration participant. This invalidates readiness immediately and prevents the restrictive subject foreign key from blocking erasure. A restored or raced worker cannot recreate active admission from the old projection because subject ownership and completion must be re-established from fresh authoritative evidence.

Approval and revocation facts remain PII-free operational audit state. Typed registration answers, participant PII, and file evidence continue through their existing subject-owned erasure paths; readiness never copies their payloads.

The readiness API and UI do not expose a roster. A caller must name one exact event/order/participant/assignment tuple and prove subject, purchaser, organizer, or opaque capability authority. The response omits names, contact data, answers, consent text, actor identifiers, tenant identifiers, and capability material. Browser-visible status and support copy comes from closed vocabularies; scanner/support guidance never identifies which private requirement, payment fact, consent record, or approval is missing.

## 9. Ticket Transfer Privacy And Erasure

Ticket transfer records are deliberately payload-minimal. They retain tenant/event/ticket/order/line/assignment lineage, source and recipient participant references, recipient subject reference, bounded status and timestamps, hop/generation counters, and a one-way claim-capability digest. They do not copy names, email addresses, phone numbers, postal addresses, registration answers, consent text, payment instruments, provider payloads, or admission credential plaintext.

Holder changes update the existing subject-reference authority and participant-readiness linkage under the same transaction fence. Commerce and append-only check-in evidence remain attached to their original lawful records rather than being copied to the recipient. The browser and API publish only closed transfer/support codes and HAL actions; generic unavailable outcomes do not reveal whether a participant, ticket, transfer, account, or capability exists.

User erasure follows the existing subject-reference cleanup workflow. Removing a linked user cannot resurrect a consumed claim or old credential because transfer acceptance consumes the digest and rotates the ticket generation atomically. Historical non-PII operational lineage may remain under the platform retention policy, while linked participant and subject-owned PII continue through their authoritative erasure paths.

One-time claim and credential plaintext are never persisted and therefore require no database erasure path. They are displayed only in the immediate browser response, are excluded from URLs and diagnostics, and disappear with component/session state. Operators cannot recover either plaintext value from transfer status, outbox, telemetry, or administrative surfaces.

## 10. Related Documentation

- [Backup, Restore, and Upgrade Runbook](BACKUP_RESTORE_UPGRADE.md)
- [Self-Hosting Guide](SELF_HOSTING.md)
- [Configuration Reference](CONFIGURATION.md)
- [Secrets Management](SECRETS.md)
- [Security Model](SECURITY-MODEL.md)
- [Operations Guide](OPERATIONS.md)
