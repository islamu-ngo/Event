<!-- Describes authentication, authorization, and trust boundaries for the platform. -->
<!-- Focuses on enforced BFF, native operations, provider, tenancy, and fallback behavior. -->

# Security

## Blazor framework security patch

The central package baseline pins `Microsoft.AspNetCore.Components.Web`,
`Microsoft.AspNetCore.Components.WebAssembly` and
`Microsoft.AspNetCore.Components.WebAssembly.Server` to `10.0.14` for
`GHSA-g27p-qf6j-c96c`. The regenerated project locks carry the matching
transitive framework packages. Restore and publish from these pins and locks;
an installed shared runtime does not replace a packaged NuGet dependency.

Architecture, API, BFF and standalone integration test hosts declare
`Microsoft.AspNetCore.App` directly. Native restore then models their actual shared-framework dependency
and prunes the corresponding transitive framework packages from their locks;
dependency audit remains enabled.

## Application authority and database defence

C# Domain/Application workflows own authorization, business rules, concurrency
coordination and completion. EF Core is the default persistence abstraction;
database transactions, integrity constraints and tenant RLS support that authority.
RLS restricts a session's accessible rows; it does not replace application access
checks or orchestrate business actions. An approved application purpose needs the
fixed storage permissions necessary for its legitimate operations.

The [accepted persistence decision](adr/ADR-application-owned-persistence.md)
records the separate credential-only compromise risk and approval boundary.
Do not use that accepted risk to repeatedly require permission approvals or push
business logic into privileged SQL. Native routine descriptions below record
existing mechanisms, not a requirement to preserve database business authority;
replace them through verified C# workflows rather than silently bypassing controls.

Read-only tenant-scoped operations that must verify platform-admin or
tenant-admin authority (such as single-tenant configuration package exports)
follow the [read-only Runtime/Global authority pattern](adr/ADR-application-owned-persistence.md#read-only-authority-verification-across-runtime-and-global):
they never grant `Runtime` direct or barrier-view reads over platform identity
or role tables (`platform_user_roles`), and they never take write-privileged
`FOR UPDATE` row fences on read-only paths. Instead, a dedicated tenantless
`Global` owner runs separate fresh EF authority checks before and after
buffering the `Serializable` `Runtime` tenant snapshot—together with live
credential and lifetime checks—reusing `Global`'s fixed column allowlist.

## Existing PostgreSQL capability support

`PostgresPrivilegeGuard` generates read-only PostgreSQL assertions from a trusted,
source-declared contract of dedicated roles, routines, relations and memberships.
It checks effective table/column privileges, grant options, role attributes,
routine ownership/ACLs and fixed search paths, including inherited and PUBLIC
authority. `BuildAssertSql` rejects drift with SQLSTATE `55000`; the guard never
grants, revokes or derives its allowlist from the live catalogue. Caller enrollment,
body fingerprints, RLS and business fences remain the owning capability's
responsibility. Providing this helper does not imply adoption by every capability.

Queue readiness uses `QueueDrainHealthRepository` with an identity-free
`IGlobalExploreDbContextFactory` lease, never the request Runtime context.
PostgreSQL executes `queue_drain_health_snapshot` through the
`event_queue_drain_health_global` group. Its thirteen integer counts expose no
queue identifiers or payloads. The function owner has only the predicate-column
reads required for these counts and purpose-specific RLS policies; the Global
executor has no direct table reads or writes. Routine ACL checks run during
installation and invocation. Other providers retain the existing count predicates.
The canonical application migrator installs the function and enrolls the
configured Global login in its health executor group with inheritance enabled
and SET/ADMIN disabled. It does not enroll the serving login as owner or migrator.
This contract does not attest every other capability sharing the Global pool.

## Tenant deletion reservation and owner

Human Tenant/Delete uses its exact ExecuteDeletionAsync seam, not a generic
prepared callback. The original Serializable owner reserves discovery before
acquiring human principal, route and support sources, then deletes the tenant
and six discovery row types on that same transaction. Original credential and
source admission remain terminal requirements. Repository deletion cannot open
a second owner or substitute a different prepared request. Tenant slug-cache
refresh follows acknowledgement. Source controls are authored; executable
programme assurance remains pending.

## Provider connection transaction ownership

Connection upsert, approved-origin replacement and deletion execute directly
inside HumanTenantMutationPreparation's original physical owner. They do not
open nested attempt owners. Original acquired authority is checked before
business writes and at terminal admission; late grant revocation or credential
expiry rolls back connection metadata and origin rows together. The generic
UnitOfWork nesting refusal remains intact. Source regression controls are
authored; executable programme assurance is pending.

## Original governance PATCH ownership

The nine module, organization, branding, domain, tenant-delegation, admin-portal,
MCP, AI and render-policy handlers select MixedSettingsInstance before source
construction. TypedSettingsOriginal captures the exact PATCH; the private store
compiles supplied values and paired locks from acquired DATA, preserving stored
bytes for lock-only updates. Module capability, default branding document and
joined SMTP revision effects share the original physical owner. Completion
requires every compiled effect before terminal authority and deadline checks.
Cache invalidation and notifications follow acknowledged settlement.
This source integration adds no policy question and remains pending executable
programme/provider assurance.

## Configuration import session settlement

Human session creation, preview, cancellation and rollback snapshot copying use
the original import observation owner. Its private prepared handle permits only
manager-built operations for the exact target during the callback. Operations
validate acquired source and physical transaction leases before and after
storage; a caught storage failure still poisons settlement. The handle ends
before finalizers run, and results are released only after consumption of the
owner's post-disposal commit receipt. Generic UnitOfWork nesting remains forbidden.

Artifact bytes and preview collections are captured before asynchronous owner
selection. Pre-apply artifact reads settle separately before apply admission.
Enrollment-bound setup-live transactions and worker expiration retain their
distinct owners. These controls are authored source; executable programme and
provider assurance remain pending.

## Final file response policy

`SecurityHeadersMiddleware` composes CSP at response start from trusted
`SandboxedFileResponseAttribute` endpoint metadata. Event-resource content and
generic storage content/public-raster routes receive `default-src 'none'`,
`frame-ancestors 'none'` and `sandbox` together with `nosniff`; other API routes
retain the default denial/no-frame policy. Existing arbitrary CSP strings are
not merged or trusted. This avoids the former global-header overwrite of the
file result's sandbox. Combined hosting routes API-owned requests through the
same middleware/context and excludes those routes from Blazor middleware.

The marker changes browser response containment, not upload inspection or
access authority. Event-resource delivery still completes its native authority
lease immediately before taking the prepared stream, then delivers an attachment
with safe name and no ranges. Generic storage retains its own verified content
and attachment/range contracts; it does not inherit specialized OOXML inspection
merely by carrying a file-response marker.

Hosted Local storage validation applies to retained bindings as well as the
active default root. `StorageProviderBindingService.ResolveAsync` validates the
persisted root against the current host's web root before constructing a bound
provider. Rotating the default root cannot silently admit a historical target
inside a public mount.

## Identity Correlation Authority

Token admission and account adoption are separate trust decisions. Only the
validated-principal adapter can construct external correlation evidence; a
browser DTO cannot provide a trusted issuer or verification override. The
deployment-owned `IdentityCorrelation:TrustedIssuers` allowlist is empty by
default, exact after central issuer normalization, and not tenant-delegable.
Provider-kind acceptance alone never grants correlation authority.

Exact provider bindings take precedence over all email observations. Automatic
adoption excludes Local-owned accounts and requires one unambiguous eligible
candidate. The embedded resolver runs both before and inside the serializable
sync transaction; changes to binding/candidate ownership fail without profile
mutation. Safe first enrollment is a distinct decision, not a fallback from a
binding or ambiguity conflict. Current-user reads resolve only exact bindings.
Recovery responses contain no other account's identifiers or address and direct
the caller to their original sign-in authority or operator support.

## Anonymous Registration Challenge And Replay Boundary

Guest allocation requires a native protected challenge and proof of work in
addition to the existing intended `Idempotency-Key`. Challenge issuance accepts
the same business request as guest start and allocates no seat, order or hold.
The shared API normalizer binds the intended start method, resolved route,
tenant/event, principal/capability scope, content type and complete request digest;
it does not hash the issuance route or a proof wrapper as the business request.

The versioned Data Protection envelope binds those facts, a server-generated
UUIDv7 order ID, random guest capability, original expiry and difficulty. It
contains no raw attendee/contact/network data or raw idempotency key. Version 1
proof is one SHA-256 check over the exact protected text and fixed-width nonce;
the server never searches for a solution. Fresh allocation authority lasts 120
seconds and is rechecked after transaction/lock waits before persistence.

Challenge validation precedes idempotency claim handling and cached capability
disclosure. Historical validation lasts only until original expiry plus 24 hours
and permits an exact already-committed read, never a new allocation. Recovery
matches the protected order ID, tenant, event, guest hash and original typed
request; the raw capability is reconstructed from the protected envelope, not
stored in plaintext. A different valid envelope with the same key/body does not
authorize the old cached capability.

If allocation commits but response persistence fails, an identical retry can
recover that original order/hold without renewing expiry, rescheduling or charging
another seat. An in-progress claim with no exact committed result remains a
conflict; recovery does not take over a live uncommitted owner. New allocation
still checks current visitor/event/catalog/capacity/approval rules through the
existing serializable starter and pool fences. No second reservation aggregate
or process-local lock is treated as cross-replica allocation authority.

Effective-IP, subnet and bounded concurrency/queue limits are process-level
front-door controls. Private HMAC-bucket partitions expose no raw network
identifier. Durable tenant/event issue budgets use database-minute conditional
writes and atomic savepoint rollback under the issuer's existing transaction.
Quota rows contain only real scope IDs, minute and count, never proof, capability,
request body or inventory state. Invalid control values fail closed.

The browser solves through native Web Crypto in a cancellable worker, retaining
the exact original key/body/envelope/solution after an uncertain submitted
outcome. It must not silently issue replacement authority or start another
allocation. No new browser storage or tracking receives that material. Existing
BFF antiforgery and private/no-store response handling remain mandatory; staff
assistance is an existing authorized alternative, not a public challenge bypass.

## Legal-Identity Trust Boundaries

Tenant directory identity is tenant-scoped untrusted input until the Application
handler validates and normalizes it. The authenticated API derives tenant and
actor scope from trusted request context, uses optimistic concurrency, and
never accepts a body-supplied tenant authority. Public DTOs expose only the
normalized facts required for accountability; audit actors, concurrency
metadata, and blocker payloads stay private.

Capability failures use stable reason codes and telemetry must not include
legal names, registration identifiers, emails, or URLs. Anonymous settings and
shell composition fail closed rather than crossing tenant, branding, or
instance boundaries. Paid acceptance is replay-safe because the server
recomposes identity, organizer-recipient, provider, policy, schedule, line, and
money evidence and compares the exact disclosure revision before handoff.

> **Audience:** Operators | Contributors | AI agents
> **Status:** Mixed
> **Owner:** Security
> **Last Verified:** 2026-08-27
> **Source Anchors:** `docker-compose.yml`, `src/Event.Standalone/Dockerfile`, `Event.Standalone/Program.cs`, `Event.Standalone/Middleware/CombinedApiBridgeMiddleware.cs`, `Explore.Persistence/Database/PrimaryDatabaseConfiguration.cs`, `Explore.Blazor/Hosting/`, `Explore.Blazor/Services/InProcessEventApiTransport.cs`, `Event.Web.BffHosting/Security/EventBffRequestEnricher.cs`, `Event.Web.BffHosting/Security/BffProxyHeaderSanitizer.cs`, `Explore.API/BackgroundServices/PrivacyErasureStartupGate.cs`, `Explore.API/Scheduling/MaintenanceSweepJobs.cs`, `Explore.API/Controllers/PrivacyErasureController.cs`, `Explore.API/HealthChecks/PrivacyErasureReadinessHealthCheck.cs`, `Explore.Application/Services/RetainedAuthorityPrivacyErasureWorkflow.cs`, `Explore.Infrastructure/PrivacyErasureCredentialCleanupService.cs`, `Explore.Infrastructure/Services/Privacy/PrivacyErasureReplayService.cs`, `Explore.Persistence/Repositories/PrivacyErasureProviderWorkRepository.cs`, `Explore.Domain/PrivacyErasure*.cs`, `docs/AUTHORIZATION.md`

## Paid Commerce Trust Boundary

Paid acceptance is tenant-qualified immutable evidence, not a browser claim.
Official-instance status and legal identity come only from instance-owned
server configuration; payment operations are a separate authority, and the
merchant/organizer remains separate from both. Every new claim and provider
handoff requires a current acceptance revision plus the exact persisted
organizer actor, payment-connection ID, Connect platform ID, external account
ID, merchant country, tenant directory document/revision, instance identity,
payment operations, provider, policy, and composition facts. Claim validation
compares this recipient lineage before creating a payment attempt or dispatch
write. Missing or changed evidence, policy review requirements, or global/event
stop-sale removes HAL sale affordances and blocks direct endpoints. Existing
signed webhook intake, reconciliation, support, refund paths, and reads
intentionally remain available during stop-sale.

### Purchase Authority Boundary

`ReserveTicketPurchaseCommandHandler` accepts event, order, policy, access-mode, actor-selector, and transport operation-key inputs, but no tenant, account, enforcement-key, verified-contact hash, or quantity authority. It manually validates the request, resolves tenant from `ITenantContext`, derives quantity from persisted order lines, and delegates actor/contact resolution to `TicketPurchaseAuthorityResolver`.

Authenticated personal and group/organization purchases share the acting account as their hard-ceiling key while retaining the independently authorized actor as pinned context. This blocks context switching without collapsing unrelated members of the same group. Verified-contact mode requires the order's persisted `IsEmailVerified` fact and hashes its normalized email immediately. Name-only mode is bound to one order and intentionally has no hard cross-order identity claim.

The persistence boundary stores immutable policy lineage, cumulative authority usage, and a tenant-qualified operation key/fingerprint. Deterministically ordered PostgreSQL advisory locks are acquired before the serializable snapshot so a waiter observes the winner. A replay with the exact fingerprint is safe; changed scope returns a stable conflict. No provider API, email, webhook, or other external I/O runs in that transaction, and failure output contains only generic codes plus the non-sentinel order identity.

## Security Model

Per [ADR-027](adr/ADR-027-first-class-authentication-provider-matrix.md),
Local Identity, Keycloak, and AT Protocol are first-class primary
authentication authorities, while fine-grained resource authorization remains
provider-neutral:

- Local Identity issues embedded platform JWTs without external identity infrastructure.
- Keycloak provides OIDC, centralized sessions, MFA, and enterprise federation.
- AT Protocol may be an optional linked login or the sole passwordless primary authority.
- `Explore.Blazor` (BFF server) handles OIDC/OAuth challenges and session cookies.
- Dedicated admin hosts use the embedded control-plane shell inside `Explore.Blazor` and the same server-owned OIDC session boundary.
- `Explore.Blazor.Client` (WASM) does not directly manage access tokens.
- `Explore.API` isolates Local/Keycloak bearer validation and AT Protocol bootstrap/session schemes before applying resource-level authorization.
- `ISLAMU Event Domain` remains authoritative for tenant memberships, legal entities, and event access control.

### Local login and anonymous recovery failure boundary

Local credential identity uses NFC consistently for creation and verification.
New credentials require 15–128 Unicode scalars and an immutable, digest-pinned,
operator-owned whole-password blocklist. Native salted Identity hashing remains
the cryptographic owner; missing/invalid required snapshots deny readiness and
all proposed Local credential mutations. See
[Local password policy](LOCAL_PASSWORD_POLICY.md) for custody, exact normalization,
safe effective hash status and the unexecuted calibration source.

Missing, incorrect and locked Local credentials share HTTP 401 and the same
ProblemDetails machine envelope (`code=invalid_credentials`), excluding
request-specific trace/timestamp metadata. Internal Identity lockout results and
account-bound counters remain distinct; an already-locked account performs dummy
native password verification and cannot issue authority even with its correct
password. No exact timing equivalence is claimed.

Anonymous password-recovery intake returns empty, private/no-store HTTP 202 for
missing/ineligible targets and classified target-only pre-commit failures.
Expected transient reads and native concurrency/own-primary-key/write-contention
failures carry bounded, value-free internal outcomes. Cancellation and genuine
programming/invariant or permanent database failures propagate. The native owner
marks possible durable ownership before attempting commit and when reusing a
live operation; commit acknowledgement loss cannot become an uncommitted failure
or a promise to replay the write. Only committed Identity lifecycle ledger work
belongs to the delivery processor. No durable retry is invented for intake that
never committed, and SMTP readiness never selects another login authority.
Account-specific remedies require the independently verified recovery channel
or the existing authorized administrative process, never the public failure
detail. See [Authentication](AUTHENTICATION.md#local-verification-email-change-and-password-recovery)
for the native ownership flow and delivery uncertainty rules.

Lifecycle delivery resolves its callback address after mirror repair in a
separate ordinary Runtime scope. The hierarchical read is instance-only and
authoritative; that scope is disposed before the LocalIdentityWriter delivery
scope is selected. The writer receives the validated HTTPS origin and does not
read a full SystemSetting entity. Invalid explicit overrides never fall back to
stored addresses, and address failures do not undo completed mirror repair.
SMTP admission, ordered settings locks and uncertain-completion rules retain
their existing writer ownership.

### Event resource authority boundary

Event resource policy authority uses a separate frozen-input protocol. Generic
administrator, machine-scope and provider safe-mode shortcuts cannot authorize a
resource action. Current subject lineage and parent eligibility remain Domain
ceilings even when a remote PDP allows the action. Identifier-only HAL facts do
not carry grants; the native resource boundary resolves its own fresh snapshots.

For a bound remote deployment, policy publication first closes its durable
activation fence. Only an explicit, operation-owned convergence attestation can
reopen it. Aliases share one deployment epoch; a stale publisher cannot activate
a newer operation. An epoch does not prove a remote policy revision, and
unannounced external writers are outside this announced-writer protocol. The
snapshot boundary and operator duties are specified in
[Authorization](AUTHORIZATION.md#resource-policy-deployment-activation).

### Provider credential HTTP response boundary

All seven `/api/instance/keycloak` routes are `private, no-store` and bypass
generic idempotency response storage. Each request independently requires active
setup authority or persisted instance-administrator authority; an authenticated
principal, route attribute, or receipt ID alone is insufficient. A receipt read
also checks the server-derived setup-generation binding for setup-created work or
the verified administrator-creator binding for administrator-created work.

`POST /inspect` and `POST /operations/{id}/apply` accept administrator credentials
only as fresh advanced-form input for that foreground request. They are not read
from deployment configuration, carried into another request, or retained in a
receipt, cookie, storage, log, job, cache, or support artifact. Receipts expire
after 15 minutes and retain only allowlisted nonsecret approval, target, state,
and outcome fields.

Repeated requests re-evaluate current authority and receipt state rather than
replaying a historical HTTP response. Reconciliation is provider-read-only; it can
update the local receipt outcome but cannot retry, resume, or roll back a provider
write. A submitted call with an unknown outcome remains blocked for explicit
inspect-only reconciliation.

Application startup has no Keycloak administrative authority, mounts no sample
realm, and launches no import/reconciliation worker. A fresh managed-local
provider reaches setup before realm discovery succeeds. Every Event-initiated
write requires the foreground authority, receipt state and exact provider
preconditions above.

When AT Protocol is primary, a verified DID may JIT-create a passwordless
`User`, personal `Actor`, and global `UserExternalLogin`. This creates no role.
Interactive administrator authority remains setup-secret-bound and configured
administrator authority remains exact-DID, generation, and fingerprint bound.

### Cerbos publication custody and receipt authority

Cerbos administration is a foreground, current-authority operation with a fresh
complete username/password pair. Runtime endpoint resolution caches only nonsecret
tenant-qualified endpoint metadata. No startup or role mutation publishes policies;
the runtime secret catalogue no longer admits Cerbos administrator bindings.

Operator-signed `cerbos-publication.v1` statements authenticate historical
publication. Deployment verifies RSA-PSS/SHA-256 against its independently managed
public key and binds the exact revision, package manifest hash, environment, PDP
endpoint, successful outcome and a maximum 24-hour validity interval. Deployment
must not derive expected values or the trust root from a submitted receipt.
CI has no retained Cerbos administrator and cannot mint a publication statement.
The signer is trusted to inspect the provider; signature validity is not a live
store measurement or permission to activate event-resource deployments.

The actual Refit clients select separate BYO and fixed-instance handlers.
`CerbosAdminTransport` retains that classification through `VettedAddressConnector`:
BYO is HTTPS/public-only; private instance connectivity is restricted to the exact
deployment-owned origins. Every DNS answer is vetted before literal-address
connection. Metadata is denied for both profiles; redirects, proxies and cookies
are disabled, and normal TLS hostname verification remains enabled. Invalid origin
or transport failures never select a fallback authorization provider.

The publication and recovery contract is documented in
[Authorization: Cerbos Package Upload](AUTHORIZATION.md#411-cerbos-package-upload).
Source changes and authored tests do not establish executed provider or deployment
assurance; that evidence remains a programme-exit requirement.

## BFF/API Topology and Trust Boundary

Secret acquisition is consumer-bound before HTTP authentication or cache access.
API, BFF and Combined have exact declared runtime unions; provisioning and
provider-infrastructure roots are inadmissible to all three. Missing provenance,
reference expansion and stale persisted coordinates cannot activate a value.
External vault ACLs must independently deny those requests: local admission and
identity-string separation are not proof of least privilege. AppHost is a
trusted launch broker, not a process-isolation boundary against its operator.
It no longer acquires an aggregate vault configuration or forwards a shared
machine identity. See [consumer authority](SECRETS.md#consumer-isolated-acquisition-and-orchestration).

`Hosting:Topology=Split` is the default composition: `Explore.Blazor` and `Explore.API` run as separate hosts, and the BFF uses YARP for `/api/*`. `Hosting:Topology=Standalone` explicitly starts `Event.Standalone`, which composes those same host modules in one process. The Standalone `Combined` profile does not register YARP or create a loopback proxy; the one-process bridge routes browser `/api/*` requests into the existing API pipeline in-process.

Topology is a composition choice, not an implicit database switch. The Split deployment uses `docker-compose.yml`; the standalone Dockerfile packages one directly-run container with SQLite defaults and no Compose descriptor. AppHost topology selection never changes the configured provider; SQLite must still be selected through structured provider settings when intended.

`Database:Schema` is a PostgreSQL/SQL Server deployment namespace, not a tenant
authorization boundary. Tenant filters, resource authorization, and
least-privilege runtime/migrator roles remain mandatory. SQLite instances use
separate local files, and MariaDB/MySQL instances use separate databases; all
three flat-provider families retain the fixed `ie_` prefix.

The process boundary changes, but the trust boundary does not. The bridge is responsible only for translating a BFF session into an API request; API `MultiAuth`, endpoint authorization, operation resource authorization, tenant filters, rate limits, and HAL link filtering remain authoritative.

### Cookie-to-API token conversion

Local browser authority is not established by cookie expiry alone. Before cookie
acceptance and subsequent interactive activity, the BFF privately probes the
existing current-user API with the original Local token and requires the returned
subject to match. Native API validation checks current credential state, stamp,
verification fact and binding. Circuit checks retain the original session and
compare the live provider markers again after awaiting the probe. Rejection makes
the circuit anonymous and prevents dispatch; scoped token revocation cannot
resurrect from a stale handshake or a newer same-user session. Cleanup deletes only
the original subject/session partition, never all sessions when that pair is
missing. Cancellation is checked before rejection mutates claims or cached state.
This is request/activity-time admission, not a transactional authorization fence
or push notification to idle tabs; see [Local browser session authority](AUTHENTICATION.md#local-browser-session-authority).

For an authenticated BFF browser request in either Topology, the flow is:

1. The browser sends an HttpOnly BFF cookie to the BFF; it never receives the access token.
2. The BFF resolves the server-held access token and trusted tenant, setup-secret, and support-access context.
3. It strips browser-controlled authorization, API-key, setup-secret, tenant, support-access, cookie, and unsafe correlation headers, then adds only server-derived values.
4. The API validates the reconstructed bearer token and creates the API principal. The BFF cookie principal is not forwarded as API identity.

In Split, YARP carries the sanitized request to the API host. In Standalone, `CombinedApiBridgeMiddleware` applies the same rules in-process and clears the cookie principal before the API middleware runs. A valid cookie with no usable server-held token fails `401`; it cannot fall through as cookie authority or as a browser-provided bearer/API key. Requests without a valid BFF cookie preserve normal external bearer-token and API-key behavior.

The `InProcessEventApiHttpMessageHandler` used by server-side generated API clients is an isolated in-process API/BFF bridge: it creates a fresh service scope and HTTP context and deliberately excludes browser cookies, `Host`, and ambient principals. It preserves HTTP request/response semantics, not ambient authority.

### Private Local setup handoff

`AdminContext.ResolveUserIdAsync` resolves provider-qualified accounts through
`IExternalLoginAuthenticationRepository`, the same independent Global
authentication-binding capability used by claims transformation. It must not
read the ordinary mutable external-login repository during support forwarding
or human mutation preparation. The exact provider account key and cancellation
token cross the read port; absent bindings retain the existing fail-closed
identity result. No Runtime login-table privilege is required.

`ExternalLoginAuthenticationRepository` uses one untracked EF query for all
providers, matching both AuthenticationProviderId and ProviderKey without a User
or UserPii join. PostgreSQL admission requires the declared Global session and
its fixed column-only read privileges, including system-column grants and the
full transitive role-membership graph. Binding privileges on member roles other
than Global itself are rejected, including ADMIN-only delegation paths even
when INHERIT and SET are disabled. The factory lease keeps
the connection open across admission and the read; retries repeat both steps.
The configured Global login can directly read all granted binding columns;
the account predicate is enforced by C#, not a stored function. Other services
using that same Global credential share that database-level access.

The public lifecycle check reads current Active identities through
`ITenantLookupSource`, not full `Tenant` entities through the request Runtime
repository. PostgreSQL uses the independent Global pool and the existing
execute-only `PostgresTenantLookupContract` directory. Absence denies public
access; this read does not confer management or configured-administrator sync
authority. Private lifecycle state and administrative checks retain their
separate authorized paths.

Tenant lifecycle enforcement admits only the credential-replacement controller's
exact completion action with validated restricted replacement authority. The
selected identity store still checks the current subject, operation and security
stamp and consumes the challenge once; setup secrets and ordinary access tokens
cannot substitute for it. Tenant resolution is unchanged.

The exact current-user and current-user-admin-authority reads retain normal Active
behavior. For a private directory they require persisted instance-administrator
or exact bound-tenant administrator authority. This lets the BFF complete fresh
sign-in and session revalidation without publishing the directory. Public tenant
reads remain lifecycle-denied even for that administrator.

### Private instance management

`InstanceManagementAttribute` classifies only GET/PATCH on the exact
`/api/instance/settings/auth-provider` and `authz-provider` routes, and GET/PUT
on `/api/instance-operator-identity`. Tenant resolution and lifecycle middleware
let these instance-owned actions reach their existing setup/administrator checks,
without requiring a tenant in MultiTenant mode or an Active directory in
SingleTenant mode. Responses are no-store. The classification grants no identity,
role or command authority and does not cover descendants, anonymous provider
status routes or public experience. Setup expiry and persisted administrator
checks remain owned by the existing authentication, controller and command paths.

### Antiforgery boundaries

Unsafe browser `/api/*` requests require the BFF antiforgery token: the BFF issues `XSRF-TOKEN` and the client returns it as `X-CSRF-TOKEN`. In Split, the BFF proxy validates this before YARP forwarding. In Standalone, the Combined bridge validates it before API dispatch. Direct API bearer-token and API-key clients do not traverse a browser-cookie boundary and are not subject to BFF antiforgery.

The documented onboarding/setup exceptions remain narrow: they use their existing setup credentials, server-owned state, authorization where applicable, and rate limiting. Do not make new exceptions for the one-process topology.

### Standalone limitations

Standalone reduces deployment and operational isolation: UI and API availability, deployment cadence, process resources, and scaling are coupled. It also removes the YARP network-hop/proxy diagnostic surface. Use Split when independently scaled hosts, separate deployment failure domains, or a network boundary between BFF and API is required. Do not treat one process as an authorization shortcut: token secrecy, privileged-header sanitation, API authorization, tenant isolation, and antiforgery remain mandatory.

Across the three application composition roots (`Explore.API`, `Explore.Blazor`, and `Event.Standalone`), AppHost defaults to Split and explicit Standalone uses `WithHttpEndpoint(name: "http")` for a dynamic/non-guaranteed internal HTTP endpoint plus explicit HTTPS `https://localhost:7180`; direct `Event.Standalone` launch profiles reserve `http://localhost:5180`. Returning to Split changes topology only, not data. Standalone does not select SQLite or provide `docker-compose.yml`. The authoritative protected surface is `/api/...` with non-URL API versioning, never `/api/v1/...` (see [the support matrix](ARCHITECTURE.md#hosting-topology)).

Topology rollback is process-level only: `Hosting:Topology` controls how local AppHost composes processes and does not reverse migrations or data commits. For schema/data rollback after topologies are switched, use the migration backup/restore workflow.

## Participant Admission Readiness Boundary

`ParticipantAdmissionEligibility` is the non-PII authority projection for one tenant-qualified ticket assignment and participant. It records subject linkage, completion time, an authoritative consent-record reference, approval, and terminal revocation. Typed answers and consent text remain in the existing registration evidence aggregates.

`ParticipantAdmissionReadinessRules` is the sole Domain decision surface. It evaluates confirmed-order authority, payment, subject ownership, mandatory completion, consent, approval, and revocation. `AdmissionIssuanceRepository` and `AdmissionCheckInRepository` receive the same `IParticipantAdmissionReadinessAuthority` and evaluate it inside their existing transaction after acquiring the assignment fence.

Subject completion derives the account from `ICurrentUserService`; organizer decisions derive the tenant-local actor from `IActorRepository`. Public command contracts carry only event, order, assignment, and participant UUIDs. They cannot supply tenant, subject account, operator actor, answers, consent text, payment state, or readiness disposition.

Approval revocation also transitions an existing active `AdmissionTicket` to revoked inside the same unit of work. Scanner callers receive only bounded admission outcomes, not the missing completion, consent, or approval detail.

The private HTTP resource is exact-scoped by event, order, participant, and assignment. It returns only assignment identity, a bounded readiness code, a bounded support code, active-credential availability, and server-authorized HAL actions. Account ownership, linked-subject identity, organizer permission, and guest capability are resolved in the Application layer; absent and invalid capability variants collapse to the same not-found response. Every success and failure is `private, no-store` with `no-referrer`.

The same-origin BFF forwards reads through the generated client and carries a guest order capability only in the dedicated request header. Completion, approval, and revocation require cookie authority, antiforgery before rate limiting, and the API's independent authorization. Incoming browser tenant headers and body authority are ignored because the BFF route contains only resource lineage.

## Ticket Transfer And Credential Rotation Boundary

`TicketTransferPolicy` is catalog-versioned configuration for one tenant and ticket type. `AdmissionTicketTransfer` is the append-only offer/acceptance record; it stores source and recipient subject references, bounded status/timestamps, the offered credential generation, and only a claim-capability digest. The active `AdmissionTicket` remains the holder and credential authority.

Transfer persistence uses the shared admission fence in authoritative assignment → eligibility → ticket → transfer order. Under that fence, acceptance validates the current capability, expiry, hop, generation, check-in state, and recipient ownership before atomically changing holder, moving readiness to the recipient, rotating the keyed credential digest, invalidating active recovery capabilities, consuming the claim, and staging pointer-only outbox notification evidence. Cancellation, correction, reissue, revocation, recovery, and check-in use compatible ordering, so a concurrent loser returns a bounded outcome rather than overwriting the winner.

Commerce does not move with the holder. Registration order, purchaser account, order line, amount, currency, payment/refund allocation, and append-only check-in history remain unchanged. The transfer response exposes only transfer/ticket identifiers, a closed status code, a closed support code, hop, expiry, credential generation, and server-computed HAL relations. It contains no tenant, account, participant, purchaser, payment, contact, or capability identity.

Application CQRS handlers derive tenant, account, time, event start, operation identity, capability hash, and credential material server-side. Claim capabilities are high-entropy exact-resource values persisted only as digests and consumed once. Absent, malformed, expired, consumed, stale-generation, wrong-resource, and wrong-tenant attempts collapse to generic private unavailable responses. Replacement admission credentials are likewise stored only as keyed digests; plaintext is returned once in the dedicated redacted response contract.

The same-origin transfer BFF forwards only through `IEventApiClient`. The claim crosses browser and API boundaries exclusively in `X-Ticket-Transfer-Capability`; tenant headers and body authority are ignored. Writes require cookie authorization, antiforgery before partitioned rate limiting, and API reauthorization. The optional startup configuration `RateLimiting:TicketTransferWrite:PermitLimit` / `WindowSeconds` defaults to 10 requests per 60 seconds and is clamped to 1–100 permits and 1–3,600 seconds; it contains no secret and requires process restart to change. All transfer responses, including authentication and antiforgery short-circuits, are `private, no-store` with `no-referrer`. The Blazor client calls only the BFF and renders offer, accept, cancel, correction, and reissue controls solely from HAL relations.

## Privacy-erasure Authority Boundary

The platform ships one authority-first User-erasure workflow with three storage
topologies. `EmbeddedSqlite` keeps the ledger in a dedicated file, `CoLocated`
keeps it beside the application database, and `ExternalDatabase` keeps it in a
separate PostgreSQL database. Only `ExternalDatabase` provides independent
restore replay guarantees.

Authority facts are typed, immutable, monotonic User facts with bounded policy
and reason codes only. They do not carry names, email, addresses, arbitrary
JSON, SQL, or executable selectors. The runtime authority role is function-only;
the migrator role owns schema and grant management.

The local User fence and SHA-256 receipt hash are persisted before any PII
enumeration. Local dispositions, policy-version coverage, checkpoint advance,
and receipt status run in one serializable transaction. Remote provider calls
do not run in that transaction. Account deletion returns a short-lived receipt
only after local commit; status access uses the dedicated receipt auth scheme,
is not cacheable, and stays free of subject or intent existence leaks.

Actor tombstoning precedes provider-identity erasure. Each owned
`AtprotoIdentity` runs its aggregate-owned `EraseForPrivacy` transition, which
replaces the live DID with a non-parseable deletion tombstone and clears
provider metadata without letting Application code mutate identity fields
individually. This prevents later verified-metadata refresh from resurrecting
erased authority.

Startup replay reads the retained authority before host start, refuses sequence
gaps or checkpoint mismatch, reapplies uncaptured policy versions, and leaves a
fresh application database at sequence zero. A repeated replay is a no-op once
the checkpoint matches the retained authority.

Recognition receipt retention and recovery also execute through C# repositories
before replay completes. `PostgresPrivacyReplayStoragePermissions` installs
their fixed recognition-state reads and writes for the deployment's declared
Global login. The production migrator and native fixture use the same installer;
tests must not substitute handwritten grants for that enrollment. Installation
requires the original Migrator login and uses EF model identifiers quoted by the
provider. `PrivacyErasureService` selects the Global operation owner before
resolving `RetainedAuthorityPrivacyErasureWorkflow`, so the checkpoint writer
receives Global SELECT/INSERT. Runtime receives checkpoint SELECT for readiness;
its former INSERT grant is revoked. Neither purpose receives checkpoint UPDATE
or DELETE. Runtime receives no recognition-state rights from this installer;
additional health reads expose only provider-work Status/NextAttemptAtUtc and
outbox EventType/Status, matching the readiness counters. These credentials confer those fixed
storage permissions; C# owns authorization and replay sequencing. The installer
grants neither owner membership nor RLS bypass. Applying it does not change retained-authority
checks, identity fences, transactions or replay completion rules.

The BFF treats public Keycloak endpoint, realm and client ID metadata without a
confidential-client secret as an unconfigured optional provider. Every present
value must still be valid; a configured secret requires the complete group.
Authority errors, unresolved placeholders and invalid values fail startup.
Credential mappings and acquisition receipts publish only after all groups
validate, for both Split BFF and Combined hosts.
AppHost preserves explicitly projected public Keycloak coordinates for an
Environment BFF consumer even though their registry defaults belong to the API
folder. This does not admit API credentials or change Infisical folder ownership;
an Infisical BFF still acquires its metadata from its own selected authority.

Public resolver bootstrap uses `ResolverConfigService` with
`IInstanceSystemSettingsReader` to observe its seven stored routing settings
under an independent Global owner. The existing resolver projection supplies
defaults and normalization; its public DTO cache still returns isolated copies
and clears only after acknowledged mutation settlement. This read does not
acquire resolver mutation custody or grant Runtime direct settings-table access.

Canonical migration also enrolls the configured Global login in the existing
`PostgresTenantLookupContract.GlobalRole` with inheritance enabled and SET/ADMIN
disabled, matching the native fixture's fixed read purpose. The cross-tenant
disclosure primitive exposes only active tenant IDs/slugs and public domain
coordinates; its owner, routine ACL and private-table isolation remain unchanged.
The serving login receives no new table rights or migration authority. Fresh
canonical migration tests invoke the actual directory reader rather than relying
on fixture-only role membership.

The configured Global login is also enrolled in the existing email admission
purpose, with inheritance enabled and SET/ADMIN disabled. Its established
capability includes bounded batch admission, stale recovery and operational
health aggregates; it is not a health-only role. Canonical startup must supply
the same application purpose used by `EmailDispatchHealthSnapshotReader` and
`EmailDispatchAdmission`. This enrollment adds no Runtime or direct table grants,
new routine or business rule.

Provider work claims use serializable lease fences and a monotonic fence token.
Stale claims cannot settle a newer claim, and unknown work can only be moved by
explicit reconciliation to completed or retry-scheduled state. Expired provider
locators and receipt hashes are cleared by bounded cleanup, with dry-run support
for operator review.

The readiness check reports only topology, restore-replay protection, caught-up
state, and aggregate provider/cache backlog counts. Remaining gaps are explicit:
no generalized compaction, no legal hold, and no claim that `CoLocated` restores
outside the primary restore contract.

The restore proof uses a real pre-erasure application dump, restores it into a
fresh database, and leaves the external authority untouched. Replay removes the
restored PII and converges the local mirror, checkpoint, and outbox once; a
repeated replay is a no-op. This proves the implementation mechanism, not that
any configured deployment has an independent backup lifecycle.

See [Privacy Erasure](PRIVACY_ERASURE.md) for the workflow and operator checklist.

## Security CI Gates

Security-sensitive changes are protected by both workflow checks and GitHub repository settings. See [CI_CD_GOVERNANCE.md](CI_CD_GOVERNANCE.md) for the required/advisory matrix, fork PR policy, and branch-protection guidance.

Current security gates:

- `Security Integration Tests` exercises auth, Keycloak, Cerbos, and policy-contract scenarios for matching paths and on schedule.
- `Cerbos Policy Validation` compiles static policies and policy tests with a fixed Cerbos binary version.
- `CodeQL Advanced` publishes code-scanning results for C#, JavaScript/TypeScript, and GitHub Actions.
- `Dependency Review` blocks vulnerable dependency changes on pull requests.
- Secret scanning and push protection must be enabled in GitHub repository or organization settings; they are not controlled by application runtime configuration.

## Authentication Flow (Current)

1. User authenticates through a browser BFF OpenID Connect flow.
2. The BFF stores the auth session in an HttpOnly cookie.
3. In Split, calls to `/api/*` are proxied by YARP from the BFF to the API; in Standalone, the Combined bridge dispatches them in-process to the same API pipeline.
4. The BFF adds the server-held bearer token through the shared BFF request-enrichment path; the API validates that token rather than accepting the cookie as API authority.
5. Embedded control-plane routes use the same BFF session; their actions remain authorized by API/Application policies and advertised through HAL links.

## JWT Bearer Configuration (API)

`DynamicJwtConfigurationService` observes only the stored primary-provider ID,
Keycloak authority and client ID through `IInstanceSystemSettingsReader`, using
an independent Global read owner. `AuthProviderConfigurationService` supplies
the shared pure projection, preserving deployment primary-provider precedence
and deployment-managed metadata. This public JWT observation does not resolve
the administrative provider DTO or acquire confidential-client secrets.
Runtime retains no direct `secret_bindings` read grant. A new configuration
manager still prefetches OIDC metadata and signing keys before replacing the
current manager; failed prefetch retains the prior state.

Private operational listener admission compares the physical local port and
address. Dual-stack sockets may report an IPv4 peer-facing local address as an
IPv4-mapped IPv6 value; the guard normalizes that representation to IPv4 before
the exact comparison. It still rejects a different private address, public
listener port or undeclared host, and does not use forwarded headers to select
the listener.

Split BFF health and metrics requests retain their original connection through
the middleware pipeline instead of redirecting to the public HTTPS listener.
The operational endpoint's physical address/port guard still runs on both
public and private requests; a public listener receives 404. Other public
requests retain HTTPS redirection.
Operational responses also bypass UI error-page re-execution, preserving the
health check's own 503 body and the guard's public-listener 404. Their cache
policy requires `no-store`; additional `no-cache`/`must-revalidate` directives
do not weaken that policy.

- Authority: Keycloak OIDC metadata endpoint.
- Resource audience: only `Keycloak:Audience`, default `islamu-event-api`.
  The BFF client ID is not an API resource audience; `azp` never substitutes for `aud`.
- After signature, issuer, resource audience and lifetime validation,
  `KeycloakTokenContextPolicy` reads the signed raw payload from the active
  `JsonWebToken` or legacy `JwtSecurityToken`. Unknown representations fail closed.
  It requires exactly one `aud` property (a matching string or nonempty distinct
  string array), exactly one string payload `typ=Bearer`, and the independently
  configured client policy. Duplicate properties and wrong JSON types fail.
- Optional deployment-owned `Keycloak:PermittedClients` restricts `azp` by exact,
  case-sensitive client ID. When nonempty, exactly one nonblank string `azp`
  must match. Without a restriction, missing `azp` is allowed; a present
  malformed, empty or duplicated `azp` still fails. Service clients must be
  explicitly included whenever the restriction is enabled.
- The supported Keycloak 26.1.2 realm emits JOSE `typ=JWT` for both access and
  ID tokens. Only the signed payload's `typ=Bearer` establishes access purpose;
  signed `typ=ID` cannot become API authority even with a matching resource
  audience. The API audience mapper adds the resource to access tokens only.
- Clock skew tolerance: 5 minutes.
- Dev mode: accepts self-signed certificates, suppresses HTTPS metadata requirement.
- Detailed JWT event logging on: `OnMessageReceived`, `OnAuthenticationFailed`, and `OnChallenge`.

These settings belong only to the ordinary Keycloak bearer scheme.
`DynamicJwtBearerPostConfigureOptions` changes issuer and signing metadata,
not resource/client/purpose policy. Database provider configuration does not
implicitly authorize its BFF or administration client. Local ordinary-session
validation and current-session authority checks remain independent; Local
credential replacement and ATProto purpose-specific audience/zero-skew
contracts are not broadened. See [Authentication](AUTHENTICATION.md#keycloak-api-access-context)
and [Testing](TESTING.md#authentic-keycloak-token-context-evidence).

### Provider email verification evidence

`PlatformIdentityPrincipalExtensions.GetEmailVerified()` accepts verification
only from a parseable, explicitly true `email_verified` claim on the selected
authenticated ambient identity. Missing, malformed, or false claims remain
unverified. Neither a provider name nor a nonempty email address proves mailbox
ownership; unauthenticated or purpose-bound identities cannot supply ambient
verification authority. `GetProviderIdentity` and instance onboarding use this
same reader, with no provider-specific default or compatibility overload.

This is separate from authentication: a valid Keycloak identity, including a brokered Google identity, may remain
unverified, and AT Protocol bootstrap/JIT retains its dedicated DID-verification
path without inventing an email claim. Event email-delivery settings never
manufacture provider verification or transfer provider-owned recovery to Local.

### ATProto bootstrap and first-party session schemes

After the PDS verifies the DID, `BootstrapAtprotoSessionCommandHandler` enters
the original context's human-security and discovery gates, in that order.
The settings lock and identity privacy fence run inside those gates through
transaction settlement. The configured administrator claim uses the same
scoped completion operation as account synchronization. It checks the original
human gate, active privacy enrollment and discovery gate before the existing
provider, generation and identity checks. An unrelated discovery lease cannot
start a second configured claim or substitute for proof of account ownership.

The `MultiAuth` policy selector preserves the Keycloak and API-key branches and adds two purpose-separated ATProto schemes:

- `AtprotoBootstrap` is valid only for `POST /api/auth/atproto/session`. The BFF signs a one-minute ES256 assertion with the OAuth-client key ring and binds issuer, audience, tenant, exact DID, explicit Person/Organization/Group classification, method, path, `iat`, expiry, and single-use `jti`. The assertion carries no user authority. Browser-supplied bootstrap headers are stripped, and the BFF injects a server-created assertion only for the private bridge request.
- The API atomically consumes the bootstrap `jti` in the durable idempotency table before dispatch. PostgreSQL `INSERT ... ON CONFLICT DO NOTHING` makes concurrent replay have exactly one winner across API instances.
- For configured first-run setup, the API retains the consumed assertion on the original request. The command carries the original principal through independent PDS verification. The settings writer requires both proofs, the same tenant and DID, the selected administrator binding and the unchanged request through physical commit. Setup ends at the earlier of signed expiry or one minute after issuance. This assertion cannot supply an ordinary human session or administrator role.
- The private bridge is excluded from API discovery and generated browser clients, rate-limited as a write, request-size bounded, and returned with `no-store`. It accepts opaque CarpaNet session material only over the server-to-server BFF boundary.
- Infrastructure restores the OAuth session through CarpaNet, permits token refresh through the constrained ATProto transport, calls the user's PDS `com.atproto.server.getSession`, and requires the authenticated DID, returned DID, expected authoritative HTTPS PDS, and linked tenant identity to agree before any write.
- API claim/body boundaries parse live identifiers into `AtprotoDid` before Application dispatch. Verification, current-session, prepared-session, and token-issuer contracts keep that typed value through Domain behavior; only JWT, provider, repository, and response egress unwrap the exact scalar value.
- Exact DID verification proves only the external source Actor. Promotion to a new Organization or Group preserves that Actor in place. Consolidation into an existing authoritative Actor additionally requires a signed target ID and concurrency stamp plus active current-tenant OrgAdmin or GroupAdmin authority over an approved participation; missing, stale, cross-kind, suspended, deleted, or unauthorized targets fail before reference movement.
- OAuth-session encryption is prepared once before retryable work. One serializable transaction applies onboarding or consolidation and persists the prepared session on every database retry; cache invalidation and first-party JWT issuance occur only after commit. Merge evidence stores the identity ID and a bounded SHA-256 DID digest rather than the raw DID.
- `AtprotoSession` accepts only ES256 first-party tokens from the separate session-JWT key ring, with exact issuer/audience, known `kid`, valid lifetime, tenant claim, `auth_provider=atproto`, DID claim, and a platform user `Guid` in `sub`. Configured lifetime is constrained to one through sixty minutes.
- Current-session read, refresh, and revoke require both that `AtprotoSession` bearer token and a separate one-minute BFF session-bridge assertion bound to tenant, user, DID, method, path, and single-use `jti`. Refresh is serialized with a PostgreSQL advisory lock. Revoke attempts the remote provider operation but always removes the exact local encrypted session in `finally`; remote failure cannot preserve local authority.
- The browser cookie stores the first-party platform JWT, never a PDS access token, refresh token, or DPoP private key. Protected OAuth state and cross-host handoffs use the primary relational store through the private machine-authenticated API, with candidate-bound single-winner consumption.
- `ApiBackedAtprotoTransientStore` checks exact candidate equality and expiry again after the complete consume response arrives. A candidate expiring during delivery is rejected even if browser proof and session remain live; its committed deletion is never retried or recreated, and no authenticated cookie is issued from that result.
- A separate `__Host-event-atproto-proof` cookie is Secure, HttpOnly, SameSite=Lax, host-only and fixed at fifteen minutes. Each flow stores only its independent identifier, HMAC binding and proof expiry. Same-origin callbacks and destination handoffs validate possession before consuming; an authoritative callback for another origin issues no authenticated cookie. Sign-in rechecks proof after provider exchange. Wrong-browser rejection preserves the destination handoff; proof-cookie completion never slides or rewrites the shared proof.
- The `atproto-authentication` health check validates authoritative BFF identity, the OAuth signing ring, and state/session adapter registration, then performs a signed synthetic database create/read/consume probe. Its transport deadline is two seconds, without retries/hedging; completed results are cached for ten seconds. It does not certify a user PDS, discovery endpoints, or session-encryption/session-JWT key rings. Disabled ATProto is Healthy; unavailable ATProto primary is Unhealthy, while unavailable optional ATProto with explicit Local Identity/Keycloak primary is Degraded. Liveness does not probe the store.

OAuth session JSON, access/refresh tokens, DPoP material, JWTs, and JWK private values must never appear in logs, traces, metrics, URLs, OpenAPI, WASM authentication state, or generated clients. Verification failures use bounded reason codes; provider exceptions and response bodies are not reflected to callers.

### ATProto transient-service privilege

The private transient store authenticates an instance BFF service, not a user.
Only the exact POST create/read/consume/probe routes under
`/api/auth/atproto/transient/` use its dedicated assertion scheme and narrow
tenant-resolution exception. A bootstrap assertion, platform JWT or
browser-supplied tenant hint cannot substitute for that authority.

`X-Atproto-Transient-Assertion` carries an ES256 assertion with distinct
issuer `event-atproto-transient-bff`, audience `event-atproto-transient-api`,
subject `event-blazor-bff`, and use `atproto-transient`. Its method, exact path,
operation, purpose and `body_sha256` bind the exact buffered request bytes.
The maximum lifetime is 30 seconds plus five seconds of validation skew,
independent of user-token validation settings. Duplicate security fields,
unknown signing keys, request-provided key URLs and credential conflicts
must fail closed without another authentication scheme taking over.

Route-specific throttling precedes buffering; the private timeout covers the
body read and dispatch. The 80-KiB request limit precedes cryptographic and
storage work; ciphertext is separately bounded to 64 KiB UTF-8. A durable,
instance-scoped replay claim is required before action dispatch. Only the
initial OAuth-state lookup may omit the expected tenant; handoff access and
consumption require it. Replay admission and consumption reject outer
transactions so their success signals cannot precede durable commit.

The dedicated `probe` operation accepts only the signed body
`{"purpose":"health_probe"}`; callers cannot supply a tenant, locator, or
payload. `ProbeAtprotoTransientCommandHandler` generates tenantless random
non-secret data with a thirty-second expiry, creates it, reads it back, and
conditionally consumes it. Success is an empty `204`, never an identifier or
payload. Ordinary operations cannot request `health_probe`. A failed probe
may leave only this expiring synthetic row; the bounded minute cleanup removes
it alongside expired authentication rows and replay claims. Replay claims
remain through acceptance expiry including the five-second skew allowance.

Private responses use no-store and cannot be replayed by generic response
caching or idempotency middleware. Assertions, locators and ciphertext never
enter diagnostics. Browser YARP access is denied as well as header-sanitized,
and no public OpenAPI, HAL or generated-client surface exposes the store.
See [ADR-014](adr/ADR-014-atproto-session-trust-bridge.md#private-transient-service-transport).

### Global Actor and credential moderation

Only an authenticated instance administrator can suspend or reinstate a global Actor or exact `AtprotoIdentity`. The CQRS requests use the existing instance-setting update permission for `global-actor-moderation`, and each handler independently rechecks instance-admin status before target lookup. Tenant context, tenant-admin status, participation, DID ownership claims, and route input never grant authority over global state.

Actor suspension blocks the represented subject instance-wide. Identity suspension blocks only that exact DID credential instance-wide. Identity reinstatement clears moderation state without changing `IsActive`, because verified credential activity and moderation are independent facts. Real suspend and reinstate transitions append immutable moderation records. Same-state retries are successful no-ops and append nothing.

Every accepted moderation request invalidates Event list, detail, and discovery data in both `HybridCache` and the ASP.NET Core output-cache tags on the handling replica. The default output-cache store is process-local; `HybridCache`/`IDistributedCache` does not distribute output-cache tag eviction, so other replicas may serve stale discovery, detail, home, or sitemap output until the policy TTL expires. Cross-replica output-cache invalidation is deferred. The public query still rechecks current Actor, participation, presentation, record, and exact DID identity state, so cache invalidation is not the authorization boundary.

### Organization participation evidence

Legitimacy evidence belongs to `OrganizationTenant`, never the global Organization or Actor. An organization administrator can reserve and upload only an `application/pdf` private-owner Document through the organization-specific BFF session route. The server binds the upload session to the ambient tenant and exact pending participation; the browser supplies only the global Organization ID and file metadata, never a participation ID, storage owner ID, provider, object key, or destination.

For OrganizationTenant-bound finalization, `AuthorizationResourceContextResolver` loads `StorageUploadFinalizationFacts` from the exact tenant-local persisted session, without tracking it or accepting caller-declared ownership or upload metadata. Non-OrganizationTenant reservations instead retain the existing collection-fact contract, using the stored tenant rather than a caller override: their image, document, attachment and system-asset finalization remains governed by the selected provider's existing create policy. This does not add generic local create/finalization authority. The local single and batch evaluators allow only the reservation's stored user, exact session ID, and private OrganizationTenant PDF Document metadata. Finalization is reservation-owner authority, not a new OrgAdmin grant check: losing that role after reservation does not by itself revoke the session. The handler still re-reads under its transaction and enforces user/tenant ownership, state, expiry, content, quota and privacy-erasure fences; finalized retries do not write bytes again. Provider object keys, display names and destinations are not included in these authorization facts. The selected provider remains authoritative: instance and BYO Cerbos explicitly deny unsupported typed OrganizationTenant reservation/finalization facts before gRPC. Runtime BYO transport and configuration-resolution failure paths exclude those unsupported checks from local safe-mode fallback, even for an instance-administrator owner. Unrelated safe-mode exceptions remain unchanged.

Exact content downloads (`GetStorageObjectContentRequest`, including the manual registration-provider import consumer) resolve `PersistedStorageObjectAuthorizationFacts` through a cancellation-aware, explicitly tenant-bound, untracked authorization query. This snapshot does not populate EF's identity map: the byte reader performs its separate lookup after the awaited policy decision, so quarantine, deletion, visibility restriction or creator erasure committed while that decision is pending is observed before provider access. Request-authored collection, tenant, owner, visibility or resource overrides cannot replace that lookup. The selected provider still decides download policy, and `StorageObjectContentReader` retains its independent visibility, lifecycle, registration-retention and quarantine checks. PrivateOwner bytes require the persisted creator; losing OrgAdmin does not revoke that ownership, while a tenant-reviewer policy grant alone does not override it. Safe raster/public rules, attachment disposition and sanitized filenames remain unchanged across other storage purposes. BYO transport/configuration failure evaluates supported exact downloads using only their persisted tenant as the prior collection-fact contract did; newly resolved creator/visibility facts cannot grant outage-only access. Instance-admin ownership alone is not a tenant-administrator grant. Unrelated emergency exceptions and the prior tenant-authority check remain intact, while unsupported finalization facts continue to be denied outright.

Submission accepts only a finalized active private Document with the exact tenant, participation owner kind, participation owner ID, purpose, file type, and content type. Evidence rows use composite tenant foreign keys and retain the document against storage update, deletion, and orphan reconciliation. Tenant administrators review evidence separately; an evidence approval never mutates or auto-approves the participation.

Evidence API and HAL representations expose bounded document display metadata, review state, timestamps, and concurrency only. Protected document download and review actions exist only as authorized HAL links. Provider keys, object URIs, reviewer identity, tenant IDs, participation IDs, and document content are excluded from DTOs, logs, metrics, ProblemDetails, OpenAPI browser inputs, and generated clients.

### AI draft images

The Local-only `AiDraftUploadFacts` grant is issued from a server-side command
origin and current persisted ownership. Reservation and finalization use the
same storage commands as ordinary uploads. The reserved `ai_event_draft`
owner kind and `ai-execution:` key prefix cannot be used through a generic
request. Machine identities, instance and tenant Cerbos, and emergency safe
mode receive no draft upload grant. See [draft image custody](AI_AGENT_EXPERIENCE_HARDENING.md)
for the transaction boundaries and retry checks.

## Auth Diagnostic Safety

Keycloak JWT failure and challenge callbacks use the native JWT diagnostic
category with fixed event codes, bounded methods and safe route identities.
They do not export provider exception text or raw request paths.
`IncludeErrorDetails` is disabled; challenge descriptions and provider error
URIs are cleared, with `invalid_token` only when authentication failed.
This diagnostic boundary does not change audience or principal validation.

Application return destinations are rooted local paths validated with ASP.NET
Core `RedirectHttpResult.IsLocalUrl`, not prefix checks or relative-URI parsing
alone. Query-based returns, Local login responses and posted ATProto return paths
reject control-character and external-destination tricks. Endpoint normalization
uses `/` for invalid input; the ATProto handler independently rejects an unsafe
path before issuing browser proof or starting discovery. Its existing 2048-character
limit remains. Normal local queries and fragments are preserved. Rejected return
values are not diagnostic data and must not be logged.

OIDC and BFF challenge failures must expose only safe diagnostic handles:

- Browser redirects use `challengeError=1`, a normalized `errorCode`, and a correlation ID.
- Browser redirects must not include `errorDetail`, raw exception messages, provider response bodies, client IDs, client-secret length, client-secret prefix, tokens, or secret-derived metadata.
- Production-path logs use structured error codes, correlation IDs, failure categories, and boolean presence flags where needed. They must not log raw provider error bodies, raw exception text from identity-provider callbacks, client-secret prefixes, client-secret lengths, tokens, or refresh-token grant payloads.
- Challenge and signout entry logs omit caller-supplied provider selectors and complete request/return URLs. Structured placeholders do not sanitize control characters or remove sensitive query values; safe routing does not make a return URL safe to log.
- Development-only diagnostics such as `/auth/debug` remain a local troubleshooting surface and must never include secret values.

Use `ISafeAuthDiagnosticsPolicy` for BFF auth challenge and OIDC remote-failure redirects so user-facing errors stay generic while operators can correlate failures through logs and traces.

## Keycloak Identity Email Boundary

Keycloak-backed identity lifecycle email is account-authority owned. ISLAMU Event may request a Keycloak required-action email and record a local delegation audit, but Keycloak owns the action token, email template rendering, SMTP handoff, and delivery attempt.

- Email verification, password reset, email update verification, MFA, and other Keycloak required-action emails must not be routed through `EmailDispatchOutbox`, `IEmailService`, RabbitMQ, the Quartz scheduler, or product unsubscribe flows.
- Local results, logs, telemetry, and delegation audit rows may include only safe status, action, account-authority kind, local intent/delegation ids, HTTP status code, and normalized reason codes.
- General provider-failure warnings retain only HTTP status and the lifecycle action. Tenant/user associations stay in authorized operation and delegation records, not operational log fields; this does not introduce a second audit store or change record retention.
- They must not include Keycloak admin tokens, provider secrets, raw Keycloak response bodies, action tokens, rendered email subjects or bodies, theme output, SMTP passwords, or secret-derived metadata.
- Keycloak email theme customization changes Keycloak-owned templates only. It does not make ISLAMU Event the sender or decision owner for identity lifecycle messages.
- Sharing SMTP infrastructure with a self-hosted Keycloak realm is delivery plumbing only. The credential email decision and provider-side delivery state remain with Keycloak.

## ATProto/PDS Identity Email Boundary

ATProto/PDS identity lifecycle email is also account-authority owned. The PDS that hosts the account owns account email confirmation, password reset, email update, account migration/security messages, and any SMTP/provider delivery state for those credential flows.

- ISLAMU Event and a future ISLAMU Identity Microservice may request or audit account-authority actions, but they must not mint PDS confirmation codes, reset links, migration confirmation codes, or PDS credential email bodies.
- External PDS hosts and future ISLAMU-operated PDS cells are still account authorities for their hosted accounts. Operating the infrastructure does not make ISLAMU Event the product-email sender for PDS credential lifecycle messages.
- PDS account email is private account-hosting data. Local logs, support views, product notification flows, and delegation audit must not expose raw PDS email confirmation tokens, reset links, migration codes, SMTP credentials, or rendered PDS credential email content.
- Product notification email addresses are separate from PDS identity email. If ATProto login does not provide a verified notification-safe email, ISLAMU Event must use a separately verified app-level notification email or in-app notifications.
- Product email dispatch may use the current user email only when the synced identity claim explicitly marked it verified. Unverified or missing identity email must fall back to in-app notification rather than creating `EmailDispatchOutbox` rows.

## Header and Secret Hardening

Browser-facing BFF hosts emit security headers before HTML, error, static asset, and proxied responses are written:

- `Content-Security-Policy` keeps scripts self-hosted with the Blazor WebAssembly runtime allowances, blocks framing with `frame-ancestors 'none'`, limits forms to `self`, allows the documented Google font endpoints, and allows `data:`, `https:`, and `blob:` images so event images and browser-generated downloads keep working.
- `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, and `Referrer-Policy: strict-origin-when-cross-origin` are set at the BFF boundary.
- `Permissions-Policy: camera=(), microphone=(), geolocation=(self), payment=()` permits geolocation only to the first-party BFF origin for the explicit Home Discovery action. Camera, microphone, and payment remain disabled; the API host continues to disable geolocation.

In YARP transforms:

- `X-Tenant-Slug` is forwarded when route or request context provides an explicit tenant hint.
- Browser-supplied `X-Support-Access-*` headers are stripped before proxying. The BFF may add `X-Support-Access-Session-Id` only from server-owned support-access session storage after the authenticated actor has an active session bound to the current OIDC session.
- Any incoming or stale proxied `X-Setup-Secret` header is removed first. The BFF then resolves a setup secret through `ISetupSecretResolver` in this source order:
  1. BFF-owned setup handshake/session state,
  2. protected BFF-issued setup cookie,
  3. explicit local/development/bootstrap configuration fallback.
- Inbound request headers are never trusted as setup-secret sources. Browser-controlled `X-Setup-Secret` values must be stripped and ignored by both YARP and server-side forwarding handlers.

This prevents stale outgoing proxy headers and browser-controlled privileged headers from leaking across requests. Treat the setup secret as bootstrap-only sensitive material; the BFF protects the setup cookie with a 30-minute time-limited ASP.NET Core Data Protection payload, applies the same rolling inactivity limit to server-side setup sessions, and forwards only resolver output to downstream API calls.

### Initial Sign-In Setup Authority

Both the server-side generated-client handler and the shared browser proxy/bridge
policy forward trusted setup authority to exactly `GET /api/instance/settings/branding`
and `PATCH /api/InstanceOnboarding/profile`. The API authenticates these operations
through the purpose-bound setup scheme. Only a validated setup principal bypasses
the tenant lifecycle gate for the exact branding GET, so initial preparation does
not require a public tenant. The controller still requires instance-administrator
or validated setup authority. Branding PATCH and all other settings routes gain no
new setup permissions.

Provider sign-in (Local, Keycloak, or ATProto) is not an administrator grant.
Setup authority does not become a platform identity or unlock UI-shell settings
scopes. The browser cannot supply authorization, provider assertions, tenant, or
setup-secret headers; existing BFF sanitization and write antiforgery remain in
force. Generated clients remain the component boundary.

Persisted BFF setup cookies/sessions are revalidated before status renewal or
sign-in synchronization. Durable API completion rejects setup authentication with
`410` / `setup_already_completed`; the BFF clears its setup cookies/session rather
than renewing or rebinding them. Neither a retained cookie nor restarting a BFF
reopens setup. Troubleshooting must use bounded, value-free codes, never secret or
provider response content.

## Embedded Control Plane Boundary

The control-plane UI is an admin-host shell inside the existing browser BFF, not a separate application or management API:

- `Explore.Blazor` authenticates through Keycloak OIDC Authorization Code flow plus PKCE and keeps tokens server-side.
- The browser receives only the HttpOnly BFF session cookie and display-safe page payloads. It must not receive access tokens, refresh tokens, client secrets, setup secrets, API keys, instance-admin authority claims, or raw OIDC diagnostics.
- `Bff:AdminHosts` selects the embedded shell, and optional `Bff:AdminHostAllowedIpRanges` restricts those hosts by IP/CIDR. Configured admin hosts are excluded from tenant custom-domain/subdomain resolution.
- Host classification is routing and shell selection only. `Explore.API` and Application operation authorization remain authoritative for every action.
- Control-plane services use generated `IEventApiClient` contracts, and UI affordances come from generated HAL `_links`; local claim checks must not unlock actions.
- Browser-supplied privileged headers are stripped before proxying. Trusted tenant hints, setup-secret forwarding, and support-access forwarding remain server-owned BFF decisions.

## Support Access Trust Boundary

### Original administrative action admission

`HumanAdministrativeActionPreparation` has closed original-request ports for
tenant template creation/update/deletion, custom-property creation/update/deletion
and tenant-plan draft creation. Infrastructure
registers it through `AddHumanAdministrativeActionPreparation`; the seven handlers
prepare before BEGIN and acquire on their original `ISerializableAttemptOwner`.
The issuer retains request/principal identity, selected owner, authentic
credential evidence, draft collection snapshots and serialized template/definition
request content. It preserves the
original Tenant/update or InstanceSetting/update question and the handlers'
existing administrator predicates; it grants no role or generic Settings proof.

Acquisition binds S/P/route/H source leases to that physical owner. Terminal
callbacks reread all sources before the shared finalizer samples time and checks
the original credential plus original/fresh support horizons. Any denial rolls
back earlier effects. The draft/definition domain operations and post-commit
definition cache invalidation retain their existing behavior. These are seven
source-integrated consumers with 62 authored Local controls (24 retained,
35 real-body template/definition cases and three forwarded-support enrichment
cases), not executed
acceptance or blanket coverage of other administrative actions.
The retained Features fixture additionally migrates 27 tenant cases to genuine
Local authentication while preserving all 94 cases and separate Event/session
replay contracts. Its request context is installed before asynchronous login
validation; real owner conflict tests require rollback rather than automatic
human replay. These retained controls also remain unrun.

Original administrative resource facts now follow the actual request resolver,
including persisted template lineage instead of posted tenant hints. Acquisition
rereads those original inputs before effects. Projection maintenance additionally
revalidates its owning Event/session facts at terminal admission; template deletion
does not require its intentionally deleted target to reappear.

The expanded bounded administrative audit identified thirty additional missing
terminal owners and nine direct governance bodies missing their Settings producer.
Tenant-owned API-key policy update is now source-integrated with original
management preparation, final persisted owner-tuple admission, original content
custody and a single human transaction attempt. Its existing unannotated question,
platform branch and machine execution remain distinct. Seven real-body controls
are authored but unrun. Five projection and the human room update bodies now
consume their closed source ports; their retained/new regression migration is
pending, so those six owners are not complete. Tenant definition purge and Event
definition creation are now parent source-reviewed, preserving purge/audit atomicity,
parent ownership, quotas and generated identities. Their twenty genuine terminal
controls remain unrun. All sixteen definition/value/session-template owners are
now parent source-reviewed. Their 170 new and 111 retained invocations remain
unrun; fresh diagnostics on eight retained companions were unavailable because
the tool timed out. Nine governance producers remain under review; plan owners
are source-reviewed as described below. The shared administrative fixture transitions the typed
bootstrap to MultiTenant and invalidates mode cache before authentication, rather
than relying on the legacy deployment setting.

Human managed-provider provisioning is a separate control-plane owner. Its native
command route now selects `PolicyMutationScope.Instance` / Standard before
constructing dependencies; the database tenant is null while original request
tenant/support facts remain retained. Management-operation/outbox payloads and
machine callers cannot borrow that human route. Production provisioning preparation
retains original command content, persisted platform-administrator sources, route,
authentic credential and support horizons, and refuses a Runtime-selected owner.

This routing is not provisioning DATA permission. Ordinary repositories still
reject new-tenant document/member writes outside their selected tenant. The fixed
Global provisioning DATA contracts and compilers are parent source-reviewed;
enrollment-aware physical settlement integration remains under review.
Worker bootstrap/outbox authority remains separate.
Seventeen original-source/routing controls are authored and unrun. No completed
human provisioning or provider acceptance is claimed.
The enrollment settlement foundation now consumes the original physical owner's
witness after disposal and publishes queued callbacks only after acknowledged
commit. Co-located embedded authority is itself that owner; separate identity
gates enclose but cannot replace application settlement. Inherited gates are
refused, and late settlement/publication failure stays Unknown rather than
authorizing replay. Human coordinator/DATA integration is now parent
source-reviewed. Its 36 new/migrated/retained controls remain unrun, not provider
acceptance. Malformed closed Local metadata yields the existing unavailable
refusal and whole rollback. Exact customer replay preserves the original linkage
DTO shape while retaining the stored organizer graph without effects.
The DATA-returning source bridge now performs idle observation, acquires after
S/P/route/H and validates DATA as the final awaited reader before original clocks.
Production uses the topology-aware PostgreSQL/SQLite, co-located-only registration.
Migration and native-fixture installation hooks are authored, not executed.
All nine direct governance originals now select MixedSettingsInstance before
dependency construction, including tenant delegation's joined SMTP effects.
The 87-case governance producer packet remains under parent review. The 34 DATA
controls are source-reviewed but unrun; no provider-readiness claim follows.
PostgreSQL independently compiles and seals the complete effect graph; SQLite
uses parameterized writes, full postimage/remainder comparison and a write-count
seal. Refusals require whole-owner rollback; returned row identities are not
settlement witnesses. The DATA API fixture now installs ambient HttpContext
synchronously before async authentication so original-custody checks exercise
the actual selected owner.

Provisioning's PostgreSQL source catalog now admits shared epoch writers only on
their exact source-defined relation intersections. Each owning partial supplies
its function identity, original body, declared privilege contract and targets.
Read-only assertions check the trigger's function OID, flags, arguments and target,
the function's body hash, stamp, execution configuration and privileges. A known
name on another relation is not an exemption. Principal, Local, Support and
Assignment are required predecessors; a wholly absent later writer is allowed
only during the declared migrator's installation window.

Sibling guards attest provisioning whenever any of its roles, routines, source
anchor or named triggers exists. Whole absence is allowed in sibling guards:
independent Identity topology deliberately omits this co-located protocol, and
must not acquire a reverse dependency on it. Provisioning's own readiness still
requires its complete selected contract. Partial installation or a counterfeit
named trigger takes the strict assertion path. The leaf provisioning assertion
does not generate another owner's guard, avoiding recursive body construction.
Native composition and topology-absence controls are authored but unrun; fresh
language-server diagnostics do not certify PostgreSQL execution.

The seven remaining plan catalogue/version/assignment owners are parent
source-reviewed. They acquire original prepared authority inside their
non-replaying owner before business reads and retain the current instance-admin
predicate. Published-content immutability, draft validation, pinned versus moved
assignments, switch idempotence and exact rollback eligibility remain unchanged.
Thirty-six genuine Local controls and the affected retained HTTP companions are
authored but unrun. Fresh production diagnostics are clean; fresh diagnostics for
the four test files were unavailable because the language-server tool timed out.

### Account membership terminal admission

`HumanAccountAdministrativeActionPreparation` retains original authenticated
subject/lifetime, request identity, selected route/question and support horizon
for tenant role grants and organization/group membership. Eight mutation owners
and four protected queries acquire S, then P/route/H and retained role definitions,
inside their selected non-replaying Serializable owner before business reads.
Repository saves remain inside that owner; disclosure occurs after admission.
Organization mutations retain their additional OrgAdmin requirement. Unannotated
Group mutations retain permission-or-GroupAdmin authority, with tenant-bound
support mode/deadline checks but no invented PDP decision. Public Group queries
remain unchanged.

Exact expected self-demotion, soft deletion and grant-revocation transitions
replace only their original contributor fields; they do not authorize from a
new role or require intentionally removed authority to survive. Retained role/
permission definitions prevent self-demotion from hiding definition drift.
Revocation timestamps use common microsecond precision. Infrastructure and
Persistence register the real issuer/source. The existing attested PostgreSQL P
routines now emit `account_roles` and `account_permissions` without new scalar
grants; changed bodies require migrator installation and fail stale readiness.
Thirty-seven authentic controls are authored, not executed. SQL Server/MySQL and
independent Local identity remain refused by this source contract; this does not
certify remaining Local lifecycle, provisioning or support owners.

### Original Event team terminal admission

Organization creation reads the creator's tenant administrator grant on the
same tenant-bound connection that writes the organization and participation.
`AdministrativeAuthorityQuery` shares the active-grant predicate with global
enumeration. Only the enumeration path ignores the tenant filter. The write
owner checks the selected tenant again after saving, so a revocation in the
same transaction also invalidates automatic approval.

The delegation ceiling, ownership check, assignment window and audit timestamp
read the same injected clock. Assignment expiry is exclusive. A standalone
permission replacement acquires the human security source gate before opening
its Serializable transaction. An existing transaction must already hold that
gate. Discovery-only custody cannot reverse the acquisition order.

`EventRoleAssignmentRepository.SaveTransitionAsync` compares the version read
before the first domain change. Activation and a window change can advance the
same assignment twice. The update writes only transition fields and fails if
another writer has already advanced the row. The original human admission
covers one attempt. Reconciliation may verify an exact receipt after a lost
acknowledgement. A `TransactionCommittedCleanupException` reports a committed
change whose resources failed to release and must reach the caller.

`HumanEventTeamActionPreparation` retains the original authenticated lifetime,
selected tenant, persisted Event and `Event/manage-team` decision for assign,
assign-by-email, revoke, team disclosure and assignable-preset disclosure. Their
non-replaying Serializable owner acquires S, P, route, assignment, H and complete
team definitions before business reads. Assignment and audit saves share that
owner; final persisted validation precedes synchronous original credential,
assignment-window and support-horizon admission.

Email assignment requires an effective `event:manage-team` assignment before
observing the address. Creator status alone cannot disclose a missing account.
The missing result requires final admission of the original sources. A match
binds one exact, once-consumed inner command to the already
acquired body. Both assignment paths use the native creation boundary. It
holds the erasure authority while checking actor and recipient and rechecks
the unique email mapping before commit. An uncertain acknowledgement can be
resolved only against the original assignment set, audit and qualification
revision. Exact self-revocation retains original authority and permits only the expected revoked
status, actor, microsecond timestamp and version increment. Original Local
creating-user/organization-admin/Event-permission predicates and selected Cerbos
policy remain; no blanket administrator predicate replaces them. Delegation
uses retained role scope, active permissions, `IsFiltered` and the five existing
nondelegable exclusions; ownership transfer remains separate.

Production roots register the issuer, narrow inner owner and selected Runtime
source. Existing attested assignment routines retain q0–q8 and now project
`event_team_roles`, `event_team_permissions`, `event_team_role_permissions` and
all selected Event assignments, including terminal rows and revocation metadata.
Mapped columns, exact privileges, acquisition locks, triggers and body hashes
derive from the same source inventory. User deletion and UserPii writes join
the assignment exclusion epoch; no PII value is projected or granted to its
owner. No broad Runtime scalar grant or native direct-table fallback is added.

Thirty-eight genuine-login controls are authored, all unrun. SQLite/PostgreSQL
source integration is not installation/provider acceptance; other providers
and independent Local identity remain refused. Transfer/window owners and
remaining account families are outside this bounded delivery.

### Local administration physical-owner admission

`LocalAdministrationPreparation` retains the original request, resolved account,
authentic lifetime, principal/route inputs and support horizon for the five
unannotated platform-administrator handlers. Both human administration and
owner-source ports resolve the same scoped `HumanAdministration` adapter.
The real Local state store opens each non-replaying Serializable transaction;
its private attempt acquires S, P/route/H before business reads and admits
persisted sources plus synchronous original deadlines before physical settlement.
An unrelated Application transaction is rejected rather than borrowed as an
Identity-store fence.

Creation retains one invocation across pending creation, provisioning read,
binding, activation and final disclosure. A later failure preserves an earlier
acknowledged pending identity for newly authorized recovery. Lost commit or
rollback acknowledgement remains unknown, with no automatic replay or credential
disclosure. Self-reset admits only the writer's private full scalar postimage
for user, predecessor/new operations and metadata token; it never refreshes the
original credential or gains administrator authority. List/status disclosure
also passes terminal admission. Bootstrap, worker and restricted replacement
entry points keep their separate ownership paths.

Binding is a closed physical-owner operation, not a caller-supplied callback.
Its SQLite implementation reads only the receipt's exact User/Actor/Local login
and collision ranges, rather than rich repository graphs. It preserves exact
binding replay, partial/conflicting graph refusal, receipt identifiers and actor
attribution; all three graph saves remain inside the acquired owner.

The adapter now has co-located SQLite and PostgreSQL source paths. PostgreSQL
uses a separate execute-only DATA capability, not lifecycle rights added to
S/P/route/H source executors. Its private `UserManager` retains configured
Identity options, validators, normalizer, hasher and error describer; its
candidate-scoped store writes the complete pending group before returning
success. All six stages retain the selected Runtime connection/tenant and actual
Serializable owner. Native Complete is the last asynchronous finalizer before
synchronous original deadlines and physical acknowledgement.

The compiler's full postimage remains the expectation through later stages and
disclosure. Self-reset performs a bounded private native read before original
source comparison, admitting only its exact intended transition. The preliminary
EF platform-role read is removed from the five handlers; preparation retains
the original persisted-administrator requirement and authorization responses.

Sixty native controls and the prior 26 SQLite controls are authored, all unrun.
Four native API cases authenticate a genuinely provisioned PostgreSQL Local
principal and exercise private-manager creation/replay, self-reset disclosure
and terminal expiry. Three Persistence test partials have unresolved same-path
fixture ambiguity diagnostics; production and new API/fixture diagnostics are
clean. Installation hooks are authored, not executed. Other providers and
external Identity remain refused. Retained binding controls now use genuine
provisioned Local login, production authentication/lifetime and selected owner
in the API project. Thirteen original cases moved, three cases were added and
twelve independent Core cases remain in Persistence, including external Core
coverage. Four formerly positive external human-handler cases now assert the
deliberate unsupported-owner rejection, unchanged full credential/operation
images and no application binding. They retain enabled External arguments;
co-located graph/recovery assertions and unrelated external-login ownership
remain. The two databases do not supply the same original physical owner; no
synthetic lifetime or cross-database mutation authority fills that gap.

All 28 retained/new cases are unrun. Worker diagnostics were clean on five
files before parent changes; fresh parent requests timed out, so current
compiler acceptance is unresolved. Neither fixture nor provider acceptance
is certified by source integration.

### Closed typed Settings and original tenant-plan application

The combined source protocol retains closed originals for instance event-policy
patches, tenant onboarding, reporting intake and tenant-plan assignment. Managed
compilers derive effects only after acquisition; native routines restrict their
original footprint and exact rows. Private completion rejects omitted, replayed
or caught rejected writers. Notifications remain after acknowledged commit.

Plan assignment selects the combined exact-tenant owner before BEGIN and retains
the original `InstanceSetting/update` question for
`control-plane.tenant-plan-assignments`. Plan assignment/version/content/quota/
plan records join DATA exclusions and attestation. Actual Email, visitor and
publication algorithms precede ordinary effects and assignment audit in one
owner. SMTP/visitor/ordinary locks remain exact; publication preserves its
existing tenant lock. Quotas validate the acquired ceiling, not create quota rows.
Only assignment audit columns gain restricted write authority. Earlier group
effects, Email revisions and audit roll back on later rejection. The 22 Local
and 22 native plan controls are authored; parent reviewed their native source
and bodies, but final installation/runtime assurance remains open.

### Persisted support sessions

The five support administration handlers now use
`HumanSupportAdministrationPreparation` on their actual non-replaying
Serializable owner. Production registers its issuer/source and routes those
original-human annotations to handler-owned preparation; machine evaluation
remains on the outer evaluator. S/P/route/H and exact target custody precede
business reads, with session and lifecycle-audit saves inside the same owner.
Terminal persisted validation precedes original credential/support deadlines.

Own-stop/self force-stop permits only its privately compiled terminal row and
audit, not renewed authority or an active-session check against the ended row.
Existing ownership/admin predicates and separate force-stop rules remain.
Protected list/audit disclosures retain original admission. Post-response
best-effort request auditing remains a separate boundary.

The target/audit adapter now has SQLite and co-located PostgreSQL source paths;
external Identity remains refused. PostgreSQL uses a separate closed DATA port,
independently compiled session/audit effects and full persisted-image completion.
Its writer epoch covers session, audit, tenant and tenant-user predicates,
including zero-row statements. Runtime receives execute authority, not scalar
rights, and native hydration remains detached from EF tracking.

The forwarding repository also supplies a bounded, actor-owned current-session
discovery read; unannotated current-session requests prepare the original human
before that read. Native enrollment is resolved lazily at the read, so unrelated
repository construction does not prematurely acquire unsupported forwarding
authority. Completion remains before synchronous original deadlines and actual
settlement. Co-located migrator, repository DI and fixture epoch-preservation
hooks are authored but unexecuted.

Seventy-one native controls are authored and unrun: 66 native DATA/SOURCE cases
and five genuine API/DI cases. The API cases exercise real Local authentication,
all five handlers, forwarding/current discovery, confidentiality and terminal
expiry; they do not certify genuine forwarded self-stop runtime acceptance.
Production/new API diagnostics are clean except eight pre-existing root imports.
One native test partial is clean; three fresh diagnostic requests timed out,
after earlier shared-fixture ambiguity reports. Provider acceptance stays open.

SQLite repository reads use bounded
SQL sorting/filtering at full tick precision and normalize stored offsets for
comparison; the exact-ID ownership read evaluates Domain time semantics on its
single row. No model/converter/schema change or unbounded client-side history
sorting is introduced. Ingress expiry uses injected TimeProvider. Removed the
retained fixture's cached-context query bypass; four diagnostic-sink lifecycle
controls now authenticate through genuine Local login.

Fifty-seven prior genuine SQLite support/precision controls remain unrun.
Source integration is not native installation, settlement or provider acceptance.

Admin support access is a persisted, time-boxed support session, not an impersonation cookie or tenant role grant.

- The real actor identity remains authoritative. `ICurrentUserService.UserId` continues to identify the authenticated instance admin; support metadata lives separately in `ISupportAccessContext`.
- The BFF stores only an opaque support-access session reference in server-side distributed cache, keyed to the authenticated user and OIDC `sid`. The browser does not receive access tokens, target-tenant role claims, or support-access authority claims.
- Runtime support context is explicit-header-only. Ordinary API requests without a BFF/server-injected `X-Support-Access-Session-Id` are treated as inactive even if the actor has a persisted active session.
- `SupportAccessSessionService` validates the forwarded session against persisted state, actor id, resolved tenant id, expiry, mode, and instance governance settings. Disabled support access, missing sessions, stopped sessions, expired sessions, actor mismatch, tenant mismatch, and write-mode-disabled sessions fail closed.
- Support access never creates `TenantUserRoleGrant` rows and never replaces tenant membership. Resource authorization must continue through operation decorators, the runtime authorization provider, Cerbos/local fallback parity, and HAL link filtering.
- `SupportAccessAuditMiddleware` records bounded API request evidence for active support sessions after authorization. It captures method, route pattern/name, status/outcome, correlation id, trace id, actor, target tenant, and session id, without raw request bodies, cookies, tokens, provider responses, or unbounded reason text.
- Tenant-facing support-access evidence is read-only. The Blazor tenant settings view resolves the current tenant through the BFF/API status path and renders audit drill-in only from the API/HAL `audit-events` link.
- Audit persistence failures are warning-level operational events and do not change the original API response; security-sensitive lifecycle events still belong in the support-access command transaction where the command handler creates the session/audit records.

## Incoming Webhook Public Ingestion

Some machine callbacks are intentionally anonymous because the provider signature is the authentication boundary. The Svix operational callback at `POST /api/integrations/svix/operational` and the registration-provider callback at `POST /api/integrations/registration/{provider}/{bindingId}/callback` are public-ingestion exceptions.

- Verify signatures over the raw body before parsing JSON. For Svix-compatible callbacks, verification uses `svix-id`, `svix-timestamp`, and `svix-signature` with a bounded timestamp tolerance and fixed-time signature comparison.
- Enforce a configured body-size limit before dispatching to provider-specific verification or Application commands.
- Treat the provider message ID as the replay/idempotency key. Duplicate verified deliveries are acknowledged but must not re-run side effects.
- Persist only the durable idempotency ledger fields needed for processing: tenant binding when present, provider name, provider message ID, idempotency key, event type, payload hash, redacted headers, and bounded status/failure metadata.
- ProblemDetails, logs, metrics, and traces must not include raw callback bodies, signature headers, authorization headers, secrets, tokens, tenant/user identifiers, provider message IDs, or raw verification exceptions.
- Registration provider callbacks add provider/binding route metadata server-side, capture only a bounded retained message/effect pointer, and acknowledge non-oversize invalid or duplicate deliveries with `202 Accepted` to avoid provider retry storms and tenant enumeration. The worker validates the Data Protection receipt (`Explore.RegistrationProviderCallbackReceipt` / `v1`) before any registration effect.

## Registration Provider Browser Embed Boundary

External registration embeds are browser-only presentation, not authority. The BFF route `/bff/registration-provider-embed/tenants/{tenantId}/events/{eventId}/workflows/{workflowId}/requirements/{requirementId}/channels/{channelId}/bindings/{bindingId}` is authenticated, same-origin, no-store, and accepts no query string. It fetches a server-generated launch descriptor via the generated API client, rejects lineage mismatches and non-approved HTTPS URLs, blocks local/private literal hosts, and emits a route-specific CSP: `default-src 'none'; frame-src {approved-origin}; frame-ancestors 'self'; base-uri 'none'; form-action 'none'; object-src 'none'; script-src 'none'; style-src 'none'`. The HTML contains only a sandboxed iframe (`allow-forms allow-same-origin allow-scripts`) and a `noopener noreferrer` new-tab fallback. Iframe load or navigation never completes a requirement; clients poll server-owned order/requirement status.

## Scoped AI Egress

`DiscoverAiAssistantModelsQueryHandler` authorizes the explicit discovery scope
before constructing any outbound client. Omitted scope is `Tenant`; being a
platform administrator does not promote a tenant request to instance authority.
Instance discovery requires current platform administration and the enabled
configured OpenAI-compatible origin. Tenant discovery and tenant provider
snapshots never inherit the instance local-network or Azure identity opt-in.

`AiTransportAuthority` separates public-only tenant clients from exact-origin
instance clients. Model discovery, OpenAI/compatible, Anthropic-compatible and
Azure SDK HTTP paths share the complete-answer literal-IP connector, original
TLS hostname, and disabled redirects/proxies/cookies. A forbidden DNS answer
rejects the whole set before a body or credential handoff; metadata remains
denied under every profile. Instance private access is an operator configuration,
not a caller-selectable transport flag.

Azure tenant requests use their own API key. Default Azure credentials are
instance-only and exclude managed identity, whose metadata traffic is never an
exception to the egress policy. Discovery errors use bounded fixed codes rather
than provider exception text, and provider failure does not invent models or
authorize a fallback. Native/API and socket regressions are authored; execution
and generated request metadata remain deferred to programme completion.

## Outgoing Webhook Egress

Outgoing LocalProvider endpoints are user-configured URLs, so delivery is an SSRF-sensitive egress boundary.

- Block loopback, localhost, RFC1918/private, link-local, metadata, and internal DNS destinations by default.
- Allow private CIDRs only through explicit operator configuration for deliberate self-hosted/internal delivery.
- Both `LocalWebhookDeliveryClient` and `RegistrationProvider.WebhookSink`
  use `VettedAddressConnector`. It resolves the complete A/AAAA answer set
  immediately before connecting, rejects any forbidden answer, normalizes
  IPv4-mapped IPv6, and opens the socket to a vetted literal IP. The original
  request hostname remains the HTTP/TLS/SNI identity with normal certificate
  validation; there is no second hostname lookup by the socket.
- Disable redirects, cookies and system proxies and use bounded connect/request
  timeouts. Connections are not reused across requests, so changes to the
  operator profile or DNS answers apply before the next handoff. This deliberately
  trades connection reuse for immediate policy enforcement.
- Metadata denial survives `BlockPrivateNetworks=false` and broad allowed CIDRs.
  IPv4 link-local metadata, AWS's IPv6 metadata address, Alibaba's metadata
  address and metadata hostnames are never authorized by webhook private opt-in.
  Unspecified, multicast and scoped/link-local IPv6 targets also stay blocked.
- A connection-time policy rejection settles Local delivery as non-retryable
  and registration submission as `PermanentBeforeHandoff`, rather than treating
  it as a retryable network error. Frozen destination, payload, credential
  version, signatures and claim fences are unchanged.
- Sign LocalProvider requests with Svix-compatible `svix-id`, `svix-timestamp`, and `svix-signature` headers over the raw body.
- Store endpoint signing material through secret refs and rotate through the endpoint rotation route; never return old or current secret material after the allowed one-time reveal path.
- Health checks and metrics may report provider mode, queue counts, bounded failure categories, and secret-resolution booleans only. They must not expose endpoint URLs, query strings, payload JSON, secret refs, tokens, authorization headers, full responses, or raw transport exceptions.

SvixProvider keeps the Svix API token server-side behind `webhooks.svix.auth_token`. App Portal URLs are generated by the backend and are short-lived; browser clients never receive the Svix API token.

## Event Report And Moderation Privacy

Event reporting separates reporter-facing status from moderator-facing review workflows.

- Public report options are content-light and anonymous only for published-event reportability discovery.
- Report submission and `my reports` reads require the authenticated current user. Reporter-facing responses contain status/reason/event/timestamp/contact-consent metadata only; they exclude evidence text, reporter hashes, provider workflow data, moderation cases, decisions, signals, and internal notes.
- Moderator queue/detail reads and moderation actions require event-resource authorization before handlers load or mutate report state.
- Moderator projections remain data-minimized even for authorized management callers. They expose workflow state, reason/priority/status, current case, authorized evidence text on detail reads, safe signal summaries, provider type, sync state, retry counts, and HAL action affordances. They do not expose stable reporter user/actor identifiers, evidence creator identifiers, decision moderator identifiers, raw provider case/signal identifiers, provider URLs, provider correlation identifiers, reporter fingerprints, raw provider payloads, raw provider errors, or unsafe notes.
- Blazor and other clients must use HAL rels (`report-event`, `moderation-reports`, `triage-report`, `assign-report`, `decide-report`, and `execute-report-decision`) as the action affordance source instead of local role/claim checks.
- Managed reporting routing uses the same privacy boundary. Tenant routing-state, tenant dashboard, and control-plane operations surfaces expose only redacted provider target identifiers, configured flags, aggregate queue/provider-sync counts, and server-emitted HAL actions (`routing-state`, `edit`, `test-osprey-provider`, `test-coop-provider`). Raw endpoint URLs, API keys, webhook secrets, provider payloads, callback signatures, raw provider errors, report evidence, and tenant lists are never returned by read DTOs, HAL resources, generated response models, logs, telemetry, or disabled-state text. Provider test actions are readiness checks only; they do not dispatch external HTTP requests.

Approved planned email privacy rules split reporter case-update consent from follow-up contact consent; both default false, are reporter-withdrawable through a HAL-gated action, and are revalidated immediately before provider handoff. Withdrawal suppresses queued work before that fence but cannot recall an already in-flight SMTP handoff. Anonymous reports cannot opt into email without a separately approved reporter-PII design. `EventReportDecision` remains the sole decision authority; outcome email materializes only after idempotent enforcement completion, never on Osprey signals, escalation, failed enforcement, or an unprocessed Coop callback.

Lifecycle-email destination authority is explicit and limited to two sources. `TenantUserVerifiedEmail` requires a current composite tenant membership and verified persisted address. `ManagedTenantAdministratorInvitation` additionally requires same-tenant persisted managed-provisioning authority and the exact decoded invitation destination. Incompatible pre-1.0 delivery ledgers are transactionally reset rather than granted a synthetic legacy authority; preserved inbox notifications and unrelated business/audit/settings data are not deleted. Address, subject, body, exact location, report evidence, consent data, and provider errors are excluded from logs, metrics, health, pointer payloads, and deduplication keys.

## Event Location Privacy

Venue data is the platform's sharpest personal-data edge: a private home address identifies a
household, not an account. The boundary is enforced server-side and mirrored, never decided, by the UI.

- **Purpose partitioning.** Public, attendee, and management reads are separate operations with
  separate response contracts. The anonymous public read never varies by authentication cookie and is
  the only cacheable one; attendee, management, review, and both writes are `private, no-store`.
- **Fail closed.** Unknown or unclassified venues resolve to hidden, not public. A private home's
  public label is always the generic `Private venue`; its rooms, room descriptions, street, postcode,
  and coordinates are never on the public contract at all. Access instructions, entry details, and
  door codes have no route purpose on any contract.
- **Entitlement plus time.** Exact fields require the venue policy, the merged instance/tenant
  governance ceiling, the requester's registration coverage, *and* the server clock passing the reveal
  instant. The browser clock is never consulted.
- **Audited exact reads.** Management reads append a PII-free `EventLocationExactReadAudit` record
  before returning, so who looked at an exact address is answerable without storing the address again.
- **Consent-backed ownership.** A location becomes a private home only when an authenticated actor
  supplies an explicit versioned acknowledgement, and ownership transfers only to the consenting user
  themselves. Ownership is never inferred from `CreatedBy`.
- **Erasure converges.** Erasing a user tombstones their owned home's identifying labels and rooms,
  flags every affected `EventLocation` for privacy review, and emits correction intents inside the same
  transaction. Organizers clear the flag only by pointing at a usable venue or an explicit TBA.
- **Affordance gating.** Blazor renders Edit and remediation strictly from `_links["edit"]` and
  `_links["remediate-location"]` on that specific resource. Structured data (JSON-LD) is built only
  from the anonymous public projection and only from venue name, city, and country — never from the
  attendee projection, and never with street, postcode, or coordinates.

## Event Registration Privacy

Event registration reads are self-service by default. Attendee identity is not a generic event-registration read concern.

- Generic registration list, registration detail, and by-session reads require the authenticated current user and return only registration rows owned by that user.
- `GET /api/eventregistration/by-user/{userId}` is self-only. A route user id that does not match the authenticated current user returns `403 Forbidden` before handler invocation.
- Client/API registration DTOs must not serialize registrant user ids, full names, or email addresses. A server-only `UserId` may remain on Application DTOs only when hidden from JSON and used for internal authorization/HAL context.
- Organizer or admin attendee-management workflows need a separate resource-authorized management projection before exposing attendee identity. Do not reuse self-read DTOs or anonymous/public event projections for attendee rosters.

Registration-form authoring is an authenticated, event-scoped control plane. All reads are private/no-store, all writes use the authenticated write rate limit and strong quoted concurrency preconditions, and operation authorization runs before repository access. The server enriches form authorization from the persisted parent Event; tenant IDs, organizer controller identities, machine status, and event-role assignments are never trusted from request bodies. Cerbos and local fallback both deny community contributors, listing submitters, tenant-only curators, instance administrators, machines, ambiguous organizer state, and unrelated tenant/event assignments.

Form DTOs may expose field governance, consent purpose code/text version, lifecycle status, provenance, schema hash, and concurrency stamps needed for authoring. They must not expose provider question IDs, registrant answers, PII, provider payloads, claims, roles, or capability booleans. Publication preflight and RFC 7807 failures identify bounded field/rule validation codes only and never echo answer data. Published versions are immutable; publication pins only artifacts generated from the current relational aggregate through the Application publication facade.

Walk-in optional-questionnaire discovery is anonymous but fails closed. The API emits the `optional-questionnaire` HAL relation and descriptor only for one active standalone attachment whose requirement is nonblocking and whose exact event-owned form version remains published with all pinned artifacts. Missing, deleted, foreign, incomplete, or mode-incompatible graphs return the same `404` shape and do not disclose attachment state. Attachment writes remain authenticated, event-authorized, rate-limited, and protected by strong optimistic concurrency.

### Promotion Code And Redemption Boundary

Promotion codes are bearer-like discount inputs, not identities or authorization claims. Plaintext is accepted only on create, publish, rotate, or order-apply request paths and is never persisted. Browser-safe management resources and order resources expose a masked label only; successful create and rotate command responses are the sole response exception and return one-time `issuedCode`. Persistence stores an HMAC-SHA256 digest, positive key version, active/retired state, and tenant/Event/catalog/currency scope as shadow metadata. Digests, key versions, secret references, and reservation identifiers are excluded from OpenAPI, generated clients, logs, metrics, traces, health, and HAL, while plaintext appears in generated request models only where submission is required and in those two issued-code responses.

Digest input is the normalized uppercase-trimmed code bound to tenant and Event. The backend resolves the dedicated instance secret `promotions.code_lookup_hmac_key` through `SecretBinding` with qualifier `v{keyVersion}` and environment binding `PROMOTIONS_CODE_LOOKUP_HMAC_KEY`; each qualified key is base64 and at least 32 bytes. `Promotions:CodeLookup:ActiveKeyVersion` selects the version for new code rows. Lookup computes candidates only for persisted scoped key versions, so planned key rotation must provision the new qualified key before activating it and retain every old qualified key until no active code row references that version. Code rotation retires the old digest row instead of rewriting historical reservations. Plaintext `issuedCode` is present only in successful create and rotate command responses and must be treated as one-time display material.

Redemption runs in a serializable transaction under tenant filters and deterministic definition/code locks. Code matching is constrained by tenant, Event, catalog version, active code, and key version before definition scope, currency, window, lifecycle, limits, purchaser identity, one-active-order slot, and pinned fee-policy facts are applied. Active and consumed reservations count toward limits. Purchaser precedence is account, then verified normalized email only without an account, then purchaser actor only without either stronger identity. This prevents one order from being counted under multiple purchaser identities while avoiding a claim that an unverified guest email is verified authority.

The API deliberately maps an empty or overlong submitted code, wrong account ownership, missing/invalid/expired guest capability, wrong scope, unknown or retired code, exhausted limits, and conflicting active reservation to the same registration-order `404`. The failure body never confirms whether a code exists. Syntactically malformed JSON is rejected earlier by the global safe `400` validation boundary. Guest apply/remove are `PublicTransactional`, require `Idempotency-Key`, use the 10-per-60-second effective-IP policy with no queue, and receive the capability only in `X-Registration-Order-Capability`. Browser requests remain subject to BFF antiforgery validation. Idempotency replay protection prevents cached response metadata from weakening no-store behavior.

Discount arithmetic is checked integer minor-unit arithmetic. The resulting order and line snapshots, masked label, and reservation identity are persistence facts, while public DTOs expose only the amounts and masked label needed to explain pricing. Platform fees and optional contributions are recomputed from the post-discount organizer amount; the contribution remains separate from organizer earnings and the promotion discount. Free finalization consumes the reservation atomically with lifecycle work. Cancellation, rejection, waitlisting, and recovery release an active reservation once. Organizer revocation is immediate at the server-owned decision instant and prevents new redemption without rewriting accepted reservation or snapshot history; there is no caller-scheduled effective time. No Phase 17 path creates a Stripe Checkout session, `PaymentAttempt`, payment webhook effect, payment-success transition, refund, dispute, or reconciliation record; navigation or an order reaching `AwaitingPayment` is not proof of payment.

### Registration Payment Navigation Boundary

Payment start and retry are durable local operations: they claim or reuse a `PaymentAttempt` and dispatch effect or requeue only a parked pre-handoff effect. They never synchronously create a provider Checkout session. `Unknown`, `Processing`, `Succeeded`, and `NeedsReconciliation` are not retryable. Status responses are private/no-store and exclude provider accounts, provider object/request IDs, idempotency material, capabilities, PII, and raw errors.

The browser follows only the same-origin `checkout-redirect` HAL relation. Its rate-limited antiforgery POST executes in browser fetch so Set-Cookie reaches the browser under InteractiveServer, Auto, and WebAssembly; guest capability exists only in `X-Registration-Order-Capability`. A dedicated random checkout-session cookie is independent of renewable authentication cookies. Both checkout cookies are Secure, HttpOnly, SameSite=Strict, PathBase-scoped, and short-lived. The compact protected payload contains only audience/order/session-digest/nonce metadata; the allowlisted target remains server-side. Consuming GET requires the exact `Sec-Fetch-Site: same-origin` value; `same-site`, `cross-site`, `none`, and missing are rejected before ticket validation. Anonymous issue limiting uses trusted post-forwarding effective IP plus resolved tenant only, while authenticated limiting uses stable user ID; caller cookies cannot change either partition. Issue uses abort-aware prepare/commit with server rollback, while JS operation IDs and AbortControllers cancel stale fetches on replacement, route disposal, or .NET cancellation. Wrong context, aborted requests, and host rotation do not burn or overwrite a valid nonce. Split uses Redis Lua compare-and-delete atomics and fails closed; standalone bounds and scavenges memory. No bearer enters paths, traces, logs, JSON, or browser-readable storage.

The API accepts a configured Checkout destination only when it is HTTPS on the default port, has no user info or fragment, and its normalized IDN host exactly matches `Payments:Stripe:AllowedCheckoutHosts`; wildcard hosts are invalid. The payment drain accepts `PublicBaseUrl` only as an HTTPS base URL with no query or fragment and preserves a normalized application subpath. Missing or invalid configuration defers new Checkout handoff without changing free-order finalization or stopping authoritative reconciliation.

## BFF Antiforgery Contract

Unsafe browser requests through the BFF at `/api/*`, including anonymous requests, must validate antiforgery tokens. Split validates at the YARP proxy boundary; Standalone validates in `CombinedApiBridgeMiddleware` before API dispatch. Direct `Explore.API` bearer-token and API-key callers do not cross the browser BFF boundary and are not subject to BFF antiforgery validation.

- Token issuance: `UseAntiforgeryTokenMiddleware` calls `IAntiforgery.GetAndStoreTokens` on non-static `GET` requests and writes the request token to the readable `XSRF-TOKEN` cookie. Static assets bypass issuance so the antiforgery service does not disable browser caching for immutable UI resources.
- Header contract: clients send the token back in the `X-CSRF-TOKEN` header. This matches the BFF `AddAntiforgery` configuration.
- Browser client path: `BrowserCredentialsMessageHandler` sends browser credentials, and `BffAntiforgeryMessageHandler` adds `X-CSRF-TOKEN` for `POST`, `PUT`, `PATCH`, and `DELETE` requests.
- Server self-call path: `BffCookieForwardingHandler` forwards captured cookies and mirrors `XSRF-TOKEN` into `X-CSRF-TOKEN` when InteractiveServer code calls BFF endpoints.
- Endpoint validation: unsafe minimal BFF endpoints call `.ValidateAntiforgery()`, which returns `400 Antiforgery validation failed` for missing or invalid tokens.
- API-path validation: unsafe `/api/*` requests validate through `EventApiProxyExtensions` before YARP forwarding in Split and through `CombinedApiBridgeMiddleware` before API dispatch in Standalone. Existing setup-secret and anonymous onboarding/bootstrap decisions remain outside this browser-antiforgery check.
- Protected endpoint families include auth refresh, support-access start/stop, storage upload session/proxy, payment Checkout redirect resolution, preference mutations, and appearance profile mutations.
- InteractiveServer storage upload self-calls use a short-lived Data Protection protected `X-ISLAMU-BFF-SELF-CALL` token bound to method, path, host, and authenticated user. That token lets same-process server calls satisfy the same endpoint filter without turning browser-originated storage uploads into an antiforgery exception.
- Documented exceptions are setup-secret bootstrap endpoints and `/bff/auth/refresh-session/internal`; these remain constrained by setup credentials, server-owned setup/session state, authorization where applicable, and rate limiting because they run before or outside normal browser antiforgery semantics.

Do not add new unsafe `/bff/*` endpoints without either `.ValidateAntiforgery()` or a documented bootstrap/internal exception with equivalent compensating controls.

### Public Transactional Capability Foundation

Public transactional capabilities are opaque, scoped, single-purpose, expiring bearer values and never prove user identity. Admission recovery now implements this foundation with keyed lookup digests, constant-time comparison, active-key rotation, atomic single-use consumption, and encrypted delivery intents. Plaintext capabilities are revealed only through their intended delivery boundary and are never persisted, logged, exposed as browser authority claims, or returned by administrative status surfaces.

ADR-022 and ADR-023 apply the same foundation to paid checkout, ticket recovery, transfer acceptance, admission credentials, and scanner operation. Stripe onboarding and Checkout return URLs are navigation only; raw signed webhook evidence plus account/payment retrieval and reconciliation determine provider truth. Paid admission requires the confirmed order, one exact reconciled success observation, its succeeded provider-neutral payment attempt, and matching currency/minor-unit snapshots; missing authority keeps the durable finalization effect retryable. Successful refunds reach admission only through persisted line allocations and accepted commercial snapshots: full matching ticket-line allocation revokes, while partial and unrelated add-on allocation preserves. Order and event cancellation use identifier-only outbox messages and idempotent transactional credential revocation. Admission QR content is a versioned high-entropy opaque credential with no PII, amount, email, display ID, or authorization claims, and persistence keeps only a keyed lookup digest. Transfer and reissue rotate the credential. Scanner capabilities are separately hashed, tenant/event/target/action/expiry scoped, revocable, and excluded from ordinary logs and metrics. Initial admission validation is online; offline signing remains deferred pending key-custody and revocation design.

Admission recovery requests are anonymous `PublicTransactional` writes protected by the exact
per-IP policy and idempotency middleware, while a chained limiter independently applies the
tenant-scoped recovery budget. Capability consumption retains the dedicated tenant limiter and
deliberately bypasses idempotency replay: the keyed, expiring capability is atomically single-use,
and replaying a cached successful bearer response would violate that authority.

### Admission Check-In Authority Boundary

Phase 21 admission check-in keeps staff and scanner authority deliberately separate:

| Path | Authentication | Target authority | Prohibited authority |
|---|---|---|---|
| Staff `/api/events/{eventId}/admission/check-ins` | Existing BFF/JWT staff authentication | Event check-in permission; request body carries `TargetId` | Scanner bearer, roster/payment/registration authority outside the authorized event. |
| Scanner `/api/admission/scanner/check-ins` | Dedicated `AdmissionScanner` authentication scheme | Authenticated capability supplies the one exact target | Caller-selected target, staff-role substitution, roster/payment/registration authority. |

Every write remains authenticated. Capability authentication is necessary but not sufficient: the
Application layer rechecks tenant, event, exact target, allowed action, expiry, and revocation scope
on every operation. One `AdmissionScannerCapability` is bound to **one exact `AdmissionTargetId`**;
a separate target requires a separate capability. This prevents a bearer from choosing or spanning
door scopes.

Capability plaintext is consumed only by the dedicated authentication service and is never forwarded
as a controller or orchestration value. Issuance persists a keyed digest and supports exactly one
plaintext disclosure to the successful issuance winner. Reads and revocations expose masked data
only. The issuance action suppresses generic HTTP idempotency response storage because its own
tenant-qualified `IssueRequestId` fence returns plaintext only to the winner; an optional
`Idempotency-Key` can neither persist nor replay that response. Credentials, capability values,
ticket/actor/device identifiers, raw scan input, and free-form
reasons are excluded from ProblemDetails, logs, metrics, traces, and export-safe audit.

Scanner paths select the dedicated authentication scheme before rate limiting. Valid capabilities
partition the limiter and idempotency fingerprint by the authenticated capability UUID, while
invalid traffic remains in the anonymous partition; neither the plaintext header nor its digest is
stored as an identity. Capability issuance requires an existing active target under the same
tenant/event and a `PlatformManaged` participation configuration. Revocation verifies the routed
event before mutating the capability, preventing event-A authority from revoking event-B scanners.
Revoking one capability is the device-containment control. Stopping an `AdmissionTarget` is the
stronger serialization barrier: staff check-in, scanner check-in, and new scanner-capability
issuance all take the same target fence and fail closed until authorized restore. Dependency
failure reports the target state as `Unavailable` rather than fabricating a durable `Stopped`
decision.

Public failures are deliberately generic: malformed, revoked, expired, wrong-tenant, wrong-event,
and wrong-target authority return the same bounded rejection. Internal append-only audit facts may
record only one closed undo reason code (`OperatorCorrection`, `DuplicateScan`, `WrongTarget`, or
`ExceptionalReconciliation`), never operator prose. A generic response must not be expanded into a
diagnostic oracle.

The client action boundary is HAL. `check-in-admissions` is the entry relation, and check-in, undo,
issuance, revocation, stop, restore, and reconciliation controls are rendered only when the server
emits their relation. A missing relation is a denial; cached roles, claims, status guesses, or scanner
state cannot recreate it. See [Admission Check-In Operations](OPERATIONS.md#admission-check-in-operations-phase-21)
for the incident and restore procedures.

## Storage Upload Session Binding

The Blazor BFF upload proxy is an SSRF-sensitive boundary because browser uploads could otherwise try to make the server send bytes to attacker-chosen destinations. Browser callers must not control provider, tenant, destination URL, object key, local path, or max-size policy.

- Browser upload flow starts with `/bff/storage/upload-session`. The BFF asks the API for a provider-neutral upload session and stores only the approved session metadata under an opaque BFF upload-session id.
- `/bff/storage/upload-proxy` accepts `uploadSessionId`, `contentType`, and `file`, not a trusted raw `uploadUrl`, provider object key, or filesystem path. It resolves the BFF session server-side and rejects missing, expired, cross-user, content-type-mismatched, size-mismatched, or unknown sessions.
- The BFF streams bytes to the API upload-session content endpoint. The API owns provider selection and writes to the selected `IFileStorageProvider`.
- Arbitrary HTTPS URLs, private/internal hosts, local filesystem paths, or presigned-looking attacker values must not be proxied merely because they resemble storage destinations.
- Upload sessions are short-lived, user-bound, content-type-bound, and consumed after successful upload. This keeps the browser path bound to a server-issued upload intent without duplicating tenant storage policy in the UI layer.
- Upload-session reservation rejects incoherent access metadata before storage-policy resolution or quota reservation. `public_image` requires a safe-raster MIME/extension pair and an image purpose; image purposes cannot be paired with non-raster metadata.
- Raster upload finalization accepts only exact, parameter-free `image/jpeg`, `image/png`, `image/gif`, `image/webp`, or `image/avif` declarations with matching extensions. The complete bounded container must match its declaration and be structurally framed through exact EOF before provider storage; non-raster signature checks retain prefix streaming.
- `SafeRasterContentPolicy` in Application is the one shared authority used by upload finalization, safe image-reference checks, AI image ingress, public delivery eligibility, the ATProto gateway, and PostgreSQL thumbnail materialization. Browser/AI paths use its JPEG/PNG/GIF/WebP subset; server/ATProto paths may additionally accept AVIF.
- Storage metadata updates cannot change byte identity: file type, MIME, extension, size, checksum, provider, and object key remain server-owned. Access updates are evaluated as the merged existing-plus-requested state so separate update groups cannot promote unsafe bytes into a public image.
- This structural guarantee does not mean the raster is decoded, sanitized, fully codec-valid, or malware-free. Pixel dimensions, decompression behavior, content moderation, and malware scanning remain outside this policy; existing upload-byte limits remain authoritative.
- BFF/API storage logs must not include raw upstream response bodies, presigned URLs, signatures, tokens, object keys, filesystem paths, filenames, or object secrets. Use safe fields such as status code, presence booleans, bounded provider labels, and session failure code.

Server-owned internal finalization, download, deletion, and reconciliation code may call a provider directly after applying its trust-boundary checks. No provider upload URL or destination is exposed to browser upload code; browser-facing paths use only the upload-session contract.

The untrusted upload allowlist deliberately excludes SVG and other active document formats. Trusted, packaged static SVG icons and illustrations remain valid presentation assets because they do not cross the storage upload boundary.

## File Intake, Provider Custody and Persisted Windows

`FinalizeStorageUploadSessionCommandHandler` passes the reservation's captured
`PolicyMaxUploadBytes` to `StorageContentSignaturePolicy`. The policy rejects
non-positive or excessive lengths before reading input or allocating the complete
raster buffer. Raster framing remains exact-through-EOF; generic PDF/Office
checks remain extension/signature checks, not event-resource package inspection
or malware scanning. A failed inspection settles the no-provider-I/O attempt and
releases its reservation through the existing transaction owner.

`EventResourceDocumentInspection` retains its private, exact-length temporary
snapshot and transfers the validated handle, never a reopened caller path.
`EventResourceDocumentPolicy` keeps exact PDF/DOCX/PPTX declarations and bounded
OOXML directory, expansion, part, XML-depth, DTD and relationship checks.
Inspection is not a Clean scan verdict. Unscanned resource access/publication
continues to require the separate instance-owned policy opt-in.

The registration CSV sink has a 64 KiB UTF-8 budget. It now accounts for quoted
field framing, doubled quotes, separators and newlines before sorting keys,
escaping text or materializing the CSV string/byte array. Generated CSVs retain
captured producer custody and disclosure deadlines before handoff and before
activation. Native registration file answers remain disabled by default by
`RegistrationFileAnswerOptions`; an existing answer file starts quarantined and
NotScanned. Audited manual release does not turn that state into a malware verdict.
External provider file fields remain opaque references rather than remote fetch
instructions.

Upload quota reservation remains serializable. Physical storage references,
including hidden or soft-deleted owners, govern retirement; filtered owner
projections cannot release independently retained evidence. Producer settlement
and durable tombstones preserve the captured target after uncertain writes.
`EventResourceStorageCleanupService` deletes only claimed retired custody and
requires confirmed absence; elapsed time alone cannot settle a pending producer.

Local storage requires a dedicated private root with service-controlled ancestors,
not a public static-file mount. Hosted `LocalFileStorageOptionsValidator` rejects
overlap with the actual web root, including a storage root that contains that web
root. `LocalFileStorageProvider` rejects existing reparse/link paths through the
root, ancestors and object target for provider operations. Recursive inventory
does not follow linked directories. Newly created Unix storage directories use
0700 and temporary objects use 0600; existing directory permissions and Windows
ACLs remain deployment custody responsibilities.

These path checks are not an atomic no-follow filesystem API. A deployment where
an adversary can concurrently replace roots, ancestors or objects is unsupported.
Operators must also exclude captured historical roots from reverse-proxy/static
aliases: host web-root validation cannot inspect an external ingress configuration.
Changing today's root never relocates old captured targets.

S3-compatible endpoints are administratively selected storage egress, not
browser-supplied upload destinations. `StorageProviderBinding` rejects credentials,
query and fragment components and captures bucket/endpoint/version and retained
secret references. HTTP is permitted for explicitly private internal providers;
external providers require operator-controlled TLS and namespace policy. Buckets
must deny anonymous object access. Authenticated preflight reachability and probe
write/delete success do not prove that anonymous access is denied.

`EventResourceConfiguration` declares
`ck_event_resources_relative_availability_order`: two non-null equal relative
anchors require end-offset ticks greater than start-offset ticks. The existing
boundary-shape and absolute-order checks remain separate. Distinct anchors are
resolved against the schedule, not compared by offset alone; nullable bounds
remain valid. The constraint requires generated provider migrations before
deployment. Malformed historic rows must be identified before schema admission,
not hidden by weakening reconstruction.

## Storage Object Download Boundary

Storage download access uses stable storage object IDs, never browser-supplied provider keys or local paths. Metadata/list/detail routes are authenticated and authorized with `islamuevent_storage_object:view`; content streaming uses `download`; presigned URL generation uses `presigned_download`. The dedicated anonymous route is `GET /api/storageobject/{id}/public`, which is limited by the storage content reader to active, non-deleted `public_image` objects with an image purpose and an exact safe-raster MIME/extension pair. Eligibility is checked before a provider is resolved or opened.

Authenticated content reads and presigned-download decisions retain lifecycle, tenant-filter, authentication, and owner checks. Structurally eligible raster metadata may be presented inline through the API; authenticated non-raster content is returned with a sanitized attachment disposition. Streamed responses preserve range processing, Last-Modified, checksum ETags, `nosniff`, and restrictive CSP headers.

Presigned URLs are bearer credentials. API responses containing them must not be output-cached, must send no-store cache metadata, and must not log the URL, signature, token, object key, bucket path, or raw provider error. The presigned response intentionally keeps `ObjectKey` empty, and the provider request forces an attachment response-content-disposition using the sanitized display name. Browser image projections never sign raw object keys; metadata-backed storage images use the stable `/api/storageobject/{id}/public` route, while explicitly external URLs remain external. Consumers must treat a returned presigned URL as short-lived secret material.

## Email Dispatch Operator Boundary

EmailDispatch status and delivery controls are operational APIs, not general tenant data reads. `GET /api/admin/email-dispatch/status`, tenant pause/resume, park, and replay all require authentication plus operation resource authorization against `islamuevent_email_dispatch`. Status uses `view`, tenant pause/resume uses `manage_tenant`, parking uses `park`, and replay uses `replay`.

Only tenant administrators for the resolved tenant and instance administrators should receive these operator decisions from Cerbos or local fallback. Regular authenticated users must receive `403 Forbidden`. The status projection must stay sanitized: no recipient email, subject, plain text or HTML body, reply-to, provider message id, raw SMTP/provider error, object key, token, or secret-derived metadata. HAL `replay` and `park` links are the only client affordance source for row-level controls.

Dispatch-time unsubscribe handling is part of the same boundary. The worker checks persisted `UserNotificationPreference` after claiming a row and before SMTP handoff for mapped lifecycle categories; opted-out rows become terminal `Skipped` outcomes instead of provider failures or retries. Outgoing email may contain opaque unsubscribe tokens in `List-Unsubscribe` headers and body links, but admin status APIs, logs, metrics, and health details must not expose those tokens or rendered message bodies. `Skipped` rows are terminal and must not receive replay or park HAL affordances.

Forwarded-host trust for direct API traffic:

- `Explore.API` only applies `X-Forwarded-Host`, `X-Forwarded-For`, and `X-Forwarded-Proto` when a trusted proxy boundary is configured through `ForwardedHeadersTrust`.
- Host-derived tenant resolution must use normalized `Request.Host` after trusted forwarded-header processing, not raw `X-Forwarded-Host`.
- If no trusted proxy boundary is configured, the API ignores forwarded host/IP headers and falls back to the direct request host and remote IP.
- The Split BFF uses the same validated proxy/IP network trust model for `X-Forwarded-For` and `X-Forwarded-Proto`, defaults to loopback-only trust, and never enables `X-Forwarded-Host`.
- BFF endpoint antiforgery validation runs after authentication and authorization but before endpoint rate limiting, so invalid checkout CSRF attempts cannot consume guest checkout permits.

## Authorization Boundary

Server-side enforcement is layered:

1. API endpoint-level attributes (`[AllowAnonymous]`, `[Authorize]`).
2. Application `RequestAuthorization<TRequest>`, utilized by native operation authorization decorators:
   - Checks `[AuthorizeResource]` for the fixed catalog resource/action; there is no `IAuthorizedRequest` contract.
   - Resolves `ISecureRequest` typed facts, then optional typed enrichment, then authoritative persisted-resource overrides.
   - Native void commands, result commands and queries all resolve behind authorization, outside performance timing. Existing exact public, capability and worker authorities remain owner-enforced.
3. Runtime provider (`RuntimeAuthorizationProvider`) deciding Cerbos vs fallback.

See [AUTHORIZATION.md](AUTHORIZATION.md) for the full provider model, request patterns, and role boundary details.

Hard deny behavior:

- The shared evaluator throws `AuthorizationException` on ordinary denial and `AuthorizationProviderUnavailableException` on provider unavailability; no protected business operation executes in either case.
- API exception handling retains distinct forbidden and unavailable RFC 7807 responses.
- Final native DI descriptors reject raw replacements. Scope-local construction guards reject native reentry through opaque aliases with bounded type-only errors and `finally` cleanup. Production preflight checks metadata without running operations; CI resolves complete native graphs in disposable scopes. See [native composition](ARCHITECTURE.md#protected-native-operations).

Paid-event publication repeats its policy, organizer, connection, currency, disclosure, and commerce-authority checks in the server-side publish transaction; browser preflight is advisory UI state only. The organizer payment connection and policy reads are authenticated `private, no-store` resources. Browser policy responses omit policy and tenant identifiers. Browser-visible connection state is limited to status, merchant country, charge-capability state, requirements state, supported currencies, and readiness timestamp. It must not contain provider, platform, account, tenant, actor, connection, lineage, or evidence identifiers. Hosted onboarding exposes only an absolute HTTP(S) URL and whether an existing connection was reused; return and refresh redirects never assert readiness.

## Runtime Authorization Providers

Provider selection:

- Tenant BYO Cerbos (if configured) has priority.
- Else instance setting `AuthorizationProvider` chooses:
  - `"cerbos"` -> `CerbosAuthorizationService`
  - default/other -> `FallbackAuthorizationService`

Failure behavior:

- Instance Cerbos failure denies all authorized requests (fail-closed). The operator explicitly chose Cerbos; falling back to a potentially more permissive local RBAC would silently bypass intended policies.
- Instance provider-mode read failures also enter the Cerbos fail-closed path and log only safe failure-type metadata; they do not default open to local RBAC.
- BYO Cerbos:
  - Any PDP failure -> provider-instance fallback `SafeMode` (deny all except instance admin path).
  - There is no fail-open configuration. The `cerbos.failure_mode` setting was deleted; BYO PDP outages always fail closed into safe mode.
  - BYO config resolver failures activate provider-instance safe mode instead of silently using local RBAC.
  - `cerbos.mode=custom_endpoint` with a blank PDP endpoint preserves BYO mode/failure mode and any explicit BYO Admin API config; runtime authorization activates safe mode rather than falling back to the instance PDP.

Runtime failure logs must not include raw PDP/Admin API endpoints, Admin API credentials, JWTs/tokens, response bodies, or exception objects/messages. Log failure type, request/correlation identifiers, counts, modes, and actions only.

## Policy Topology

Authorization policies are organized in three tiers:

### Static Policies (Disk)

Static resource policy files plus `derived_roles.yaml` live in `cerbos/policies/`. Avoid relying on an exact count in docs; architecture tests and policy parity checks are the safer source of truth.

- **`derived_roles.yaml`**: Resolves instance admin, tenant admin, and org admin roles from principal attributes and resource context.
- **Resource policies** (`{kind}.yaml`): Each defines rules per derived role and `authenticated_user`. Instance admin gets wildcard `"*"`, tenant/org admin get CRUD, authenticated user gets `"view"`.
- **Standard actions**: `view`, `create`, `update`, `delete`.
- **Extended actions**: `manage_members`, `lock`, `unlock`, `viewsharedcontacts`, `exportsharedcontacts`, `sync_diff`, `sync_apply`.

### Package Publishing (Admin API Store)

Cerbos policy publishing is package-based. `IPolicyPackageService` builds the bundled policy package from the static policy manifest and source files, then pushes that package through the configured Cerbos Admin API endpoint and triggers reload/status handling.

- Setup, admin UI, and zero-touch boot sync use the same package service rather than ad-hoc runtime role-policy generation.
- Manual ZIP fallback exports the same bundled package for operators to install with Cerbos tooling when Admin API sync is unavailable.
- Custom role CRUD remains represented through the application authorization catalog and policy package model; dynamic role-derived policy generation is deferred until it is reintroduced as a package-manifest contributor.

### BYO Cerbos (Per-Tenant Override)

Tenants may point to their own Cerbos PDP endpoint via tenant settings:

- Receives the same `AuthorizationCheck` payloads as the instance PDP.
- `AuthorizationCheck.Scope` enables per-tenant policy resolution within the BYO PDP.
- Optional BYO Admin API endpoint and credentials can target package sync/status independently of the PDP endpoint.
- Failure modes: any PDP failure activates provider-instance safe mode (deny all except instance admin); `open` is deprecated and ignored at runtime.
- A blank custom PDP endpoint is treated as a BYO runtime configuration error, not as an instruction to use the instance PDP. Any explicit BYO Admin API config is still preserved for package operations.
- Only applies to resource checks. Setting access always uses the instance provider.

### Authorization Catalogs

| Catalog | File | Purpose |
|---|---|---|
| `AuthorizationActions` | `Application/Authorization/AuthorizationActions.cs` | Action string constants matching Cerbos policy action names |
| `ResourceKinds` | `Application/Authorization/ResourceKinds.cs` | Resource kind string constants matching Cerbos policy file names |
| `ResourceDescriptors` | `Application/Authorization/ResourceDescriptors.cs` | DTO → authorization metadata extractors (kind, id, attributes, scope) |

### Custom Property Authorization Policies

Five resource policies govern custom property operations:

| Policy File | Resource Kind | Actions | Notes |
|---|---|---|---|
| `custom_property_template.yaml` | `islamuevent_custom_property_template` | view, create, update, delete, sync_diff, sync_apply | Template/runtime definition CRUD + sync operations. Tenant admin can manage templates within their tenant; hard purge routes additionally require the API Admin role. |
| `custom_property_value.yaml` | `islamuevent_custom_property_value` | view, create, update, delete | Runtime value CRUD. Org admin can manage values for their organization's entities. |
| `custom_property_projection.yaml` | `islamuevent_custom_property_projection` | view, update | Projection admin (rebuild, drain). Tenant admin can trigger rebuilds and drain dirty scopes. |
| `custom_property_governance.yaml` | `islamuevent_custom_property_governance` | view | Governance reporting. Tenant admin can view governance recommendations. |
| `platform_namespace.yaml` | `islamuevent_platform_namespace` | view, create, update, delete | Platform-reserved namespace protection. **Explicit deny** for tenant admin and org admin on write operations. Only instance admin can write. |

#### Endpoint-to-Policy Mapping

| Endpoint | Controller | Action | Resource Kind | Policy Rule |
|---|---|---|---|---|
| `GET /api/event/{id}/custom-property-definitions` | `EventCustomPropertyDefinitionController` | view | `islamuevent_custom_property_template` | AllowAnonymous |
| `POST /api/event/{id}/custom-property-definitions` | `EventCustomPropertyDefinitionController` | create | `islamuevent_custom_property_template` | Authorize |
| `PATCH /api/eventcustomproperty/{id}` | `EventCustomPropertyController` | update | `islamuevent_tenant` | Authorize; persisted definition binds tenant authority |
| `PATCH /api/eventsessioncustomproperty/{id}` | `EventSessionCustomPropertyController` | update | `islamuevent_tenant` | Authorize; persisted definition binds tenant authority |
| `PATCH /api/custompropertydefinition/{id}` | `CustomPropertyDefinitionController` | update | `islamuevent_tenant` | Authorize; persisted definition binds tenant authority |
| `DELETE /api/event/{id}/custom-property-definitions/{defId}` | `EventCustomPropertyDefinitionController` | delete | `islamuevent_custom_property_template` | Authorize |
| `DELETE /api/eventcustomproperty/{defId}/purge` | `EventCustomPropertyController` | update/delete | `islamuevent_custom_property_template` | Admin role |
| `DELETE /api/eventsessioncustomproperty/{defId}/purge` | `EventSessionCustomPropertyController` | update/delete | `islamuevent_custom_property_template` | Admin role |
| `DELETE /api/custompropertydefinition/{defId}/purge` | `CustomPropertyDefinitionController` | update/delete | `islamuevent_custom_property_template` | Admin role |
| `GET /api/event/{id}/custom-property-values` | `EventCustomPropertyValueController` | view | `islamuevent_custom_property_value` | AllowAnonymous |
| `POST /api/event/{id}/custom-property-values` | `EventCustomPropertyValueController` | create | `islamuevent_custom_property_value` | Authorize |
| `PUT /api/event/{id}/custom-property-values/{valId}` | `EventCustomPropertyValueController` | update | `islamuevent_custom_property_value` | Authorize |
| `DELETE /api/event/{id}/custom-property-values/{valId}` | `EventCustomPropertyValueController` | delete | `islamuevent_custom_property_value` | Authorize |
| `POST /api/admin/custom-property-projections/rebuild` | `CustomPropertyProjectionAdminController` | update | `islamuevent_custom_property_projection` | Authorize |
| `POST /api/admin/custom-property-projections/drain-dirty-scopes` | `CustomPropertyProjectionAdminController` | update | `islamuevent_custom_property_projection` | Authorize |
| `GET /api/admin/custom-property-projections/status` | `CustomPropertyProjectionAdminController` | view | `islamuevent_custom_property_projection` | Authorize |
| `GET /api/admin/custom-property-projections/events/{eventId}` | `CustomPropertyProjectionAdminController` | view | `islamuevent_custom_property_projection` | Authorize; `exposureCeiling` limits row visibility |
| `GET /api/admin/custom-property-projections/sessions/{eventSessionId}` | `CustomPropertyProjectionAdminController` | view | `islamuevent_custom_property_projection` | Authorize; `exposureCeiling` limits row visibility |
| `GET /api/custom-property-governance/recommendations` | `CustomPropertyGovernanceController` | view | `islamuevent_custom_property_governance` | Authorize |

#### Platform Namespace Protection

The `platform_namespace` policy enforces a hard boundary around the `platform` namespace:

- **Instance admin**: Full CRUD (wildcard `"*"`).
- **Tenant admin / Org admin**: **Explicit deny** on `create`, `update`, `delete`. Can only `view`.
- **Authenticated user**: `view` only.

This ensures platform-defined property definitions (e.g., standardized fields shared across all tenants) cannot be modified by tenant-level administrators. The deny rule takes precedence over any derived role grants.

## Scoped Policy Resolution

Authorization checks carry explicit scope context via `AuthorizationCheck.Scope` (containing `TenantId` and/or `OrganizationId`). This enables fine-grained policy routing:

### Resolution Order

1. **Check scope** — `AuthorizationCheck.Scope?.TenantId` is preferred when set by a resource descriptor.
2. **Ambient context** — `ITenantContext.TenantId` is used as fallback when check scope is null.
3. **Cerbos scope field** — The effective tenant ID populates the Cerbos resource `scope` field only when `Cerbos:UsePolicyScope=true`, enabling per-tenant policy overrides within a shared PDP.

By default, runtime HATEOAS checks keep tenant context in resource attributes and do not set Cerbos resource scope. If `Cerbos:UsePolicyScope=true` is enabled, the instance Cerbos PDP must run with `engine.lenientScopeSearch=true` and have a complete scoped-policy chain; otherwise Cerbos can return missing decisions and permission-bound HAL links fail closed.

### Override Strategy

| Tier | Policies | Override Behavior |
|---|---|---|
| Instance PDP | Static (disk) + Dynamic (DB store) | Baseline for all tenants |
| BYO PDP | Tenant-controlled | Full override — all checks route to tenant endpoint |
| Scoped policies (planned) | Per-tenant Cerbos scoped resources | Selective override — only matching scopes diverge |

### Contract Enforcement

JSON schemas in `cerbos/policies/_schemas/` enforce structural contracts across all tiers:

- **Principal schema** (`principal.json`): Validates `isInstanceAdmin`, `tenantMemberships`, `orgMemberships` on every check.
- **Resource schemas** (`{kind}.json`): Validate required attributes (e.g., `tenantId`, `actorId`) per resource kind.
- **Enforcement mode**: `warn` (logs validation errors without denying). Set to `reject` in production to force-deny malformed checks.
- **BYO alignment**: BYO PDPs should adopt the same schemas to maintain contract parity. Schema files are distributed alongside static policies.

## Claim Fallback Rules in Code

`Explore.Application.Authentication.PlatformIdentityPrincipalExtensions` is the single authority for turning a
`ClaimsPrincipal` into a platform user id. `IUserContext` and `EventControllerBase` both delegate to it, so
there is one chain rather than the three divergent ones that previously coexisted.

Order, accepting only GUID-parseable values:

- `sub` -> `ClaimTypes.NameIdentifier` -> `sid` -> `internal_user_id`

Notes:

- `internal_user_id` is a BFF-enriched local-user claim added after external identity resolution. It is the
  **last** link in the chain, not a separate one: the provider claims come first because for platform-managed
  accounts the provider subject *is* the local user id, which keeps a single identifier authoritative.
- Resolve provider-linked accounts with `identityQuery.ResolveCurrentUserIdAsync(principal, ct)`, injecting
  `IQueryHandler<ResolveCurrentUserIdByIdentityRequest, Guid?>`. A reconstructed provider identity takes
  precedence over GUID/internal-user claims. An unlinked account returns `null` without email fallback;
  this remains identity resolution, not a new PDP capability.
- Purpose-bound schemes (API key, setup secret, managed control plane, ATProto session, privacy-erasure receipt)
  validate their own claims at the authentication boundary and deliberately do **not** route through this chain.
- A few BFF-only helpers stop at `sub` -> `ClaimTypes.NameIdentifier` where the server-authenticated session is
  already authoritative.

## Client-Side Authorization Scope

Blazor client checks are UX-only:

- route/menu/button visibility,
- reduced unauthorized UI paths.

They are not security enforcement. Security enforcement remains server-side through API and operation authorization.

## Blazor Auth-State Serialization Boundary

`Explore.Blazor` serializes only display-safe identity hints into the browser authentication state:

- allowed: display/name hints such as `name`, `preferred_username`, `given_name`, and `family_name`,
- excluded: `sub`, `sid`, `ClaimTypes.NameIdentifier`, `internal_user_id`, tenant identifiers, roles, permissions, admin claims, email, tokens, and any action-authority claims.

Browser-visible authorization, tenancy, feature access, and action affordances must come from BFF/API/HAL/status endpoints, not from serialized claims. Server-side claims may still enrich the BFF principal for API calls, token forwarding, setup flows, and server-only authorization decisions.

## Admin Claims Enrichment

`BffAdminClaimsTransformation`:

- calls API endpoint `api/User/admin-authority`,
- adds admin claims to the server-side BFF principal for server decisions and downstream API context,
- resolves and adds `internal_user_id` by matching external identity (`provider + provider subject`) to local user records,
- caches positive results for 5 minutes and negative results for 30 seconds.

These admin and internal-user claims are intentionally not serialized as browser authority. Blazor UI affordances must use BFF status endpoints, API/HAL `_links`, or other server-confirmed contracts.

Post-onboarding provider management safety:

- `GET /api/instance/settings/auth-provider` and authoritative `PATCH /api/instance/settings/auth-provider` accept either active setup-secret authority or authenticated instance-admin authority.
- Authentication update flow denies requests that would disable all providers linked to the current admin account (self-lockout prevention).
- `GET /api/instance/settings/authz-provider` and authoritative `PATCH /api/instance/settings/authz-provider` accept either active setup-secret authority or authenticated instance-admin authority. The PATCH route stores the selected runtime authorization provider.
- Setup-secret GET requests use an IP-and-normalized-route fixed window, which defaults to 5 requests per 60 seconds, so repeated status or journey reads cannot exhaust another authoritative setup read. Setup mutations retain the shared IP-keyed `setup:{ip}` window. Authenticated endpoints that require both normal authorization and `SetupSecretRequired` (`PATCH /api/instanceonboarding/profile` and `POST /api/instanceonboarding/complete`) use the separate IP-keyed `setup-authenticated:{ip}` window with the same configured limit, so anonymous setup traffic cannot exhaust the instance-claim budget. Provider operations declare typed `429 ProblemDetails`. The named `SetupSecret` policy and the setup-secret branch of `Write` use `NoLimiter`, so they don't create duplicate quota state. Bearer-authenticated GET requests without a setup-secret header do not enter either setup bucket, while bearer PATCH requests without setup-secret authority remain separate under the per-user `Write` policy. Setup-secret authority fails closed when setup mode is inactive.
- Authorization update flow permits exactly one active provider: local RBAC or Cerbos. Cerbos endpoint changes are verified before the setting is applied.
- If Cerbos is selected and unavailable, authorized requests fail closed. Recovery is an explicit operator action: switch the authorization provider setting back to local RBAC; the runtime does not silently fail over.

If enrichment fails, authentication still continues and server-side authorization remains authoritative.

## Security Headers (API)

`SecurityHeadersMiddleware` adds defensive headers to every response:

| Header | Value |
|---|---|
| `X-Content-Type-Options` | `nosniff` |
| `X-Frame-Options` | `DENY` |
| `Referrer-Policy` | `strict-origin-when-cross-origin` |
| `Permissions-Policy` | `camera=(), microphone=(), geolocation=(), payment=()` |
| `Content-Security-Policy` | `default-src 'none'; frame-ancestors 'none'` |

Non-GET responses additionally receive `Cache-Control: no-store` and `Pragma: no-cache` to prevent caching of mutation responses.

## CORS Policies

Five CORS policies are configured in `Program.cs`:

| Policy | Origins | Methods | Credentials | Use Case |
|---|---|---|---|---|
| `InternalAppPolicy` | Configurable | All | Yes | Internal app communication (BFF ↔ API) |
| `ExternalAppPolicy` | Configurable | Specific set | No | External API consumers |
| `InternalWebsitePolicy` | Configurable `Cors:AllowedOrigins` with default fallback | All | Yes | Internal website |
| `ExternalWebsitePolicy` | Configurable | `GET`, `OPTIONS` only | No | External read-only |
| `DevPolicy` | All origins | All | No | Development only |

## External API Keys

Non-interactive callers (direct API consumers, integrations, automation) authenticate with long-lived `X-API-Key` credentials instead of JWT bearer tokens. The security model is designed so credential material and principal authority are strictly separated.

### Credential / Principal Separation

- **Credential material** is a `{keyId}.{secret}` pair. The `keyId` is a stable, indexable identifier; the `secret` is a high-entropy random value that is *never* stored in plaintext.
- **Principal authority** is derived from the key row (`OwnerType`, `OwnerId`, `TenantId`, `Scopes`), **not** from the credential itself. Rotating a secret does not change authority. Revoking or reissuing a key does not change the owner identity.
- The credential is a lookup-and-verify token. The principal is reconstructed from the stored row on every request.

### Hashing

- Secrets are stored as SHA256 hashes in `ExternalApiKey.SecretHash`. The full plaintext is never persisted.
- Verification recomputes the SHA256 hash and uses `CryptographicOperations.FixedTimeEquals` to reduce timing-oracle risk.
- The raw `{keyId}.{secret}` value is returned once at creation time; losing it requires revoking and issuing a replacement key.

### Revocation And Replacement

- Current API surfaces support creating keys, updating key policy, and revoking keys. The lookup table contains a `PendingRotation` status for future overlap workflows, but the inspected API surface does not expose a dedicated rotate endpoint.
- Secret values are returned **once only**, at creation time, in the HTTP response body. The secret is then discarded server-side and cannot be re-derived.
- Clients that lose a secret must revoke the old key and issue a replacement — the platform cannot recover it.

### Raw Key Logging Prohibited

- The `X-API-Key` header value must never appear in logs, traces, or metrics.
- `ILogger` calls inside `ApiKeyAuthenticationHandler` log only `keyId` and outcome — the secret segment is discarded after parsing.
- Business metrics (`explore.external_api_keys.authentication_attempts`) tag `tenant_id`, `owner_type`, and `outcome`, but never the credential.
- Correlation IDs and request logs redact the `Authorization`/`X-API-Key` headers before emission.

### Bounded Issuance Commit And Recovery Authority

Canonical PostgreSQL migration enrolls the configured `InstanceKeyIssuance`
login in `event_instance_key_issuance_executor` with `INHERIT TRUE, SET FALSE,
ADMIN FALSE`, alongside the source contract's read/write/report enrollment.
The migrator binds only the declared username for this grant; application
credential pairs remain isolated. A fresh-cluster regression opens all four
production factories without relying on fixture-only membership grants.
`RuntimeSecretEnvironment` forwards the issuance username in flat or canonical
form for Environment enrollment, including Migration, while preserving canonical
precedence and masking. It does not forward that purpose's password to Migration
or BFF; Infisical consumers retain their own selected-authority acquisition.

The native creation handler derives the platform actor through
`IAdminContext.ResolveUserIdAsync`; an authenticated but unbound identity fails
`401`. Neither actor nor current tenant is chosen by the DTO. Before issuance
work, `RequireCleanWriteScope` rejects pending tracked writes, an existing
EF transaction, and an ambient `System.Transactions` transaction. It requires the exact tenant filter scope without bypass for
tenant-bound issuance. This ownership boundary lets the handler control its
commit rather than join an unrelated caller's write set.

Both creation and receipt recovery enter `IPrivacyIdentityFenceAuthority`
serialization, check retained-erasure fencing for the resolved user, and execute
under `IUnitOfWork.ExecuteSerializableAsync`. Local users are included; the
privacy boundary surrounds the outer commit, including a co-located authority
transaction. The receipt and hash-only credential are saved atomically.
`ExternalApiKeyIssuanceAuthority` fences the actual persisted rows and rechecks
them with fresh `AsNoTracking` reads, rather than accepting tracked state or
stale admin claims:

- Provider-bound principals additionally require the exact authenticated
  provider account's `UserExternalLogin` binding to remain attached to the
  resolved platform user. The binding row is fenced and freshly rechecked
  inside the issuance transaction; a removed or reassigned binding cannot
  reuse an earlier resolution for creation or receipt recovery.
- All cases require an existing, nondeleted user. Tenant-linked cases fence
  the tenant and its lookup status and require `TenantStatus.IsActiveState`.
- User-owned tenant keys require the same user and an active, nondeleted
  `TenantUser`. This fail-closed rule also applies to recovery.
- Tenant-owned keys additionally require an unrevoked tenant-admin grant with
  matching tenant membership and tenant-scoped role.
- Organization/group cases fence the owner, nondeleted and unsuspended placement, nondeleted
  member, role, role-permission mapping, and permission. They require positive
  persisted `organization:manage` or `group:manage` authority through the
  corresponding `PermissionCodes` constant, with active permission and matching
  role scope. Empty permission mappings never grant management.
- Global InstanceAdmin keys require owner equal to the platform actor, NULL
  tenant, and a persisted platform-scoped `platform.admin` assignment and role.
- Recovery additionally fences the matching key and its status row, requires
  usable status and nonexpired material, and checks exact tenant/owner binding.

The [receipt fingerprint](DOMAIN.md#external-api-key-issuance-receipts) separates
operation identity from normalized policy digest. Authority is reacquired
before comparing that digest or disclosing metadata. Revoked owner authority
returns `403` without recovery metadata; changed normalized input returns
`409`; a removed, revoked, expired, or otherwise unusable key returns `404`.
Authorized same-policy recovery returns `"PreviouslyIssued"` and null `apiKey`,
without fresh entropy or another credential.

Aggregate ID, receipt ID, and creation time are chosen once per invocation.
Key identifier and secret generation are lazy-once, so transaction retries
reuse them. A commit exception is not evidence of rollback: the handler
re-enters privacy and persisted owner authority, then checks a fresh persisted
receipt. A verified receipt permits metadata-only recovery; absent evidence
rethrows the original error, and failed verification propagates an error.

Caller cancellation is not converted into an acknowledged success. Cancellation
before the provider commits leaves neither issuance row; cancellation after a
real commit leaves the receipt/key pair available for a later authorized,
metadata-only retry. Tests cancel the caller token at the actual provider
committing/committed events instead of relying on timing delays.

The API publishes `ExternalApiKeyIssuanceDto` only for acknowledged success,
with required identity/disclosure fields and exactly two non-null enum values.
Native failure has no `Issue`; HTTP failure remains ProblemDetails. The
generated SDK and browser must deploy with the API contract. Rollback must
retain receipts and response-storage suppression; reverting to generic raw
credential replay is not a safe rollback.

The creation action suppresses generic idempotency response capture and keeps
no-store. Its issuance event omits owner IDs, key IDs, and raw material; existing
bounded creation metric tags remain. Browser creation failures log only safe
status/category information, never response bodies or exception text, and show
generic retry guidance. `CreateApiKeyDialog` retains a frozen canonical DTO and
one operation key per intent, distinguishes disclosure from metadata recovery,
and refreshes its parent on Done. Replacement uses the existing list's HAL-gated
revoke action and a deliberate new intent, not an automatic retry with a new key.
See the [operator guide](../public/documentation/readme/security-and-identity/authentication.md#api-key-issuance-and-lost-response-recovery).

This describes only the bounded key issuance remediation. Final provider and
migration proof is pending, and the other 25 remediation phases remain launch
blockers; these invariants do not establish broad release security readiness.

### Tenant Isolation

- API key rows are tenant-scoped (`TenantId` FK) except for `InstanceAdmin` keys, whose credential row is nullable because it belongs to the platform operator rather than one tenant. Every non-auth query applies the `Tenant` query filter.
- API-key auth lookup uses `GetByKeyIdForAuthentication` with its narrow tenant-filter bypass. Issuance receipt/key recovery also uses the explicit platform-management bypass reason, always with exact tenant and operation/key predicates; tenant-bound entry and commit authority reject an already-bypassed tenant scope.
- `ApiTenantPostAuthenticationMiddleware` enforces that the API-key `TenantId` matches the resolved request tenant. Mismatches return `404 Not Found` (not `401` — to avoid leaking tenant existence).
- `InstanceAdmin` API keys do not implicitly make tenant-scoped API/MCP execution tenantless. If the request carries an explicit tenant hint, post-auth middleware binds that tenant for the request. If a tenant-scoped API or MCP request has no resolved tenant, it fails closed with `404` and `code=tenant_required`. Only explicit host-administration API routes may continue without tenant context.
- Tenant user authority is rooted in `TenantUserRoleGrant`, which must reference a matching `(TenantId, TenantUserId)` pair and a tenant-scoped role. Effective tenant-admin checks also require the linked `TenantUser` to be active and not soft-deleted.
- Organization membership reads are administrative, identity-bearing resources. `OrganizationMemberDto` includes tenant, organization, user, email/name, role, and position data; list/detail routes therefore require authenticated `islamuevent_organization_member:view` authorization and are denied to regular authenticated users. Do not reuse this DTO for public organization profile display; add a separate safe public projection if product requirements later need anonymous member/profile data.
- Footer management writes are tenant-administration actions. The API must resolve the current user and current tenant before dispatch, then footer link-group/link/reorder/settings commands authorize as `ResourceKinds.Tenant` with `AuthorizationActions.Update` and tenant attributes. A missing actor fails as authentication required; a signed-in user without tenant-admin or instance-admin authority receives `403 Forbidden`.

### Scope Model

- Each key holds an explicit `Scopes` set (e.g., `events:read`, `admin:tenant`, `admin:instance`).
- Scopes are bounded by the owner type (`ExternalApiKeyScopeCeiling`): a `User`-owned key cannot hold `admin:tenant`, a `Tenant`-owned key cannot hold `admin:instance`. Attempts to create or update a key with out-of-ceiling scopes are rejected at validator level.
- Authorization evaluators apply scope gates before any owner-authority check (see `MachineScopeMapping.ScopesPermit`). A key with `events:read` alone cannot perform mutations regardless of owner authority.
- MCP scopes are deliberately narrow: `mcp:read` permits generic MCP read discovery, while private event-management MCP reads also require the existing event read scope gate (`events:read`, `events:write`, or tenant/admin equivalent accepted by `MachineScopeMapping`). `mcp:propose` is required for MCP proposal tools/prompts and permits proposal creation without granting event write, event confirmation, or arbitrary user-write authority. SDK authorization filters hide event-management reads from API keys that only have `mcp:read`, hide proposal tools from API keys that lack `mcp:propose`, and operation authorization still fail-closes the call path.

### Machine Principal

- `IMachinePrincipalAccessor` exposes the parsed `ApiKeyPrincipalContext` to both authorization providers for a uniform decision path.
- Cerbos principals synthesize `isInstanceAdmin`/`tenantMemberships`/`orgMemberships` from owner type; the local `FallbackAuthorizationService` applies symmetric logic so both backends emit identical decisions for identical calls.
- A machine principal never receives admin-enrichment claims (`is_system_admin`, `is_tenant_admin`, etc.) — those are reserved for interactive user flows. All authority derives from owner type + scopes.

## HATEOAS Authorization

The HATEOAS link generation system is authorization-aware:

1. **`HateoasAuthorizationEvaluator`** performs batch permission checks for all links in a response.
2. Static checks (authentication, role requirements, condition lambdas) run first.
3. Remaining links with `PermissionResourceKind` are batched into a single `IsAllowedBatchAsync()` call. Link identity includes resource kind, resource id, action, optional scope, and normalized attributes.
4. On batch authorization failure, all permission-bound links are **denied** (fail-closed).
5. Admin/sync controllers that manually build HAL responses run definitions through the same evaluator before materializing links.
6. Clients never see links they cannot execute and must not recreate action gates from local roles or claims.

Event moderation links follow the same rule. The active moderation affordances are `moderate-light`, `moderate-heavy`, and eligible `unmoderate`; clients must render them only from HAL `_links`, never from local admin-role checks. Instance and tenant administrators can receive moderation links without receiving event edit/update/delete links. Heavy redaction is irreversible, redacts event-owned text, detaches event images, deletes provider-backed objects through the storage abstraction, and sends generic attendee notifications without event identity. Unmoderation is limited to the latest reversible light-moderation record.

Moderated events remain hidden from public discovery and exact public event URLs. Authorized management detail, actor-profile management lists, and moderation-history reads use the event `view-management` action. The moderation-history API and moderation telemetry are safe metadata surfaces only: they must not include original titles, descriptions, slugs, URLs, image identifiers, object keys, storage paths, bucket names, provider endpoints, raw provider errors, or arbitrary moderator free text.

### Reporting Intake Governance

Tenant reporting-intake reads expose an effective policy, including source,
instance-lock state, publication-safety state, and HAL relations. Browser
clients must require the server-authored `edit` relation before offering a
mutation. They must not reproduce authorization from roles or claims and must
not calculate whether publication policy makes disablement safe.

The update command re-evaluates instance locks and publication safety on the
server. This closes the time-of-check/time-of-use gap between rendering an
editable control and submitting a change. The administration UI reloads the
effective policy after both successful and rejected updates, maps 401 to a
reauthentication instruction, maps 403 to an access-denied message, and never
renders downstream response bodies.

Disabling reporting intake does not disable external provider routing, delete
existing reports, or suppress independent correction, legal, or copyright
contact channels. Product copy must preserve that distinction without making
legal or religious guarantees.

Related authorization references:

- [AUTHORIZATION.md](AUTHORIZATION.md) — provider model, resource checks, and fallback behavior.
- [AUTHORIZATION_PATTERNS.md](AUTHORIZATION_PATTERNS.md) — handler/request authoring patterns.
- [API.md](API.md) — API authentication, API-key routing, and error contracts.
- [BLAZOR.md](BLAZOR.md) — BFF proxy/token/setup-secret boundaries.

## Row-Level Security (RLS) — Tenant Leases

PostgreSQL uses model-derived forced RLS alongside EF named tenant/soft-delete
filters and tenant-qualified foreign keys. RLS constrains database row access;
it does not replace application authorization or make a privileged database
login safe.

`ExploreDatabaseMigrator` retains separate Migrator authority for migrations,
provider adjustments, policy installation, backfill and seeding. Canonical EF
migration metadata stays separate from target-namespace execution metadata.
`PostgresTenantRowLevelSecurityModel` installs direct-tenant, parent-derived
and nullable-shared policies. Missing tenant identity exposes no private
tenant rows while preserving the model's explicitly shared lookup rows.

Runtime registration always installs `PostgresTenantSessionInterceptor`.
`ExploreDbContext` freezes its tenant identity for each lease; connection open
binds `app.current_tenant_id`, and subsequent commands reject a changed
identity before SQL. Returning a pooled context clears request identity and
bypass state. `PostgresTenantRuntimeReadiness` performs catalog-only admission:
it rejects superuser/BYPASSRLS and elevatable roles, table ownership, dangerous
table-wide privileges, missing FORCE RLS, divergent policy stamps and extra
applicable permissive policies. Admission never creates or repairs policies.
The v2 policy stamp hashes stored expression trees rather than search-path
dependent deparsed SQL.

Global work acquires an independent pool from explicitly selected Global
credentials, normally with a sealed absent-tenant lease. Exact tenant work
uses `ITenantExploreDbContextFactory` with ordinary Runtime credentials.
Purpose factories acquire their required identity before exposing a context;
they never promote or retarget an existing request lease. Preliminary API
tenant-routing reads finish in a disposed independent service scope before
binding the request tenant.

Moderation owners share `PostgresTenantSessionProbe` for the provider session
read, passing the original EF transaction explicitly. It grants no authority:
each caller retains its own frozen tenant, lease, provenance and completion
checks. Absent tenant identity is accepted only by owners already admitting an
instance scope. `PostgresTenantSessionInterceptor` remains responsible for
connection binding, readiness and command identity checks.

Migration-owned `SECURITY DEFINER` functions use fixed search paths and
separate NOLOGIN owners, migration installers and execution groups. PUBLIC
execution is revoked. API-key/scanner authentication exposes exact credential
lookups, membership exposes one user's complete tenant graph, and
administrative authority exposes primitive scope IDs for an exact user.
Queue admission/discovery, snapshot maintenance, disclosure fanout, PDS
settlement and ATProto materialization each retain their own bounded
predicates, transactions and fences. Granting an execution group does not
grant arbitrary private-table reads or owner membership. External provider-account
binding lookup instead uses EF and fixed read-only Global column grants; it has
no stored routine. Existing deployments containing its obsolete routine or roles
are rejected and require an explicitly provisioned fresh isolated development
PostgreSQL instance/cluster without the obsolete capability roles. A new database
inside a cluster retaining those roles is insufficient because roles are cluster-wide.
The application never automatically removes those objects or deletes data.

Canonical migration explicitly enrolls the configured Global login in the
generic outbox, notification outbox and notification fanout admission groups.
Membership inherits execution rights without role switching or membership
administration. Runtime does not receive these Global groups. Fresh-cluster
qualification invokes the production admission services after canonical
migration; shared-fixture-only memberships cannot establish that proof.
The queue-drain and location-privacy-review aggregate health groups are also
explicitly enrolled to the configured Global login. Those memberships expose
the existing aggregate functions, without private-table reads or role switching.

Effect readiness uses independent Global aggregate observers rather than the
tenant mutation repositories. PostgreSQL grants exactly status/retry/lease
columns for incoming webhook effects and status/failure-code/creation-time
columns for fair-return effects. EF computes the aggregates; no new routine owns
the workflow. Paired SELECT policies require the original Global login with an
empty tenant session, while forced tenant RLS and its fingerprint remain intact.
The complete Global application catalogue includes both relations and their
exact non-grantable column ACLs. Added table rights, inherited authority, changed
policies or a tenant-bound session reject readiness instead of returning zero.

Authorization-provider observation uses `IInstanceSystemSettingsReader`, which
owns an independent Global context and the existing ordinary-settings read
primitive. It returns only requested detached stored rows; it does not merge
hierarchy defaults, acquire mutation custody or promote the caller's Runtime
connection. Original connection and native readiness checks surround observation.
Prepared provider mutations continue to read their original captured
`ProviderConfigurationState`. No new database grant or routine is required.
The selected provider compiler still verifies the proposed endpoint and rechecks
it before completion. `ICerbosEndpointHealthProbe` owns that external gRPC
exchange, retaining the existing channel/TLS options, five-second deadline and
cancellation handling. Tests replace only this transport input on the original
scoped owner; they do not bypass compilation, native custody or rechecks.

RabbitMQ pointer publication uses its own `IEmailDispatchPointerPublicationStore`.
An independent Global owner projects pointer identifiers and reads only the
pause, eligibility, ordering and retry facts needed to select a batch. Its only
writes are the four RabbitMQ producer markers and `UpdatedAt`; SMTP status,
leases, delivery attempts and message content remain excluded. Markers retain
the exact candidate tenant/outbox and Pending/RetryScheduled predicates.
The retention manifest accepts this fixed permission union only when the complete
publication manifest is valid. Installation and the closed Global catalogue
attest both purposes together, including their exact policies and ACLs.
The existing Global credential retains its cumulative admission authority;
purpose separation does not introduce a separate credential-compromise boundary.
Confirmation precedes marker persistence, so uncertain marker completion can
produce another pointer, while SMTP admission continues to own processing claims.

Jetstream readiness observes stored deployment mode through
`IInstanceSystemSettingsReader`. Active tenant identifiers come from the
independent Global federation reader, which projects IDs through the existing
tenant/status grants and retains read admission before and after the query.
The ordinary background Runtime context acquires neither read authority nor
mutation custody. Dedicated capability and override rows still determine
enablement, with inactive tenants excluded and instance locks preserved.

Ordinary-settings attestation reuses its generated guard and body-hash SQL text
within the same immutable EF model, exact SQL renderer, schema and declared login
enrollment. Weak model/renderer ownership and synchronous construction retain
neither a context nor a connection. Current tenant selection stays in the
per-call wrapper. Every call still executes the complete live catalogue, grant,
role and routine-body checks; no authorization or readiness outcome is cached.

Operators provision the selected Runtime, Migrator and Global logins and only
the capability groups required by each consumer; see [SECRETS.md](SECRETS.md)
and the [public database configuration guide](../public/documentation/readme/configuration-and-operations/environment-variables.md).
Missing privileges or stale policies reject admission rather than falling
back to another credential source. These are PostgreSQL guarantees; other
providers retain EF filters and their native relational constraints.

### Application-owned domain discovery and report health reads

`ManagedTenantDomainQuery` and `EventReportOperationsRepository` use EF queries
through the independently selected Global pool. Migration-owned capability
groups `event_managed_domain_global` and `event_report_operations_global`
receive fixed column reads; neither receives writes, owner membership or an
ability to change tenant identity. Domain discovery's SELECT policy exposes
only `domains.tenant_subdomain` and `domains.tenant_custom_domain`. Report health
reads expose link status/time/parent coordinates and parent deletion metadata,
excluding report content. EF retains the parent soft-delete filter and the
strictly-before timestamp predicate. These grants intentionally permit the
selected application purpose to read that metadata across tenants; compromise
of its Global credential has the same bounded read access.

The installers retire `managed_tenant_domain_find` and
`event_report_operations_count`, revoke their former owner's table rights and
remove its migration-role membership. Runtime readiness recognizes only the
matching stamped SELECT policies for the enrolled Global login. Ordinary
Runtime sessions retain tenant RLS; missing capabilities remain denied.
Quiesce these consumers, apply the migrator's storage contract, then restart
the matching application. Runtime never repairs grants or policies.

## Ticketing Recovery Trust Boundary

Ticketing recovery is deployment/operator authority, never request-body,
tenant-header, browser, scheduler, or restored-row authority. The accepted
manifest is tenant-qualified and binds release/schema, checkpoint/object
cutoff, retained key version, authority/provider/idempotency floors, worker
fence, and bearer generations. A digest identifies exact replay; the HMAC key
remains in Infisical or environment under
`ticketing.recovery_manifest_hmac_key`.

Recovery starts `RecoveryOnly`. Validation cannot open writes. Pre-restore
recovery capabilities are cancelled, active admission credentials are revoked,
and digest-free reissue intents commit in the same serializable local
transaction before worker/sales reopening. In-flight provider work becomes
`Unknown`; stale fences cannot resolve it. Operators must supply authoritative
provider evidence before retry or dead-letter. Provider I/O never occurs inside
the recovery transaction.

Health is deliberately fixed-cardinality and PII-free. Operator actions require
the existing authenticated instance-administration boundary and are advertised
only by server HAL affordances when their state transition applies. HAL does
not authorize the mutation: server policy, exact tenant/operation identity,
state, and fence are revalidated. Direct SQL, blind replay, copied tenant
cursors, and synthetic key/fence/idempotency facts are unsupported.

## Configuration-manifest trust boundary

`ConfigurationManifest` is a startup-only instance administration input, not a
browser authority document. Only the configured owning host reads the bounded
regular file. The contract closes every object, resolves the current instance
from trusted server context, and applies the instance section before tenant
sections. A tenant entry cannot select another instance or write instance,
provider, topology, secret, PII, or sovereign-payment state.

`ValidateOnly` performs no writes. `Bootstrap` performs preflight before opening
one serializable transaction, acquires authoritative instance and tenant mutation
locks, writes configuration plus value-free outcome evidence, and commits
durable post-commit effects atomically. Existing tenant bootstrap results are
wholesale skips; the feature is intentionally not a continuous desired-state
reconciler. Failed validation, concurrency, persistence, or effect staging does
not authorize partial state.

Whole-instance export requires explicit instance/Control Plane authorization.
The API resolves the current instance, emits at most 4 MiB, and excludes
credentials, secret bindings, provider accounts, topology, personal data, and
sovereign payment operations. Browser actions exist only when the control-plane
overview emits the matching HAL relation; the authenticated BFF revalidates the
relation and invokes a fixed generated API operation without exposing bearer
tokens or following a browser-provided URL.

## Configuration-manifest payment authority

The paid-policy manifest extension is a Tier 0 financial boundary. It accepts
one strict `tenant.paid_event_policy` document containing only non-secret
tenant narrowing and an expected active instance-policy version. The validator
closes the JSON object, rejects tenant IDs and unknown members, constructs the
Domain policy, and proves it cannot broaden the instance ceiling before any
write.

CQRS and manifest mutations share `PaidEventPolicyMutationBoundary`.
Authenticated commands enter a serializable transaction and acquire authoritative
instance/tenant named locks. Manifest bootstrap acquires those same keys in its
outer transaction and calls the in-transaction path. A stale instance revision
or tenant-policy collision fails as a concurrency conflict; tenant, settings,
branding, policy, outbox, and audit state roll back together.

The API returns typed authority facts for the active instance revision,
inherited versus tenant-narrowed effective values, the manifest-compatible
field taxonomy, and the sovereign-locked taxonomy. These facts are
explanatory only. HAL `_links.edit` remains the sole browser action capability;
the Blazor client never derives edit permission from authority facts, roles,
claims, or local policy inspection.

Operator identity, official status/origin, provider profiles and credentials,
connected accounts, charge type, buyer acceptance/PII, sale control, provider
handoff, reconciliation, disputes, liability, negative balances, and refund
execution never enter the manifest payload. Export metadata names those
boundaries but omits their values. Logs and telemetry must not record supplied
manifest values, secrets, buyer data, or provider payloads.
