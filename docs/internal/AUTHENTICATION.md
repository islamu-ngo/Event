<!-- ABOUTME: Authoritative architecture for Local Identity, Keycloak, AT Protocol, BFF sessions, and switching. -->
<!-- ABOUTME: Defines JIT identity convergence, token isolation, persistence ownership, and recovery boundaries. -->

# Authentication

## Invariants

1. Exactly one primary authentication provider is active: Keycloak (`AuthenticationProviderKind.Keycloak = 1`), AT Protocol (`AuthenticationProviderKind.Atproto = 2`), or Local Identity (`AuthenticationProviderKind.Local = 4`).
2. Persisted provider state uses the normalized `authentication_providers` lookup and integer foreign keys. Provider-name strings exist only at HTTP, configuration, and protocol boundaries.
3. AT Protocol is either an independent linked-account capability or the sole primary authority. Primary AT Protocol forces its login axis on and disables other new-login providers.
4. The browser receives only an encrypted, HttpOnly BFF cookie. Raw access tokens remain in server-side authentication properties and circuit state.
5. Local and Keycloak JWTs use isolated bearer handlers. MultiAuth selects a bounded scheme from the unvalidated issuer, then that scheme performs full signature, issuer, audience, and lifetime validation.
6. Switching the primary provider changes only new-login admission. Existing sessions retain their originating validation and refresh scheme until normal expiry.
7. Administrator bootstrap and provider switching match the normalized `(provider_kind, provider_account_key)` identity. Ordinary email correlation additionally requires a verified address from an explicitly trusted exact issuer; neither email nor correlation trust grants administrator authority.
8. `UserExternalLogin` is instance-global identity authority. Tenant participation exists only through `TenantUser`; a provider binding never derives authorization from a tenant ID.
9. Public Local enrollment is closed. Eligible Local credentials can authenticate and validate their ordinary sessions independently of email-delivery configuration. An absent or unverified email never becomes a verified-contact claim through sign-in.

## AT Protocol OAuth Publication Transport

`AtprotoOAuthEndpointExtensions` owns the `/oauth/client-metadata.json` and
`/oauth/jwks.json` route paths and their transport checks. HTTP requests receive
404 without a redirect or publication document. The host excludes those exact
paths from generic HTTPS redirection and status-page re-execution so their
fail-closed response reaches the caller unchanged. Other browser routes retain
their normal HTTPS enforcement; operational listeners retain their own guard.

The existing HTTP rejection and HTTPS publication tests exercise this ordering.
Do not replace the exact route classification with a general `/oauth` exemption.

## Keycloak API Access Context

`AuthenticationExtensions.AddApiAuthentication` requires the configured
`Keycloak:Audience` (`islamu-event-api` when absent). This replaces the former
API-or-BFF audience list and the `aud`-or-`azp` fallback. The retired
`Keycloak:ValidAudiences` and `Authentication:ValidAudiences` keys no longer
control bearer admission. Operators must configure a resource audience, not
a login client ID.

The framework authenticates signature, issuer, resource audience and lifetime
before `OnTokenValidated` calls `KeycloakTokenContextPolicy`. The policy uses
the raw signed JSON payload so duplicate properties and arrays/numbers/nulls
cannot become trusted strings through claim projection. Both current
`JsonWebToken` and legacy `JwtSecurityToken` are accepted representations;
every other token representation fails closed.

`exp` must occur once as an integer Unix timestamp in seconds and match the
validated token's expiry. This comparison rejects out-of-range values even
when the JWT handler clamps the timestamp to its maximum date.

`aud` must appear once, as the exact resource string or a nonempty array of
distinct nonblank strings containing that resource. Payload `typ` must appear
once as the case-sensitive string `Bearer`. The JOSE header must be `JWT`,
but that header alone is insufficient: Keycloak ID tokens use it too, with
payload `typ=ID`. Missing, duplicated (even identical), conflicting, null,
numeric or array purpose claims fail.

`Keycloak:PermittedClients` is an optional process-owned exact client-ID
allowlist, separate from the resource audience. An absent or empty list
means no client restriction. A nonempty list requires exactly one nonblank
string `azp` in the list. Without a restriction, missing `azp` is allowed,
but duplicate, empty, null, numeric and array `azp` fail. Blank or duplicate
configuration entries fail registration; comparisons are ordinal and
case-sensitive. Add every deliberately authorized service client when
enabling the list. Client admission never supplies a missing resource
audience and never grants roles, tenant membership or administrator authority.

The pinned native-provider lane asserts actual Keycloak 26.1.2 metadata,
public RSA signing keys and access/ID token shape. The test realm's
`oidc-audience-mapper` adds `islamu-event-api` only to access tokens.
A deliberately unmapped client and an explicitly admitted service client
exercise the same production HTTP handler without replacing authentication.
Generated signing-authority tests isolate expired, future, wrong-key, issuer,
resource, client, header and payload-purpose failures; they are not native
Keycloak/MFA evidence.

Normal Keycloak access-token validation retains five minutes of clock skew.
Local bearer validation, Local current-session authority, zero-skew Local
credential replacement and ATProto bootstrap/session/transient contracts
remain separately owned. Dynamic issuer/JWKS refresh does not change this
deployment-owned resource/client/purpose policy. Configuration changes take
effect on process restart. Browser tokens remain server-owned by the BFF.

### Explicit ATProto transient targets

Authentication transient create/read contracts require `flowKind`: `Targeted`
(`1`) retains an exact nonempty tenant; `UnscopedVerification` (`2`) permits a
null tenant only for OAuth state. Health probes retain their separate purpose
with null tenant and null flow kind. Ordinary tenant-session consumption requires
`Targeted` and compares the kind in its final conditional delete.

The source-owned migration generator classifies existing tenant-bound OAuth and
handoff rows as `Targeted` before installing the new constraint. It never turns
health probes into authentication state. SQLite materializes the new column and
classifies rows before its deferred table rebuild copies them. Downgrade
preflights reject retained unscoped verification state before removing the
discriminator; operators must retain that evidence or allow expiry and supported
cleanup rather than inventing a tenant. Generated migrations remain unedited.

## Final Tenant Enrollment Admission

`POST /api/auth/account-continuation` resolves the exact verified Local or
Keycloak account independently of signup. It returns a closed result describing
a destination, missing membership, unlinked identity or unavailable authority.
An explicit target takes precedence over stored affinity. API keys, machine
identities and identity assertions in request bodies cannot substitute for the
validated provider principal. This endpoint does not create accounts,
memberships or provider credentials.

`POST /api/auth/tenant-join` is the separate authenticated write for an already
linked Local or Keycloak account. Its target comes only from the explicit tenant
slug header or verified host authority. Native CQS selects a `Standard` Runtime
scope for that exact target before constructing the command handler, retaining
the original principal and credential lifetime. The command holds human,
discovery, ordered enrollment-policy and privacy/identity sources through the
physical settlement receipt. An active membership is returned unchanged even
when registration is closed; a retired membership is never revived. Only a
missing membership passes current enrollment policy and creates a relation to
the existing personal actor. No account, provider link, credential or affinity
is created or updated. Unknown settlement returns an unavailable response and
does not trigger mutation replay.

ATProto authentication transients now carry an explicit flow kind. Targeted
authentication requires its tenant; unscoped verification excludes a tenant;
health flows carry neither authentication kind nor tenant. This changes the
retained authentication contract. Generated migrations backfill existing
tenant-bound authentication rows as targeted and retain health rows unchanged.
Downgrade refuses unscoped rows before changing schema. The restricted
verification and subsequent browser continuation workflow remains under
implementation.

Ordinary new-account and new-membership allocation share
`TenantEnrollmentAdmissionOperation.IsOpenAsync`: the current tenant must permit
registration and account-required participation. Local enrollment evaluates this
decision within its selected writer callback. Targeted ATProto bootstrap
evaluates it before allocating a missing membership for an exact linked account.
Keycloak synchronization evaluates it before binding and allocating an ordinary
new account, requiring a nonempty target tenant.

Provider operations retain the ordered enrollment-setting groups before the
identity fence and through the recognition transaction's commit. Existing active
membership login and exact-account synchronization remain available when
registration closes. Configured administrator setup retains its independently
verified bootstrap path. Membership persistence binds existing principal
references in the committing context through
`TenantUserRepository.CreateForExistingAccountAsync`, so detached read results
cannot cause EF to insert the existing tenant again.

### Source-conditioned destination sessions

The BFF cookie store accepts a server-owned `BffSessionTransferSource` feature
only after the transfer producer has validated its original protected evidence.
It compares source binding and revision in C#, then atomically compares the
original protected Redis bytes, checks source/handoff/destination deadlines with
Redis time, and creates fresh destination custody. Ordinary cookie storage keeps
its separate fresh-login path. The transfer endpoints and persistence workflow
remain separate consumers of this storage primitive.

Source and destination require the same Redis authority, namespace and
data-protection partition. Session keys now use a shared authority hash tag to
keep the conditional source/destination write in one Redis Cluster slot. The
changed key/protection prefix invalidates prior server-side session handles on
upgrade; users sign in again. Independent authorities fail closed.

## Embedded Account Correlation

`IIdentityAccountResolver` is implemented by the embedded Application
`IdentityAccountResolver`. It first resolves the exact provider account key, then
applies the deterministic Domain `IdentityCorrelationPolicy`. An existing binding
wins even when its email changes or its issuer is removed from correlation trust.
Read-side current-user queries remain exact-binding-only and never adopt by email.

`IdentityCorrelation:TrustedIssuers` is a deployment-owned array, empty by default.
`IdentityCorrelationOptions` validates it at startup. Entries use the same
`OidcIssuerAuthority` normalization as provider account keys: normalized scheme,
host, default port and trailing slash, with case-sensitive paths and unchanged
subjects. Malformed, wildcard or duplicate normalized entries reject startup.
Trust applies to exact authorities, not provider kinds, hostname prefixes, realm
families, tenant settings or browser input. The environment catalogue owns indexed
`IDENTITYCORRELATION__TRUSTEDISSUERS__0` and subsequent numeric members, including
setup composition validation and generated documentation.

`PlatformIdentityPrincipalExtensions` constructs immutable
`IdentityAuthorityEvidence` from the authenticated principal. The sync command
carries this separately from `UserDto`; DTO email/verification values cannot
replace external authority evidence. Provider verification remains a factual
observation even when the issuer is not trusted for correlation. ATProto profile
claims cannot gain verified-email correlation authority.

For unbound OIDC identities, only trusted verified evidence may select one
canonical non-Local owner. Otherwise permitted first signup remains separate
from adoption, including absent or unverified email, but cannot bypass an
existing canonical address claim; ATProto's email-free
enrollment stays with its verified-DID bootstrap. Local native receipts and
explicit Local bindings retain their credential, subject and actor checks.
Local-owned accounts cannot be automatically adopted by an external issuer.
Canonical address lookup trims surrounding whitespace and lowercases evidence
before querying the normalized claim key, matching claim creation and the
transactional ownership recheck. This does not widen issuer trust.

The handler re-runs resolution inside its existing serializable mutation and
rejects changed/removed bindings or changed candidate ownership before profile,
Actor or binding writes. Ambiguity and binding conflicts return the bounded
recovery/support outcome without identifying another account. The shipped
recovery path is the original credential provider or operator support, not a
self-service merge or an unimplemented Link action.

Account resolution uses `GetLocalIdentityBindingAsync` to read the filtered
account and personal Actor without materializing either private profile. The
`LocalIdentityWriter` purpose does not receive birth-declaration, collection
receipt or birth-revision read access merely because a login needs its account.
The generic full-profile repository read is not the identity lookup contract.

For an existing account, synchronization obtains a tracked account-only entity
inside the original transaction and compares its concurrency stamp with the
second resolution. `SaveIdentityProfileAsync` accepts email and verification
observations separately; absent observations preserve the corresponding stored
values. The normal account save retains audit preparation and optimistic
concurrency. An email change then conditionally updates only the email mirror,
matching its observed old value and requiring exactly one affected row. Both
writes share the existing transaction, so a mirror failure rolls back the
account change. No incomplete `UserPii` is attached, and private birth data and
its revision remain under their existing owner. This changes neither correlation
trust nor database-purpose permissions.

An already-bound Local sign-in also checks moderation-recognition settlement
under the retained erasure-authority gate and the selected writer's original
Serializable transaction. The Local writer's closed storage inventory therefore
includes SELECT-only columns for `ModerationRecognitionPending` and
`ModerationRecognitionCaptureItem`. The existing guard validates persisted
pending state and recomputes the complete material receipt; reading only a
status or child count would not establish settlement integrity. Receipt hashes,
capture digests and key-verification tags are within this explicit read
footprint; recognition key material is not resolved by this guard.

These entries grant no recognition INSERT, UPDATE or DELETE, no table-wide
SELECT, and no additional birth-data access. Runtime and Global are not promoted,
and replacement-enrollment matching does not acquire its broader graph through
this correction. The existing migrator-owned permission installer and exact
catalog attestation remain authoritative for storage enrollment: a partial or
obsolete profile fails closed rather than being repaired by a login request.
An absent or foreign primary transaction, weaker isolation, missing retained
gate, erased subject or unsettled material still rejects admission.

## Canonical Identity Email Ownership

`UserIdentityEmailClaim` owns an instance-global normalized address.
`UserIdentityEmailEvidence` records the binding that supports that claim.
Owner-qualified composite foreign keys prevent a proof from joining another
User's claim or external login. An exact binding may support one address;
independent bindings may support the same owner's address. Registry mutations
require the User/Actor/binding transaction, and removing the last proof removes
the claim rather than leaving an unsupported address eligible for correlation.

Editable `UserPii.Email` and its verification snapshot are contact/profile data,
not ownership authority. Correlation, mail recipient selection and guest-order
adoption consume supported canonical claims. A changed verified address already
owned by another User never moves the authenticated binding: synchronization
removes that binding's obsolete proof, retains independently supported proof,
and leaves the conflicting owner's claim intact. Validated native Local
receipts and configured-administrator completion write evidence with their
identity graph; provider kind alone never supplies verification.

Single-tenant completion binds immutable default-tenant creation data into the
original `TrustedSetupSettingsApply` capsule. `TrustedSetupSettingsWriter`
supplies a private executor only to that capsule's original continuation, on its
original Serializable context/transaction and current setup source. The executor
accepts no tenant, subject, entity or callback parameters: it prepares the two
authoritative documents through `TenantCreationService.Prepare`, then ensures
the bound subject's exact default membership and tenant-scoped administrator
grant. Existing documents and unrelated grants are not replaced. Calls are
ordered, single-use and closed when the continuation exits; commit revalidation
checks persisted membership/grant state independently of the disposed capsule.
Profile-only and multi-tenant capsules cannot invoke these effects.

The Global setup owner does not acquire an ambient tenant grant. Ordinary
repositories retain their matching-tenant guard, including during completion.
The writer rejects unrelated dirty tracked rows before its first setting write,
and private tenant steps reject pending changes before attaching their own rows,
so `SaveChangesAsync` cannot flush caller-staged effects under setup custody.

External enrollment enters `PrivacyIdentityFenceOperation` before resolution
and holds retained-authority serialization through application commit.
Co-located SQLite enlists both contexts in the same write transaction. Changes
committed before this gate are resolved from the current canonical owner;
writers cannot transfer ownership between its pre-read and graph mutation.
The retained old-subject fact prevents linking to an erased internal User UUID.
Ordinary erasure does not ban the reusable external identity: after binding and
claim disposal, otherwise admissible authentication may create a fresh account
without recovering old private data or authority. Enrollment does not require
fingerprint secrets. See [Privacy Erasure](PRIVACY_ERASURE.md).

ATProtocol bootstrap acquires the ordered visitor-setting lock group before
entering this enrollment gate, then performs bootstrap convergence inside the
retained-authority transaction. `RelationalSettingMutationLock` rejects acquiring
ordered groups after a caller-owned transaction has started. Keep the setting
leases outside both the identity fence and convergence; do not bypass the fence
or move the signup-capability recheck outside the convergence snapshot.

For configured Keycloak and AT Protocol administrators on SQLite, the trusted
settings writer keeps the original tenant, connection and Serializable enrollment
transaction. The authenticated principal must be the same object the controller
received. Keycloak uses its original signed lifetime. AT Protocol also requires
the single-use bridge assertion and independent DID verification.
Each authorized setting carries its key, source image and, for
provisioning policy keys, the original projection ID and revision. A changed
row advances the revision once. An unchanged row retains its revision. Before
commit the writer checks the stored images and the original credential's
deadline again. A mismatch rolls back the claim and enrollment together.
Ordinary tenant writes cannot use this setup path.

Interactive completion takes the human security source gate before discovery
enrollment and keeps both until the transaction settles. When a Local
credential receipt holds the security gate, completion checks that custody on
the selected database context and leaves release to the receipt. A configured
claim inside an existing enrollment checks all three original leases, including
the privacy identity fence.

On PostgreSQL, `ConfiguredSetupSelection` checks the verified account against
the pending selector before opening the dedicated, tenant-bound login.
`ConfiguredSetupScopeFactory` binds a fresh context and rechecks the original
request. The locked bootstrap row must still match the selected generation.
The same Serializable transaction owns enrollment, administrator assignment,
trusted settings, provisioning revisions and the AT Protocol session write.
The writer batches settings under a savepoint and verifies their stored
images. A failed session write or missing receipt aborts the transaction.
The server does not replay a prepared claim after a connection failure.
Inspect the bootstrap state before retrying an ambiguous commit.

## Editable Profile Ownership

Provider names initialize `UserPii.FirstName`, `UserPii.LastName` and the personal
Actor's display name only when synchronization creates that identity graph.
Subsequent synchronization retains all three editable values, including when a
new external binding is added to an existing eligible account. Names continue
to be edited through `UpdateUserCommandHandler`; Actor display editing retains
its existing authorized update path.

Credential verification and canonical identity-address proof reconciliation
still run on sign-in. They do not derive authority from a names update, and
recipient selection remains independent of the editable contact snapshot.
Historical order contact details and pinned consent evidence remain owned by
their registration records rather than the live profile.

## External OIDC Callback Identity

Both static and dynamically registered BFF OIDC schemes preserve protocol claim
names and use the registered provider authentication type. The issuer retained in
the cookie principal is the issuer from the validated ID token; UserInfo claim
actions must not delete it. Subject and issuer never come from a request header,
setup secret, session ID or platform user ID. Provider `email_verified` evidence
is preserved unchanged. Cookie serialization, circuit storage and forwarded
access-token bytes are not rewritten.

The shipped Keycloak realms explicitly attach Keycloak's built-in
`oidc-sub-mapper` to the BFF client, so Keycloak itself includes its account subject
in issued access tokens. This is independent of ID-token subject issuance.
Subjectless access tokens remain rejected by native API account synchronization;
there is no BFF subject synthesis or SID fallback. Existing imported realms need
the same provider mapper applied; replacing the export file does not update an
already imported realm. `KeycloakBootstrapService` checks this requirement even
when the client secret already matches. Its doctor and additive sync share the
same native-mapper check and repair missing or disabled access/ID-token inclusion
on the BFF client, preserving mapper IDs and unrelated configuration. The desired
realm contract includes this mapper. Repair does not rewrite existing bearer
tokens: a fresh provider sign-in is required. Setup authority never supplies an
account subject or bypasses native account synchronization.

## Keycloak Connection And Inspection Boundary

Runtime Keycloak authority, realm, BFF client ID and BFF client secret resolve
from the deployment's one selected secret authority. Application database
settings are not a fallback for the client secret, and an unavailable,
unauthorized, invalid or unconfigured binding keeps its distinct fail-closed
state. The BFF and API use the same effective tuple; conflicting BFF and API
client IDs are invalid.

Normal connection checks use public OIDC discovery and perform no administrative
write. Privileged inspection is a separate foreground request. It accepts only
the administrator username and password freshly submitted in that request;
environment, Infisical and User Secrets values for Keycloak administrator
credentials are never consulted. The request uses a bounded HttpClient with
redirects and cookies disabled, verified TLS, and explicit
Development/Testing-only loopback HTTP. The bundled Compose and Aspire
topologies additionally bind privileged REST traffic to their exact generated
Keycloak origin on the private orchestration network. That managed-local
exception is configured by the topology itself, is not inferred from
operator-supplied endpoints, and rejects every other plaintext host, port or
base path. Browser-facing local callback generation accepts HTTP only for an
exact loopback origin; non-loopback deployments require HTTPS.

Existing realms are outside broad reconciliation authority. Inspection may
recognize effective native, directly assigned or inherited subject and audience
mappers, but it does not change realm settings, roles, shared client scopes,
users, sessions, existing-client type/flow settings or client secrets.
`offline_access` is optional and is not a repair prerequisite. Legacy bootstrap,
realm-sync apply and client-secret rotation routes are removed without aliases.

The reviewed operation workflow can create only a realm or client that a fresh
Admin REST read proves absent. Realm creation writes the approved initial
defaults once. Confidential BFF creation receives the current deployment-owned
runtime secret server-side; bearer-only API creation omits `secret`. A name
race, ambiguous match, existing resource or incompatible shape is a conflict,
never an adoption or update. Mapper repair remains the only operation that may
update an existing Keycloak resource, and it binds the exact provider identity,
type, name, claim and reviewed semantic state.

Every remote send follows a durable local intent. A timeout, disconnect or 5xx
after send becomes `OutcomeUnknown`; later steps stop. Reconciliation reads only
the captured provider identity and never creates, adopts by name, retries or
rolls back. Proposal expiry blocks a new apply, while an already uncertain write
remains recoverable through fresh current-authority read-only reconciliation.

The setup and instance-administration surfaces share one
`KeycloakOperatorPanel`. It renders connection, inspection, planning, apply,
reconcile and cancel controls strictly from HAL links. Administrator
credentials are write-only foreground inputs cleared after every attempt;
Apply additionally requires review of the receipt steps and an explicit
confirmation phrase.

API, BFF and AppHost startup never call the Keycloak Admin API or import the
repository sample realm. Managed-local Keycloak starts with its persistent
database; absent realm/client creation occurs only through the setup-time
operator receipt workflow.

Provider users, credentials, MFA and realm roles are manual Keycloak
prerequisites. Event never creates a first provider user; setup binds platform
authority only after the operator establishes and authenticates that identity.

## Clean Architecture Flow

Local HTTP requests enter through `LocalAuthController` or the antiforgery-protected BFF endpoints. Controllers create immutable Local authentication commands and dispatch through native CQS handlers:

```text
Browser
  -> POST /bff/auth/local/login
  -> generated Explore API client
  -> POST /api/auth/local/login
  -> LocalLoginCommand
  -> ILocalIdentityAuthService
  -> ASP.NET Core Identity stores
  -> LocalJwtTokenGenerator
  -> SyncUserCommand
  -> HttpOnly BFF cookie
```

Application handlers manually instantiate FluentValidation validators, require Local Identity to be the active primary provider, and synchronize the platform `User` aggregate before returning a token. Synchronization failure withholds the token. The public registration API/BFF routes and their command, DTOs, validator and service method are removed without compatibility aliases.

`LocalIdentityAuthService` owns password hashing, normalized-email uniqueness, UUIDv7 credential identities, failed-access counters, dummy verification for unknown accounts, and lockout. The Domain `User` remains the platform profile/authorization aggregate; `LocalIdentityUser` remains a credential record. Repositories continue returning Domain entities, not authentication DTOs.

Local login consumes `identifier`, not the retired `email` request member.
Address-shaped identifiers use native email lookup; usernames without `@` use
native username lookup. Both resolve the same exact Local subject and existing
application binding. An absent credential email remains nullable in successful
authentication data and is omitted from JWT email claims, never replaced with
a synthetic address.

Local authentication decisions use closed `LocalAuthOutcome` and `LocalAuthFailure` enums. Failure
factories reject undefined values and cannot carry session authority; successful
results have no failure. Named factory construction identifies every field.
`FailureCode` is an explicit wire mapping, and the API selects HTTP descriptors
using the typed failure rather than string comparisons. Ordinary `ToString()`
formatting of the login request, response and issued-token record is value-free.
This does not sanitize JSON serialization or structured object destructuring:
never log credential objects or token-bearing responses through those paths.

## Local Token Contract

`LocalJwtTokenGenerator`:

* resolves `AUTHENTICATION_LOCAL_JWT_KEY` through `ISecretResolver`;
* requires a Base64-decoded HMAC-SHA256 key of at least 256 bits;
* uses fixed issuer and audience values shared with the isolated Local bearer handler;
* issues short-lived tokens with `sub`, `auth_provider=local`, `local_session_stamp`, `email_verified`, approved profile claims, and role claims;
* fails closed for missing, malformed, or undersized keys.

After valid password and lockout checks, ordinary access-token issuance requires explicit `LocalCredentialState.Ready` metadata. `LocalIdentityCredentialStateStore` reads the exact `Explore.LocalIdentity` / `CredentialState` user-token slot through an untracked query in the same selected Identity database that backs `UserManager`. Versioned metadata carries typed state and nonempty operation/application-user identifiers, never a password or security stamp. Missing, malformed, duplicate-property, unsupported-version/state, or Pending metadata fails closed; database failures return `authentication_failed`, and cancellation propagates. Existing tracked token rows cannot override a newer committed state. ChangeRequired can obtain only the restricted authority below, never an ordinary token.

State admission is bound to the security stamp captured immediately after password
verification. One untracked join reads current metadata and the native user stamp
together, then compares the stamp ordinally before returning either state. A login
that checked a temporary password cannot observe a concurrently replaced Ready
state and silently inherit ordinary authority. Reloading the newer stamp while
retaining the old password proof would defeat this check.

`LocalSessionAuthority` owns the nonempty Local subject, original password-checked
security stamp and claimed verification Boolean. `LocalJwtTokenSubject` requires
that authority; it has no unbound subject overload or duplicate verification fact.
Ready login and ordinary bearer admission share `ILocalIdentityAuthService`
validation. A fresh untracked token/user join must match the stamp and verification
fact, with a nonblank password hash, Ready metadata, a Create-or-Reset/Replaced
receipt and exact active application binding. Verification must match even when
delivery is disabled: a stale verified JWT must not restore revoked verification
through user synchronization, nor silently acquire a newer verification fact.

The isolated Local JWT handler requires HS256 and ordinary `JWT` type. After native
signature/issuer/audience/lifetime validation, `OnTokenValidated` parses authority
from one authenticated Local identity with unique authoritative claims and invokes the
fresh check before claims enrichment. Typed `Invalid` and `Unavailable` outcomes
both fail authentication with bounded HTTP 401; cancellation propagates. No legacy
stamp-less token is accepted. These are admission-time reads, not a distributed
snapshot or a lock over subsequent business mutations; handlers still enforce
their own transactional authorization invariants.

Ordinary Local login and bearer validation depend on current Ready credential
state, exact primary identity binding, security stamp and the stored verification
fact. They do not read `email.delivery_enabled` or resolve SMTP configuration.
Missing, enabled, disabled, malformed or unavailable delivery configuration
cannot change an otherwise eligible account's session eligibility. Cancellation
and failures reading credential authority retain their existing fail-closed
behavior.

An absent address is omitted from the JWT; an unverified address retains
`email_verified=false`. Login does not confirm the address or grant verified
email correlation, recovery or ownership authority. Local verification and
email-based recovery retain their delivery and verified-contact requirements.
Administrative enrollment remains separate from those lifecycle operations.
Keycloak and AT Protocol retain their own authentication and verification
authority.

### Local browser session authority

The native cookie validation callback invokes the host's existing session handler
before missing-token and unexpired-token early returns. `BffAdminClaimsTransformation`
validates Local provider metadata and the original server-held token, then uses the
private `AdminAuthority` client to call `GET /api/user`. The returned user ID must
match the trusted authoritative Local subject. The API remains the cryptographic and
current-credential authority; an external token for the same user is not a substitute.
This check precedes synchronization and cached administrator enrichment. Failure
rejects the cookie; request cancellation is checked before destructive cleanup.

`TokenCircuitHandler` captures the original cookie authority at opening and checks
the live principal before later inbound activities. It rechecks subject, session
and provider markers after the awaited API probe. An explicit completed-open flag
distinguishes Blazor's initialization activity from user activity: initialization
itself invokes `OnCircuitOpenedAsync`. Revocation publishes anonymous state through
the native authentication provider and prevents downstream dispatch. The existing
token service latches the scoped revocation and deletes only the original typed
subject/session partition, so a newer login for the same user remains usable.
Missing partition authority never triggers user-wide deletion. Stale handshake
state cannot repopulate a revoked scope. These are activity-time checks, not a
distributed transaction or immediate push invalidation of idle browser tabs.

Local login carries `SuppressIdempotencyResponseStorage` and `PrivateNoStore` metadata. Every request must evaluate current admission policy, even when a client repeats an `Idempotency-Key`; the generic middleware must neither persist a token-bearing response nor replay a prior success. Browser cache headers alone do not disable application-level idempotency storage.

## Shared BFF Browser Session Authority

Browser authentication uses the native ASP.NET Core cookie handler with a mandatory
`RedisBffTicketStore`. The browser carries a protected opaque session reference;
the shared authority stores the protected native authentication ticket, including
server-held provider tokens. `IBffSessionAuthority` is separate from the ordinary
availability cache and from external Data Protection key acquisition. Local,
Keycloak and AT Protocol browser sessions use this same boundary, including
Standalone deployments with SQLite.

The binding identifies one browser session and its authoritative owner. Store
creates a random handle with a bounded ticket lifetime; renewal compares the
protected revision and original immutable identity facts before replacing the
entry. A deleted or expired entry cannot be recreated through renewal, a retained
ticket, or a refresh completing after logout. Peers share the intended backend,
deployment namespace and admitted BFF Data Protection application partition.
Process names and active encryption-key changes do not create new session scopes.

Successful logout revokes that exact shared session before reporting success.
An unavailable authority fails closed; an ambiguous logout result must not be
reported as successful revocation. This does not revoke independently issued API
JWTs, change account security stamps, or sign out other browser sessions/devices.
Existing Local credential checks remain additional authority. A successful live
authority read admits that request or circuit activity; it does not cancel an
already admitted downstream operation or push invalidation into idle tabs.

The native cookie path propagates typed authority unavailability to a bounded
HTTP503 boundary around authentication instead of converting it to rejection or
reexecuting the general error route through the same failed authentication.
Transient failure does not issue a replacement/deletion cookie. Anonymous
requests without a session cookie remain available; an unexpired, unrevoked
original cookie can recover after the same backend returns. Missing/revoked
authority remains refusal, not an outage
or a reason to repopulate the entry.

Circuit and forwarding paths retain the original owner/handle binding, check its
live authority before forwarding, and prevent a pooled HTTP handler from capturing
one browser's session as another browser's state. Refresh preserves the binding
and revision and cannot restore a removed session. Session handles, revisions,
provider tokens and server-only binding claims stay out of public status/HAL
payloads and telemetry.

Old self-contained development cookies are rejected. Operators must provision
the selected shared backend before browser sign-in and require a new sign-in
after activation. There is no API or database schema migration. See
[session configuration](CONFIGURATION.md#shared-bff-session-authority-inputs),
[protected-purpose retention](SECRETS.md#protected-purpose-and-lifetime-inventory)
and the [operator guide](../public/documentation/readme/configuration-and-operations/authentication-providers.md#shared-browser-sessions-and-logout).

## Local Verification, Email Change And Password Recovery

Local login maps missing identifiers, incorrect passwords and locked accounts to
the same HTTP 401 ProblemDetails status, type, title, detail and
`code=invalid_credentials`. Trace/timestamp metadata remains request-specific.
The native result still distinguishes `AccountLocked` from `InvalidCredentials`;
Identity retains account-bound failed-attempt counters and lockout deadlines.
A correct password cannot bypass an active lockout or obtain an ordinary token
or replacement challenge. Missing and already-locked paths each verify the
per-service dummy hash with the configured native password hasher; unlocked
incorrect-password attempts perform native account password verification.
Cancellation is rechecked after password work. This is comparable adaptive hash
work, not a claim of exact timing indistinguishability or hardware calibration.

`DefaultAccountAuthorityLifecycleEmailService` resolves the exact persisted
`UserExternalLogin` owned by the target user. Provider kind and account key do not
come from email matching or a global notification default. The Keycloak adapter
checks the configured issuer before its native provider request; AT Protocol and
other external providers retain their own lifecycle operations. Local requests
use `ILocalIdentityLifecycleStore` and the global Local delivery adapter.

`LocalIdentityLifecycleOperation` belongs to the selected Identity store, separate
from the Create/Reset receipt used for Ready-session admission. Verification and
email-change operations expire after 30 minutes; password recovery expires after
15 minutes. Repeated intake reuses a live operation and its original deadline.
Fresh-operation and delivery budgets are keyed by native subject/purpose, not
public address-derived rate keys. The public request partition remains independent.
The ledger retains binding, pending address, generation, deadlines, delivery and
consumption/synchronization state; it never retains transport tokens or passwords.

Native ASP.NET Core Identity token providers bind the subject and security stamp.
The operation-specific purpose additionally binds the operation, generation,
personal actor, external login and destination. Token issuance is transient at
admitted handoff. The original operation deadline still bounds tokens issued late.
Consumption validates exact current Ready credentials and permits only the named
mutation once. Native password policy, unchanged-password rejection and stamp
rotation remain authoritative. No consume operation creates an account or issues
an ordinary JWT, browser cookie or first-use replacement challenge.

Global Local accounts do not acquire invented tenant membership for email.
The delivery processor captures instance transport and durable admission under
the shared global SMTP policy lease, releasing it before network I/O.
Uncertain admission is durable before the external send; unknown acceptance never
becomes an automatic resend. Pending work retains the original expiry, and
restoring SMTP does not revive expired operations. Ordinary recipient resolution
stays verified-only; a live verification operation is the separate authority for
its unverified destination.

`ExecuteSynchronizationAsync` coordinates the native user-row concurrency
boundary with the Application mirror transaction. The shared `SyncUser` mutation
path rechecks the exact Local binding without starting a nested transaction.
The Application commit precedes the Identity acknowledgement in external topology;
retry is idempotent, not a claim of distributed atomicity. Public retry requires
the original valid proof and deadline. Trusted worker reconciliation instead uses
the current consumed receipt and resulting stamp, including after token expiry,
without retaining or recreating the token. Cache eviction follows committed work.

The five Local lifecycle POST operations are private/no-store and exclude generic
idempotency response storage. Public current-address verification and recovery
requests return empty 202 responses without disclosing target eligibility.
Recovery read boundaries classify only provider-declared transient database
failures. The native `BeginAsync` owner also classifies expected concurrency,
provider write contention and its own lifecycle primary-key conflict, after
the existing bounded execution/retry path has finished. It replaces an eligible
pre-commit failure with `LocalIdentityIntakeException`, carrying only
`StoreUnavailable` or `Conflict`, without the target or original provider message.
The Local adapter returns a bounded `ProviderRequestFailed` status; anonymous
recovery intake hides this just as it hides an ineligible or missing target.
Cancellation, permanent constraints, unknown failures and programming/invariant
exceptions are not indiscriminately translated.

The native intake owner latches possible durable ownership immediately before
`CommitAsync`, or on finding an existing live operation. That latch survives
execution-strategy retries: a failed commit acknowledgement is never relabeled
as uncommitted intake. Once ownership is possible, exceptions propagate for
the existing operation/reconciliation path. An empty 202 response promises neither
commit nor delivery; a classified uncommitted failure has no new ledger row,
outbox entry or durable retry. Committed Local lifecycle operations remain in
the Identity ledger, not the tenant notification outbox. Their existing delivery
processor owns transport admission, bounded known-nonacceptance retries and
uncertain-acceptance fencing. Intake does not call SMTP or change the selected
login authority when provider/configuration/delivery capability is unavailable.

Proposed-address verification requires the original validated ordinary Local
session and cannot select another account. Consume returns 204 only for its
permitted operation and mirror synchronization; a fresh ordinary login is separate.
`POST /api/auth/local/password` requires current Local credentials and the current
password, independently of SMTP, and never uses the first-use replacement scheme.

Server-authored `verify-email`, `recover-password` and `change-password` links
drive browser affordances. The existing trusted public browser base URL owns the
`/auth/local-account-recovery` landing page. Complete pointer/token data travels
only in the fragment, is removed from history before BFF forwarding, and remains
memory-only. The BFF preserves antiforgery, private responses and cookie protection
for ordinary password change.

The primary catalog's generated `EmailOptionalSelfHostingIntegration` tail owns
Local lifecycle storage alongside the other application feature changes. The
independent external Identity catalog retains its `LocalIdentityLifecycle`
migration. Keep each complete generated catalog and its code together;
never hand-edit snapshots or treat rollback as token recovery. Native Local
credential erasure is a pre-existing unsupported path: Application erasure fences
and removes bindings, but does not delete native credential receipts. The new
restrictive ownership foreign key prevents orphan lifecycle rows; it does not
claim pending-address cleanup or native erasure completeness.

## First-Run Local Enrollment

`POST /api/InstanceOnboarding/complete-local` dispatches the Local onboarding
command through the existing controller. Native SetupSecret authentication,
incomplete setup, current Local-provider admission and native credential
validation precede enrollment. The request carries an operation ID, username,
temporary password, optional email/profile fields and the existing nonsecret
settings contract. It cannot select the subject, grant, provider or session
authority. Generic idempotency body/response storage is suppressed and responses
are private/no-store.
The wizard snapshots the site profile through the same normalization path for
Local and external-provider completion. Empty locale/timezone fields receive
the established `en`/`UTC` defaults; Local completion does not send the mutable
editing model directly or omit fields required by the server contract.

The core commits its selected-store receipt, application linkage, administrator
grants and bootstrap finality before activating ChangeRequired credentials.
For single-tenant PostgreSQL with Local Identity, the principal
owner locks the existing personal actor during the default membership insert.
Global has execute access to `human_principal_source_lock_bootstrap_actor`
and no direct actor update grant. The non-login owner checks the pending
setup ID, deployment mode, provider, initiator, subject, actor and login.
Interactive setup requires the setup ID as initiator. Configured Local setup
requires the subject as initiator. PostgreSQL requires an update privilege
for locking reads, so the owner has column-level update authority on the
setup ID. The routine takes shared locks on setup and login and an exclusive
row lock on the actor. It returns no profile. The original Serializable
transaction retains these locks through commit or rollback.

Migration installs the lock for the declared `IdentityDatabase:Topology`.
With colocated Identity it also checks and locks the pending credential row.
With external Identity only bootstrap uses the operation ID as the primary
external login ID. The application holds the selected external credential
lease and checks the original operation, initiator, stage, stamp and profile
through commit. PostgreSQL verifies the matching login, actor, subject and
pending setup in the primary database. The lease protects the other store.
This does not create a distributed transaction. No missing row or request
parameter switches topology. Provision fresh development databases with the
same topology for migration and the API, since old pending external receipts
with unrelated login IDs are invalid.

Completion returns only `BaseCommandResponse<Guid>`, not a password, challenge
or token. The browser uses the existing login, private replacement and fresh-login
sequence. Authenticated external-provider completion remains a separate action.

Onboarding status is private/no-store. Its nullable `pendingOperationId` is
disclosed only to active native setup authority, allowing a fresh client to
recover the exact interactive operation after a lost response. The `complete-local`
HAL relation uses the same setup/Local/incomplete conditions. A new browser must
reuse that discovered reference rather than reserve a competing operation.

## Administrative Credential Handover

`LocalIdentityAdministrationController` exposes the five instance-owned create,
reset, list, operation-status and reconciliation routes documented in the API
changelog. Application handlers resolve the current actor and read the persisted
platform-admin grant without the role-profile cache. Checks run at entry, before
mutation after awaited preparation, and before disclosing credentials or read
data. Tenant administration and setup-secret possession are not credential
administration authority. GET routing remains anonymous-capable by convention,
but the query handlers reject callers without current instance authority.

Creation accepts only an operation ID and email/profile intent; reset accepts a
new operation ID, expected predecessor/operation concurrency stamp and bounded
reason, with the target supplied by the route. Unknown request fields are rejected.
The server supplies the actor, generates the temporary password, and owns
verification provenance. `LocalCredentialIssueCommandResponse` uses controlled
factories over `BaseCommandResponse<Guid>`; only an issued, current ChangeRequired
result can contain plaintext. Replay and failure cannot carry that payload.

The creation handler composes native pending creation with the existing explicit
reconciliation command, then reads current operation status before handover.
Replay performs status reads only. All five routes are private/no-store; create,
reset and reconciliation suppress generic idempotency response storage. The native
operation ledger owns retry safety, so a cached HTTP success cannot bypass fresh
administrator authorization after grant revocation. If authority is lost
after a commit, the response contains no credential and the client-supplied
operation ID remains the recovery reference. These checks do not form a
distributed role-revocation lock across the application and Identity databases.

`LocalAccountsSection` retains unresolved operations in a component-local
`Dictionary<Guid, Guid?>` keyed by operation ID, with an optional reset target.
HTTP 403/409 after issuance does not prove rollback: only an authoritative result
for that exact operation resolves its pending entry. Cancelling a form or
checking another operation cannot discard an unrelated recovery reference.
Successful issuance, status and reconciliation refresh nonsecret account metadata
under the same cancellation and request-generation guards, retaining the current
page and any one-time handover. This also refreshes predecessor and concurrency
metadata before another reset; oldest-first ordering does not imply that a new
account appears on page one. A separate component-local freshness flag disables
reset rendering, form opening and submission while this metadata is stale.
A failed or cancelled refresh cannot make old predecessor metadata actionable;
only a successful authoritative refresh restores reset availability.

List reads are bounded to 100 items per page and batch current metadata, receipts
and exact bindings. Missing or malformed metadata remains visible without reset
eligibility. The native HAL export and generated client preserve nullable credential
state; unknown metadata must not become a default enum value in the UI.
Status reads expose durable nonsecret audit even when a profile is
missing; GET never activates credentials. Native HAL policies advertise create,
eligible reset and pending-create reconciliation using instance-scoped facts.
The control-plane overview discovers the collection; clients follow links rather
than reconstructing permissions or lifecycle eligibility.

`ILocalCredentialAdministration.CreatePendingAsync` stores the native Identity
password hash, typed Pending metadata and a durable operation receipt in one
selected-store transaction. The receipt fixes the Local subject/platform-user,
personal Actor and provider-login identifiers. Only the successful creation
response contains the temporary password; replay returns the receipt without
changing or returning the password. No plaintext credential is stored in the
operation ledger.

`ReconcileLocalCredentialOperationCommand` carries only the operation ID.
Its handler resolves the caller's current exact provider binding and checks the
uncached database platform-admin role, repeating authorization inside the
primary-store serializable transaction. `AdminContext.ResolveUserIdAsync` does
not cache provider-to-user mappings, including missing bindings that onboarding
may create later in the same scope. Administrator role results are also uncached;
only an individual authorization batch may reuse its immutable authority profile.
The handler creates or verifies the receipt's exact global User, personal Actor
and Local login through entity repositories, without matching email addresses
or granting tenant membership or administrator roles.

After the primary transaction commits and is disposed, the selected Identity
store independently checks the committed binding and current operation/token
ownership. Compare-and-swap updates move Pending to ChangeRequired and rotate
native security/concurrency stamps atomically, leaving the password hash intact.
A failed activation leaves a committed application graph and Pending credentials
that can be reconciled again. A completed activation replay does not rotate
stamps again. There is no distributed transaction across the two databases.

`ILocalCredentialAdministration.ResetAsync` is the trusted native reset seam.
Its nominal request identifies a new operation, the server-resolved initiating
administrator, exact Local subject, expected current operation/concurrency stamp,
and a trimmed audit reason limited to 1,000 characters. The administrative
handler independently authorizes that actor; the inner port is not a public
authorization boundary.

Human administrative handlers now enter `ILocalHumanCredentialAdministration`
with one privately issued original invocation. Each lifecycle stage reacquires
the original administrator, route and support sources inside the actual Local
physical transaction, then validates persisted sources and original credential/
support deadlines before settlement or disclosure. A caller-owned Application
transaction is not an Identity fence. Self-reset uses the actual writer's private
complete postimage, never an expected stamp supplied by the caller. Binding is a
closed physical-owner operation rather than a repository callback; it retains
exact graph replay and rejects partial/conflicting bindings.

The custody adapter now has co-located SQLite and PostgreSQL source paths;
PostgreSQL installation/acceptance remains unexecuted and external Identity/other providers
remain refused. This limit concerns the new human administrative path, not
bootstrap/worker or restricted replacement ownership. Twenty-six authentic
controls are authored but unrun; installation/runtime acceptance remains open.

### Account-creation PII writer manifests

Managed-tenant worker creation and the Local identity writer explicitly include
the mapped `_dateOfBirth`, `_birthDateCollectionReceiptId` and `_birthDateRevision`
fields in their `UserPii` INSERT inventories. Fresh account graphs leave those
fields null, null and zero; account creation does not collect a birth date.
The worker still has no PII SELECT or UPDATE permission. The Local writer retains
only its existing user-ID/name/email SELECT and name/email UPDATE columns, not
birth-date SELECT or UPDATE authority. Exact model-shape validation remains
fail-closed: an undeclared mapped field is not silently ignored.

Human managed-provider provisioning separately declares all seven mapped PII
properties for that same strict model check, while its operational `Columns`
inventory remains the original user-ID/name/email set. SQL row reads, inserts
and privilege attestation continue to use only those four operational columns;
the private fields remain database-defaulted and acquire no new SELECT, INSERT
or UPDATE grant from this correction.

This aligns the reviewed manifests with the existing merged model; it changes no
entity, schema or migration. Model-manifest, fresh-account and native permission
regressions were authored but not locally built or executed. Product compilation
does not establish provider permission or account-creation runtime acceptance.

The separate PostgreSQL DATA contract is now authored in
`PostgresLocalAdministrationContract`. Its reviewed inventory covers 90 scalars
across eight lifecycle/binding relations, including PII. Fixed execute-only
Runtime routines retain request, preimage and physical-attempt custody, compile
the complete expected transition, apply it once and compare the full persisted
postimage. The writer epoch protects absent rows, uniqueness and page ranges;
completion erases sensitive retained state but keeps a transaction/backend
tombstone. Deferred settlement checks only that completion seal.

Its complete mapped inventory now recognizes 93 scalars while its operational
inventory remains the same 90 scalars. For `UserPii`, the three private birth-date
fields participate in exact model and physical-catalog checks but not column
grants, row projections or INSERT payloads. The physical revision column must
retain the source-owner migration's literal zero default; a changed default or
an added private-field SELECT/UPDATE grant fails readiness and reinstall checks.
The PII read CTE explicitly selects the four operational columns, rather than
using `SELECT *`, so observing name/email data requires no birth-date permission.
New Local rows therefore retain null birth date, null collection receipt and
revision zero without collecting or disclosing those fields. These changes add
no permission, schema migration or runtime repair. The new model, default and
privilege-drift regressions are authored but remain locally unbuilt and unrun.

The migrator installs this contract after S/P/route/H for co-located Identity;
the PostgreSQL fixture preserves its epoch through reset. These are source
hooks, not executed installation. Sixty native cases are authored and unrun:
52 contract cases, four additional custody cases and four genuine authenticated
API cases. The private capability-backed Identity store and all six physical
stages are integrated. Native Complete follows original asynchronous source
validation and precedes synchronous original deadlines. The compiler postimage
guards subsequent issuance/disclosure; self-reset never adopts a new database
stamp as its expectation. Three Persistence partials retain unresolved fixture
ambiguity diagnostics; production and the new API cases have clean diagnostics.

Retained binding/recovery human controls now belong to the API test project
and use real Local credentials, authentication and production-issued lifetimes.
Independent Core controls still cover both Identity topologies. External human
reconciliation is explicitly rejected before effects: its Identity connector
is not the retained Application owner. Four stale positive handler variants
now check full unchanged images, pending metadata and no graph; they do not
pretend external Core provisioning establishes human mutation custody.
All 28 retained/new cases remain unrun; current five-file diagnostic requests
timed out after the worker's earlier clean source receipt.

Within one selected Identity serializable transaction, reset requires a coherent
Ready/Replaced or ChangeRequired/ChangeRequired predecessor and its exact active
application binding. It inserts a Reset/ChangeRequired receipt, supersedes the
predecessor, and conditionally updates the token slot, password hash and native
stamps. All writes roll back if any conditional update loses. Native Identity
password validators and hashing are reused. Caller-owned transactions or pending
changes are rejected; cleanup detaches only the attempt-owned receipt.

Reset records its actor and reason separately from original verification
provenance. It preserves the original verifier/time, graph identifiers, email
confirmation, lockout and moderation. Kind-specific database constraints require
reset predecessor metadata and permit verification predating a reset. The stored
predecessor stamp is the value observed before supersession, not its rotated value.
Only the committed winner receives temporary plaintext. Exact historical replay
returns a safe receipt even after a later replacement/reset, without changing
current credentials; conflicting actor, target, predecessor, stamp or reason is
rejected. A lost commit acknowledgement therefore requires status recovery and,
if necessary, a separately authorized new reset—not password recovery from storage.
Request, receipt and result formatting is value-free; audit reasons and transient
passwords must not be destructured into telemetry.

For ChangeRequired login, the store freshly verifies the operation, subject,
checked-password security stamp and exact application binding before the signer
issues an HS256 replacement challenge. Its audience, purpose and token type are
separate from ordinary access; its lifetime is at most five minutes. It contains
only subject, operation, stamp, nonce and timing/purpose claims, not profile or
roles. `LocalAuthOutcome.ReplacementRequired` has `Success=false`, no failure and
no ordinary session payload; the wire exposes `replacementChallenge`, while
internal outcome enums remain JSON-ignored. The login handler skips `SyncUser`
for this result.

`ILocalCredentialAdministration.ReplaceAsync` consumes nominal authority from
the trusted challenge-authentication adapter, not a body-selected account. The
authority record is not itself a cryptographic validator. Within one selected
Identity Serializable transaction, the store rechecks operation/state/stamp,
binding and time; rejects the same password; runs native Identity validators
and hashing; then conditionally updates receipt, state token and password/stamps.
Every update must affect one row or all writes roll back. Time is checked again
after validation and hashing before writes, and after the final awaited update
before commit. Expiry observed at that boundary rolls back the receipt, token,
password hash and stamps together and returns `InvalidChallenge`; this does not
claim that the database commit itself cannot cross the deadline.
New credentials use 15–128 NFC-normalized Unicode scalars and a whole-password
operator blocklist; login shape accepts 1–128 scalars without the creation minimum.
Both hashing and verification normalize. See [Local password policy](LOCAL_PASSWORD_POLICY.md)
for source ownership, snapshot custody/readiness and hash calibration.
Completion returns no token: log in afresh with the privately
chosen password. Consumed or superseded authority cannot replace it again.

Once configured onboarding is completed with a recorded administrator,
`SyncUserCommandHandler` synchronizes every existing, valid Local binding,
including that administrator, through the ordinary Local enrollment path.
It still reads bootstrap status and validates the exact Local account, current
external-login link and personal actor before and within synchronization.
This path does not repeat the completed configured-administrator claim or lock
bootstrap storage through `LocalIdentityWriter`; it grants no administrator
role or additional database permission.

While the default tenant is provisioning, its slug is absent from public
routing. The private AT Protocol session POST can resolve that explicit slug
only for a fresh, signed personal assertion matching the pending configured
administrator. The routing check verifies the signed tenant, path, method and
DID. Normal authentication still consumes the assertion once. The bridge
suppresses generic idempotency storage so an optional key cannot save or
replay a session token. The handler requires the original pending setup ID
and verifies the DID with its provider.
The settings owner rechecks the pending receipt and provisioning status
through commit. Completing setup leaves the tenant unpublished and closes
this routing exception. Other tenants and visitors receive no private route.

For external sign-in, the human and discovery gates cover the original privacy
enrollment through physical commit. A matching configured selector can finish
pending setup or reconcile the original completed claim. A missing selector
cannot complete setup. After completion the original administrator can still
sign in through the same provider account and persisted login, subject to
ordinary admission checks. When the AT Protocol subject or generation changes,
the provider returns no matching binding. The linked owner follows ordinary
admission without replaying setup. A binding that contradicts the completed
receipt still fails closed. An exact retry reconciles the original claim.
AT Protocol checks the login ID and user ID again
inside the transaction so a replaced binding cannot inherit a session. A
rejected write unwinds the owning transaction before the bridge maps the denial.

For a new personal AT Protocol account on PostgreSQL, the handler selects
`AtprotoEnrollment` only after the signed request and provider agree on the DID
and the active tenant offers signup. The original request retains the settings
read while the enrollment transaction holds the visitor policy locks. EF Core
writes the user, actor, external login, identity, membership and encrypted
session together. A missing session or changed proof aborts the transaction.
If another request links the DID before the first write, the losing request
can renew only the winner's exact linked membership.

An installed moderation host requires the same tenant jurisdiction check.
The enrollment login can check for pending recognition, captures and unresolved
recovery without reading the underlying evidence. Any capture in the inventory
blocks new accounts through this path, even for an unrelated DID. Evaluating
retained evidence requires a separate moderation authority.

On PostgreSQL an existing personal AT Protocol membership selects a separate
sign-in login. A missing participation still goes through ordinary enrollment.
The bridge assertion, tenant, verified DID, original external login, actor and
membership must agree. The sign-in transaction checks for pending recognition
evidence by subject and refuses to proceed if any exists. It reads only the
old envelope's key and concurrency stamp, refreshes verified identity metadata
and writes the replacement encrypted session through EF Core. A missing stamp
change or expired proof aborts the transaction. The original signing key and
the completed setup receipt remain unchanged.

For an owned PostgreSQL Local mutation, `LocalIdentityMutationTransaction` retains
the existing SMTP claim resource on the original application connector before
opening its Serializable transaction. Recognition and retained privacy
coordination remain outside that boundary. This prevents background claim
statements from advancing the shared settings revision between the mutation's
observations and credential writes. Exclusion remains through settlement and
transaction disposal, then releases without retiring the selected writer.
Adopted transactions retain their original owner's coordination; this late
boundary does not certify an already-established snapshot. SQLite and other
provider transaction contracts are unchanged. Acquisition and cleanup failures
remain observable, and cleanup continues across the remaining acquired resources.

`POST /api/auth/local/credential-replacement` accepts the challenge as a Bearer
token and only `newPassword` in its JSON body. This exact POST is exempt from
tenant resolution and tenant lifecycle gating so first-use replacement can run
at the instance root in MultiTenant mode without selecting a tenant. The routing
exemption grants no identity or mutation authority; other methods and child paths
remain tenant-gated. Its dedicated native JWT bearer
handler validates the signing key, issuer, audience, algorithm and token type,
then rejects duplicate or extra envelope fields, non-authoritative identifiers and
invalid timing. The authority adapter reads exactly one authenticated identity
of the replacement scheme; it never combines claims across identities or exposes
replacement authority as ambient platform identity. Ordinary access tokens cannot
authorize this endpoint, and replacement challenges cannot authorize ordinary
user synchronization.

The controller executes `CompleteLocalCredentialReplacementCommand` through its native command handler
to the existing credential administration port. Closed replacement outcomes map
to empty 204 success, bounded 400 password validation, 401 invalid authority or
409 concurrency conflict. New passwords use the shared 15–128 normalized-scalar policy; unknown body
fields are rejected. Responses are private/no-store, including authentication
rejection before MVC. Generic idempotency response storage is suppressed: a
repeated key cannot replay a prior password-change success. No session or cookie
is issued by replacement.

Ordinary Local provider reconstruction uses the exact Local issuer and a nonempty
authoritative GUID subject as its Local account key. It does not interpret the Local
issuer as an OIDC URL or accept another issuer claiming the Local provider name.
External OIDC and AT Protocol key construction remain separate.
The shared platform-ID reader applies the same Local validation before any GUID
fallback. Rejected Local authority cannot become a providerless identity through
`sub`, name identifier, session ID or `internal_user_id`; valid Local authority
resolves only its authoritative subject. Administrator resolution and claims
transformation therefore cannot recover an attacker-selected account ID after
provider reconstruction rejects it.

The BFF recognizes the replacement-only wire shape, including the API's empty
`failureCode`, false `emailVerified` and empty roles. A nonempty failure code or
coexisting ordinary session payload is rejected. It clears the current native
cookie/circuit state, rechecks onboarding/provider admission, and protects the
challenge with a dedicated time-limited Data Protection purpose. The separate
`__Secure-ISLAMU.LocalCredentialChallenge` cookie is HttpOnly, Secure,
SameSite=Strict and scoped to `/bff/auth/local`; its original UTC deadline is at
most five minutes and is never renewed. Token and protected-value limits keep
the cookie bounded without a chunking mechanism.

The browser receives only fixed navigation to `/auth/local/change-password`.
`LocalPasswordChange.razor` submits the new password through `bff.js` to
`POST /bff/auth/local/credential-replacement`, with the existing antiforgery
header and Local authentication rate policy. The BFF reads authority only from
the protected cookie and uses a private Split/Combined client without ordinary
token/header forwarding, pooled cookies, redirects or automatic retries. Only
downstream 204 completes replacement and redirects to fresh `/login`; password
validation and transient failures retain the original deadline, while invalid
or conflicting authority clears the cookie. Every submission clears component
password state. Native input description properties connect unique help/error
targets and retain a single visible error announcement.

Provider admission uses explicit deployment selection when present, otherwise a
successful current nonsecret API configuration response with Local provider ID
4. Missing/null provider data and fetch failures are not treated as Local.
Onboarding status is invalidated and reread before restricted handover and
replacement. The dynamic scheme manager's cached snapshot or a refresh that
silently retains old configuration is not fresh admission evidence. Ordinary
Local BFF principals use the trusted native Cookies scheme while retaining
`auth_provider=local`; the API JWT scheme remains separate.

An early BFF response callback applies private/no-store headers to Local login,
replacement and the password page, including pre-handler binding, antiforgery
and rate-limit failures. Cookie deletion on signout is browser cleanup, not
revocation of a copied challenge; native operation/stamp consumption remains the
replay boundary.

These boundaries are not yet a complete administrative lifecycle. Native reset
and restricted replacement support both Create and Reset operations; provisioning
activation remains Create-only. Administrative authorization/API/UI exposure,
browser cookie/live-circuit revocation and generated provider migrations still need work.
Focused BFF tests substitute downstream HTTP; real browser and Combined-to-native
API end-to-end verification remain separate acceptance gates.

`SyncUserCommandHandler` also requires a pre-established authoritative Local subject,
matching User and active personal Actor. Local sign-in cannot create that graph
or adopt another account by email or a supplied User ID. For unlinked external
identities, a sole Local-owned email candidate is excluded; multiple candidates
still require explicit linking. Existing exact external bindings and verified
email matching among non-Local users retain their behavior. The handler rechecks
current bindings and Local ownership inside its serializable write transaction,
so a removed link or newly suspended Local actor cannot be hidden by a pre-read.
Configured administrator claims own a separate transaction. Unlinked claims use
a fresh server User ID, never a DTO-selected existing account. Inside configured
admission, reuse of a Local-owned user requires its current exact configured
provider/account link. This check precedes both writes and completed-claim replay
effects; ordinary synchronization checks cannot protect that separate transaction.

## Persistence Topologies

### Colocated

`ExploreDbContext` applies Identity mappings alongside the application model. Convention-derived names avoid aggregate collision:

* `LocalIdentityUser` -> `local_identity_users`
* `LocalIdentityRole` -> `local_identity_roles`
* `AuthenticationProvider` -> `authentication_providers`

SQLite and MySQL use the provider namespace prefix (`ie_`). `UseSnakeCaseNamingConvention()` and the provider namespace policy own physical names; Identity mappings must not hard-code `ToTable(...)`.

### External

`ExternalIdentityDbContext` contains only Local Identity credential entities. The context has provider-owned migrations in:

* PostgreSQL: `Explore.Persistence/Identity/Migrations`
* SQLite: `Explore.Persistence.Migrations.Sqlite/Migrations/Identity`
* SQL Server: `Explore.Persistence.Migrations.SqlServer/Migrations/Identity`
* MySQL: `Explore.Persistence.Migrations.MySql/Migrations/Identity`

It uses `__EFIdentityMigrationsHistory`, transformed by provider namespace rules where required. Runtime credentials and migrator credentials are bound separately. `Event.MigrationService` conditionally registers and migrates this context before the application migration sequence. `Event.Standalone` creates a short-lived migrator context before resolving its runtime Identity stores, so external topology never gives schema-owner credentials to request handling.

## Primary Provider Resolution

`IAuthenticationProviderDispatcher` resolves the primary provider in this order:

1. explicit deployment configuration;
2. normalized `Authentication:PrimaryProviderId` governance setting;
3. Local Identity default when neither authority is present.

The dispatcher caches a successful result for one minute. Configuration writes explicitly invalidate it. Unsupported IDs, malformed settings, and read failures block login rather than guessing.

The BFF mirrors the same two-axis model:

* provider discovery exposes Local credentials only when Local is primary;
* inactive Keycloak is hidden from new-login challenges;
* configured Keycloak validation metadata remains registered for old-session refresh;
* AT Protocol discovery is independent when Local Identity or Keycloak is primary;
* AT Protocol-only mode exposes only the ready handle-input flow and rejects Local credential entry points.

## AT Protocol-Only JIT Flow

`AUTHENTICATION_CREDENTIAL_AUTHORITY=none` with
`AUTHENTICATION_ATPROTO_ENABLED=true` is a deployment-owned promise that verified
AT Protocol identities may create passwordless platform accounts. The BFF posts
the handle to its antiforgery-protected challenge endpoint, keeps OAuth material
server-side, and sends a DID-bound one-time bootstrap assertion to the API.

After the Infrastructure gateway independently verifies the PDS session,
`BootstrapAtprotoSessionCommandHandler` enters bootstrap-convergence
serialization. `AtprotoJitAccountProvisioningOperation` re-reads the exact
`ProviderAccountKey` and creates one `User`, personal `Actor`, and global
`UserExternalLogin` when absent. Stable UUIDv7 identifiers survive execution
strategy retries, while the unique provider/key index converges concurrent first
logins. Empty email is valid for passwordless accounts; the application email
index is intentionally non-unique because verified provider identity, not email,
is the merge authority.

AT Protocol identity state commits with the account transaction. When the
target tenant exists, the encrypted OAuth refresh session commits in that same
transaction. A fresh interactive setup may not have a tenant yet, so it receives
the short-lived platform session needed to finish setup without writing an
invalid tenant-scoped refresh row. Tenant participation and durable refresh
state converge on the next authenticated login after onboarding creates the
tenant. Token issuance and administrator-cache invalidation happen only after
the identity transaction commits.

OAuth success never grants administrator authority by itself. Interactive root
assignment remains inside setup-secret-authorized onboarding completion.
Configured-administrator mode retains exact DID, generation, and fingerprint
fencing.

## Provider Switching

The administrator UI requires confirmation and target configuration before changing `PrimaryProviderId`. Application validation performs the authoritative lockout-prevention check: an administrator must already have a usable account with the target provider. The write persists the integer lookup ID, enforces three-way primary-provider exclusivity, forces AT Protocol on in sole mode, and invalidates runtime provider caches.

Direct Google authentication is retired. Supported runtime providers are Local
Identity, Keycloak and AT Protocol; Google authentication uses Keycloak's broker.
The BFF neither registers a Google scheme nor acquires Google client credentials.
Unknown or retired explicit provider intent is rejected, including after retry,
rather than selecting another provider.

Authentication configuration read/write DTOs omit the retired Google controls.
The strict write contract rejects their old JSON members. When a retained
Google-enabled setting exists, metadata returns `UnsupportedProviderMessage`
with broker guidance without resolving its secret. Stored identity bindings,
canonical secret references and their custody/audit fences remain unchanged.
Retirement does not relink accounts by email or reinterpret a Google subject as
the Keycloak issuer/subject pair.

Never delete the inactive provider's validation metadata merely because primary selection changed. Remove it only when its configuration is intentionally removed or invalidated after its session-continuity obligation ends.

## Deferred Local Identity Capabilities

The initial implementation intentionally reports these operations as unsupported:

* two-factor authentication;
* passkeys/WebAuthn;
* external social-login attachment.

They require dedicated token-purpose, notification, recovery, replay-protection, audit, and administrator-support designs. They must not be emulated through generic login or profile endpoints.

## Verification

Required focused coverage includes:

* Local contract and command-handler tests;
* real SQLite password hashing, lockout, strict instance admission policy, and JWT verification;
* provider dispatcher cache/fail-closed tests;
* API cross-issuer and cross-signature isolation;
* BFF antiforgery, HttpOnly cookie, and token non-disclosure tests;
* configured-administrator exact-provider matching;
* provider switching and old-session continuity;
* passwordless AT Protocol JIT, duplicate-login convergence, and zero Local credential rows;
* AT Protocol-only BFF provider discovery and focused handle entry;
* direct-database administrator recovery by exact linked DID;
* native Local HTTP login and retired-registration no-write checks, tenant-override isolation, and committed-policy freshness;
* rendered Local login without signup, bounded verification guidance, onboarding, and responsive component tests;
* external Identity migrations for all four providers with no pending model changes.

See [Operations](OPERATIONS.md#local-identity-operations) for commands and operational checks.
