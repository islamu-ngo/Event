---
description: Configure Local Identity, Keycloak, or passwordless AT Protocol authentication.
---

# Authentication Providers

ISLAMU Event configures new sign-ins with two independent settings:

- **Credential authority:** select Local Identity (embedded ASP.NET Core Identity
  with platform-issued JWTs), Keycloak (external OpenID Connect), or None.
- **AT Protocol sign-in:** enable passwordless sign-in through users' personal data
  servers independently. If you select None, AT Protocol must be enabled.

The instance and setup settings APIs use `credentialAuthority` (`local`,
`keycloak`, or `none`) and the Boolean `atprotoEnabled`. Replace references to
the retired setting keys with `auth.credential_authority` and
`auth.atproto_enabled`. `/auth/providers` returns those axes along with the
sign-in methods that are actually ready.

Setup keeps the selected provider's ready, action-required, unavailable, failed
and restart-required states visible. Opening advanced configuration does not
change authority or silently fall back to Local. After completion, use the
provider-management action offered by the getting-started checklist; ordinary
sign-in replaces setup authority for status and journey reads.

## Recommended Choice for Self-Hosters

1. **Local Identity is the recommended default**, especially for Docker
   Standalone. It is embedded, works on localhost and private networks, and
   needs no separate identity service. This is why the standalone image
   defaults to Local Identity.
2. **AT Protocol is the second-best choice for the average self-hoster** who
   has a public HTTPS domain. Users authorize with their AT Protocol account
   (commonly their Bluesky handle), so the host does not collect or manage
   their passwords. It is not the first default because decentralized OAuth
   callbacks require a publicly reachable HTTPS origin and therefore do not
   work on localhost-only installations.
3. **Keycloak is recommended for serious hosting teams and SaaS operators**.
   It carries the highest operational cost, but offers the most advanced
   centralized identity lifecycle, SSO/federation, multi-factor/2FA options,
   policies, and enterprise administration.

You can start with Local Identity and deliberately switch later after linking
the administrator to the target provider. The server prevents a switch that
would remove every usable administrator sign-in path.

## Shared browser sessions and logout

All browser sign-in providers require a selected shared session backend, including
Local Identity in Standalone deployments using SQLite. Provision the dedicated
session service and its selected password before enabling sign-in. It is separate
from the ordinary cache and the encryption-key authority. Configure the three
[session authority inputs](environment-variables.md#shared-browser-session-authority)
and use the same backend, namespace and compatible Data Protection authority on
intended BFF peers and after restarts. Separate deployments need separate namespaces.

For the bundled Compose service, opt in with `--profile bff-session`; otherwise
provide your own selected endpoint. AppHost does not obtain the backend password
from the BFF runtime vault. Provision the backend separately and ensure its
password matches the selected runtime secret, including the Infisical value.

The browser holds an opaque session reference; the server retains the encrypted
authentication ticket. Successful logout removes that browser session across
peers. Replaying its old cookie, completing a delayed refresh, or reopening a
circuit cannot restore it. Other browser sessions, devices and independently
issued API JWTs retain their own authority. Already admitted operations may
finish; idle tabs discover revocation when they next perform an activity.

If the session backend is unavailable, protected browser operations fail closed.
Temporary failure returns HTTP503 without replacing or deleting the browser's
cookie. Anonymous requests without a session cookie remain available. An
unexpired, unrevoked cookie can work again after the same backend recovers.
Do not treat a failed or interrupted logout as confirmed revocation; recover the
backend and retry. Preserve the backend's session state and the compatible
encryption keys together when planning restart or restore continuity. Losing
either can require users to sign in again; session expiry is not permission to
delete encryption keys needed by other retained data or backups.

Do not restore an older session snapshot as though its revocation state were
current. If restore freshness is stale or unknown, change the deployment session
namespace and require fresh sign-in. Keeping the old namespace could restore a
session whose logout had already succeeded.

This activation rejects old self-contained development cookies. Require a new
sign-in after deployment; no API or database schema migration is needed. Never
place the backend password in source or application settings. In Compose, the
bootstrap wrapper removes the provisioner password from the .NET process when
another secret provider is selected, but Docker metadata remains visible to
trusted daemon administrators.

## Configuration authority

On PostgreSQL, first-time personal AT Protocol signup uses a separate
[enrollment login](environment-variables.md). The tenant must be active and
offer registration through AT Protocol. The server verifies the DID and saves
the account, membership and first session together. The signup login cannot
grant administrator access. If the moderation system holds recognition
captures, this path stops new registrations because it cannot evaluate
those records. Returning users use a separate sign-in login.

Authentication and authorization configuration keep setup and administrator
authority separate. During setup, the server requires the accepted setup-secret
session and the same pending setup state throughout the operation. An
administrator cannot use the setup path as a substitute for sign-in.

With AT Protocol as the only sign-in provider, the configured administrator
can finish setup while the default tenant is still provisioning. The private
bridge requires a signed request for that tenant and the exact configured DID.
Setup creates no Local password and leaves visitor registration closed.
The setup route closes on completion. Publish the tenant separately to make
its regular sign-in route available.

After setup, rotating the AT Protocol administrator selector does not transfer
the administrator role or revoke the original account's linked sign-in.
The original owner can still sign in with the same verified DID under the
ordinary access rules.

When changing configuration, the server checks the original administrator's current credentials,
grants and any forwarded support-session deadline through database settlement.
A revoked grant, expired credential or changed setup state rejects the whole
configuration group, including its locks. Notifications and configuration cache
activation follow successful settlement; endpoint connectivity checks run before
the database operation. Reload current state and sign in again when authority
has changed rather than retrying with another configuration route.

Native authentication may create new wrappers around the same validated
identity during provider, resolver or operator-identity editing. Those wrappers
do not require another sign-in or renew the signed credential's deadline.
Administrator credentials and accepted setup-secret authority remain separate;
changing either source still rejects the operation.

These source controls have authored regression coverage; executable programme
and database-provider assurance remains pending.

### Provider configuration transaction settlement

Administrator and setup changes remain tied to the configuration image and
accepted authority that began the operation. Detected grant, identity binding or
setup authority changes before commit reject settlement and prevent activation.
Setup writes retain their original coordination through completion.

Saving a Local configuration does not acquire unrelated Keycloak or Google
credentials. Concurrent configuration and binding changes still invalidate the
operation. In Split deployments the API never borrows browser-backend
credentials: required credential ownership that cannot be established is refused,
not treated as configured. An absent credential profile revision is not readiness
evidence, and a malformed configured revision is rejected. Deployment-configured
remote sign-in remains a separate path.

The normal authentication write flow refreshes authentication only after
settlement is acknowledged; observing or validating a configuration does not
activate it. A denial before commit leaves the previous configuration in place.
If a response or commit outcome is uncertain, read current configuration before
another write instead of assuming rollback or retrying automatically. Begin a new
observation when a change is still needed; an attempted observation cannot replay.

## Supported Deployment Sign-In Modes

| Credential authority | AT Protocol sign-in | Result |
|---|---:|---|
| `local` | `false` | Local Identity only |
| `local` | `true` | Local Identity plus AT Protocol |
| `keycloak` | `false` | Keycloak only |
| `keycloak` | `true` | Keycloak plus AT Protocol |
| `none` | `true` | AT Protocol only |

For direct API and Blazor startup, use `AUTHENTICATION_CREDENTIAL_AUTHORITY`
(default `local`) and `AUTHENTICATION_ATPROTO_ENABLED` (default `false`).
Replace the old AT Protocol-only declaration with `none` plus `true`; both
hosts refuse to start with `none` plus `false` or a bootstrap administrator
whose sign-in provider is disabled. `KEYCLOAK_CLIENT_ID` identifies the
confidential browser client and must differ from the resource audience
`KEYCLOAK__AUDIENCE` for a Keycloak deployment.

Set `ATPROTO_PUBLIC_URL` if the canonical AT Protocol URL differs from
`PUBLIC_BASE_URL`. A single ES256 signing key without `status` is active. For
rotation, explicitly mark exactly one key `active` and every overlapping key
`retired`. Do not reuse the signing JWKS format for the session-encryption
key ring.

These are startup inputs. Runtime provider settings and orchestration are
separate migration steps. Direct Google authentication is unsupported; use
Keycloak's identity broker for Google sign-in.

## Development-only agent browser profile

Contributors who need predictable real-browser Local Identity sessions can use
the opt-in Aspire `local-agent` launch profile. It is strictly Development-only,
Split-only, and isolated from ordinary Aspire data. It starts PostgreSQL, Redis,
Mailpit, the migration service, API, and BFF; it does not start Keycloak, Cerbos,
RabbitMQ, MinIO, or the larger local platform stack. This is reduced
infrastructure, not a zero-container or startup-latency guarantee.

Before launch, choose one existing secret authority and supply the Local JWT
signing key, configured-administrator bootstrap password, and agent persona
password under `AUTHENTICATION_LOCAL_JWT_KEY`,
`INSTANCE_BOOTSTRAP_LOCAL_PASSWORD`, `AGENT_BROWSER_PERSONA_PASSWORD`,
`POSTGRESQL_USERNAME`, `POSTGRESQL_PASSWORD`, and
`AGENT_BROWSER_REDIS_PASSWORD`.
Do not put their values in source, launch settings, shell history, screenshots,
or browser automation output. The profile honors Environment, Development User
Secrets, or Infisical exactly as selected and does not fall back to another
provider. Persona, bootstrap, and Local JWT values are forwarded only to the API;
the BFF and migration service do not receive them.
Select the provider in the launching shell or the ignored repository `.env`
before running the profile; a new terminal does not inherit the previous
selection. An incomplete authority fails closed rather than resetting
the isolated data or switching providers.

```bash
dotnet build --configuration Release --verbosity quiet
# Select SECRET_PROVIDER in this shell or the ignored repository .env first.
dotnet run --project src/Explore.AppHost/Explore.AppHost.csproj \
  --configuration Release --no-build --launch-profile local-agent
```

Use `http://localhost:5200` for discovery,
`http://default.localhost:5200` for the fixture tenant, and
`http://admin.localhost:5200` for instance administration. The API is fixed at
`http://localhost:5100`; Mailpit is at `http://localhost:58025` with SMTP on
`localhost:51025`. A port conflict or unsafe topology fails startup instead of
silently changing the origin or using a populated ordinary-development store.
Wait for migration, API, and BFF readiness rather than using a fixed delay.
The dedicated PostgreSQL, Redis, and Mailpit containers use a 2048-process
limit for consistent Docker and Podman startup; this is not a startup-time
guarantee. Geocoding is disabled for this profile.

On first provisioning, the isolated instance enables tenant subdomains under
`localhost` and binds `default` and `agent-negative` to the corresponding
synthetic tenants. Later changes to its routing settings are preserved on restart.

The profile provisions synthetic `@agent.example.test` identities only through
the native Local credential lifecycle. Sign in through the visible `/login`
form on the selected tenant or admin host; a successful response is not an
authenticated browser session until `/auth/status` reports the intended
identity after navigation. Local credential verification, the authenticated
current-user check, and the admin-authority check work on the admin host
without a tenant; ordinary
tenant-scoped API requests still require a resolved tenant. Do not inject
cookies or bearer tokens. Passwords,
revoked grants, and profile changes are not reset on a completed restart.
PostgreSQL, Redis, Mailpit, local
object storage, and privacy-erasure data use dedicated agent-profile locations;
stopping Aspire preserves them. Never delete those volumes or directories as a
routine retry. Diagnose the bounded startup failure first, and obtain explicit
approval before destructive reset.

## Keycloak Account Claims

Keycloak must issue the same authoritative account `sub` in the ID token and API
access token, with its configured issuer. A successful browser callback alone is
not enough if the API access token has no subject. Session IDs and platform user
IDs are not substitutes.

The supplied realm exports include Keycloak's built-in **Subject** mapper
(`oidc-sub-mapper`) on the `islamu-event-blazor` client, with inclusion enabled for
access tokens, ID tokens and introspection. Automatic Keycloak setup also checks
and repairs this mapper. For an already imported realm, use the realm doctor's
Subject mapper check and additive realm sync (after confirming your backup), or
enable the native Subject mapper directly in Keycloak. Then sign out and sign in
again to obtain new tokens; restarting Event or replacing the export file alone
does not repair an existing realm or change issued tokens. Keep the existing API audience
mapper and email-verification mapping. Do not add a hard-coded subject or mark an
email verified to work around sign-in failures.

## Safe Keycloak Connection And Inspection

Leaving the Keycloak operator panel clears entered administrator credentials and
apply confirmation. Re-enter them and confirm the operation again after returning.

Freshly entered Keycloak administrator usernames and passwords are passed to
Keycloak exactly as entered, including significant leading or trailing spaces.
Empty or whitespace-only credentials are rejected rather than normalized.

### Lifecycle Email Uses A Separate Service Client

Verification, password reset and email-update action emails need a dedicated
confidential service-account client in the user's Keycloak realm. Do not supply
a human administrator password or reuse the browser/BFF client. The supported
grant profile is pinned to Keycloak 26.1.2, matching the repository image.

Disable browser, implicit and password flows. Assign only
`realm-management/manage-users`, remove default realm-role and other client
assignments, and validate the realm export before enabling the sender:

```bash
dotnet run eng/tools/keycloak-lifecycle-grants.cs -- 26.1.2 ISLAMU event-lifecycle realm-export.json
```

The command returns a value-free validity result and fails for unsupported
versions, extra roles or incompatible client settings. Keep the export private;
it can contain unrelated provider credentials. `manage-users` is the minimum
available role for this provider version but grants broader user administration
than action emails. Isolate and rotate this service credential accordingly.

Configure `KEYCLOAKLIFECYCLEEMAIL__ENABLED`,
`KEYCLOAKLIFECYCLEEMAIL__BASEURL`, `KEYCLOAKLIFECYCLEEMAIL__REALM`,
`KEYCLOAKLIFECYCLEEMAIL__CLIENTID`, `KEYCLOAKLIFECYCLEEMAIL__DEFAULTCLIENTID`
(the application/BFF client, distinct from the sender), and
`KEYCLOAKLIFECYCLEEMAIL__PROVIDERVERSION`. Supply the secret through the selected
authority as `KEYCLOAK_LIFECYCLE_CLIENT_SECRET`, or the API-owned Infisical leaf
`/runtime/api/keycloak/lifecycle`. Event does not fall back to another identity
or source. Keep HTTPS; the local-URL option is an explicit exception for controlled
local deployments. Missing configuration or a foreign/excess grant fails closed.

### Interactive Administrator Operations

Enter a fresh administrator username/password pair for each administrative
inspection, reviewed plan, apply or reconciliation. Event does not retain that
pair for a later operation. Both fields clear after success, rejection, timeout,
navigation or leaving the component; re-enter both when another action is needed.
Credentials are used exactly as entered, including significant whitespace.

The administrator connection uses the server-selected Keycloak binding, not
a browser-supplied destination. It supports operator-owned internal Keycloak
addresses while blocking metadata services, credential-bearing redirects and
system proxies. If an Apply response is lost or an external change is only
partially confirmed, refresh the existing receipt or reconcile with fresh
credentials. Do not assume the provider change rolled back or apply it again
without reviewing the receipt.

A correctly configured deployment connects with its existing runtime BFF
credential. The application resolves the Keycloak endpoint, realm, client ID and
client secret from the deployment's selected secret authority; it does not copy
the secret into the application database or ask an administrator to re-enter it.
If that authority is unavailable or unauthorized, repair the selected authority
and restart the affected replicas rather than adding a fallback value.

Basic discovery is read-only and needs no Keycloak administrator account.
Advanced inspection is a separate request and requires credentials entered
freshly in that form. Those credentials are used only for the foreground
request and are not read from deployment configuration, retained as a session,
or written to logs and support artifacts.

For an existing realm, Event does not change realm settings, users, roles,
shared client scopes, sessions, existing-client flow/type settings, or client
secrets. It recognizes effective native and inherited subject/audience mappings
without creating duplicates. Ordinary browser refresh does not require
`offline_access`; missing offline-token policy is not treated as a launch
failure. Unsupported prerequisites are shown as manual Keycloak steps.

### Create-only provisioning and credential rotation

Event can create a realm or client only when an advanced inspection proves the
resource absent. You must explicitly choose **Create realm**, **Create clients**
or **Repair client** and review the generated receipt before Apply. Existing
realms and clients are never adopted, replaced or synchronized. Realm/client
name races stop with a conflict, and an interrupted create remains **outcome
unknown** until read-only reconciliation verifies the captured provider ID.

For a new confidential BFF client, Event reads the runtime secret from the
selected deployment authority and sends it directly to Keycloak for that
one-time create. The API client is bearer-only and receives no secret. The
browser never submits or receives the runtime client secret.

Rotate an existing BFF client secret outside Event:

1. Update Keycloak and the selected Infisical/environment secret together.
2. Restart every affected API and BFF replica.
3. Run connection and advanced inspection again.
4. Complete a fresh user sign-in.

Event does not rotate, persist, copy, retry or roll back provider credentials.
The retired bootstrap, realm-sync and client-secret rotation routes have no
compatibility aliases.

Event never creates Keycloak users, passwords, MFA enrollment or realm roles.
After provisioning an absent realm/client, create the first identity in
Keycloak through the provider's native administration flow, then complete the
Event setup flow to bind the platform administrator.

Starting or restarting Event never reconciles an existing Keycloak realm. A
new managed-local Keycloak database starts without the sample realm; provision
absent resources through the same explicit inspection and receipt workflow.
Do not delete or reimport an existing realm to apply Event configuration.

### Approved operations and interrupted requests

Before Event sends an approved Keycloak change, it stores a credential-free
operation receipt. The receipt binds the exact instance, authority, realm,
client targets, reviewed change digest and either the verified administrator who
created it or the server-derived setup generation. It expires after 15 minutes;
a changed target, approval, setup generation, or administrator cannot reuse it.

The operator API has seven private, no-store routes under
`/api/instance/keycloak`: connection, inspect, plans, receipt read, apply,
reconcile, and cancel. Each request requires current setup or instance
administrator authority. Inspect and apply prompt for administrator credentials
only in the advanced form for that request. They are never saved in a browser
session or receipt, and the receipt contains no credentials, tokens, or provider
response body. These routes do not use generic idempotency response replay.

The same operator panel appears during setup and in instance authentication
settings. Buttons are shown only when the server includes the matching HAL
affordance. Applying requires reviewing the receipt and typing the explicit
confirmation phrase; credentials and confirmation are cleared after every
attempt.

If the response is lost, Event reports **outcome unknown** and blocks another
operation for that realm. Do not click Apply again or repeat the change
manually. Run read-only reconciliation first. Cancellation can prevent work
that has not been sent; after transmission it records your request but cannot
undo Keycloak. Event never automatically retries or rolls back a provider write.

Back up the application database together with Keycloak before an approved
change. Settled receipts are retained for at least 30 days. Unresolved receipts
are retained until reconciliation and are never replayed automatically.

## Passwordless AT Protocol Onboarding

1. Start first-run setup and choose **AT Protocol** as the primary provider.
2. Configure the public instance URL used by AT Protocol OAuth metadata.
3. Save the provider configuration.
4. Enter the administrator's AT Protocol handle on the focused sign-in page.
5. Authorize the request at the account's personal data server.
6. Return to the setup wizard and complete instance onboarding.

No local password, Local Identity account, or Keycloak realm is created. The
OAuth return creates one passwordless platform account for the verified DID.
Administrator authority is granted only while the original setup-secret
session completes onboarding; OAuth success by itself cannot claim the
instance.

The instance still needs its server-only AT Protocol confidential-client ES256
key ring. Store that key ring through the selected secret authority. It signs
OAuth client assertions; it is not a user password and is never sent to the
browser.

## Google and Keycloak Credential Ownership

Provision confidential-client credentials through the deployment's explicitly
selected secret authority, not the authentication settings form. With Infisical,
the BFF reads Keycloak at `/runtime/bff/oidc/keycloak`; with Environment or Development/Testing User Secrets,
use the corresponding documented deployment inputs. There is no fallback to
another authority when the selected one fails.

Direct Google schemes and acquisition are removed. Do not forward
`GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` or their structured aliases; configure
Google through Keycloak instead. Retained Google settings can produce an
unsupported-provider message, but cannot create login/signup links or a handler.
Historical bindings and their audit/custody metadata remain intact. This
retirement does not delete credentials, relink by email or turn a direct Google
subject into a Keycloak subject.

Public Keycloak endpoint, realm and client ID metadata may be present while
Local Identity is selected. Without a confidential-client secret, that metadata
leaves optional Keycloak sign-in unconfigured and does not block BFF or Standalone
startup. Once a secret is supplied, its complete metadata group is required.
Blank values, unresolved placeholders and failures in the selected secret
authority still block startup; they never trigger credential fallback.

Settings and onboarding show deployment-owned readiness metadata rather than a
password field. The API never returns client-secret values, and submitting a
removed secret field to ordinary authentication PATCH is rejected. The retired
internal credential-readback route is no longer available. The BFF obtains
credentials from its own authority at process startup; metadata refresh does not
copy credentials from the API.

Configured status means the selected reference resolved, not that sign-in or all
replicas have been verified. If it is unconfigured, unavailable, unauthorized or
invalid, repair that selected authority/reference, restart affected processes,
reload the settings and verify a fresh sign-in. Do not broaden machine-identity
access or copy the credential into application settings as a workaround. Existing
legacy settings/bindings are not deleted by this configuration change; retain
them until the controlled maintenance cutover authorizes exact cleanup.

During a coordinated replacement, verify fresh sign-in and provider-token refresh
on every replacement replica. Stop each retired process through the deployment
manager, let its in-flight requests drain and confirm that its exact process
instance has terminated. A healthy replacement or a shutdown message does not
prove the old process is gone. Submit the old-process, writer and session fence
only after that inventory has been independently checked; legacy cleanup is a
separate authorized maintenance operation.

Once replacement membership and all three fences are accepted, follow the
receipt's `inspect-authentication-credential-cleanup` link. Its inventory lists
only legacy row IDs and logical keys, not credential contents or provider paths.
Review it before following `cleanup-authentication-credentials`. Supply the
operation and deployment IDs, both inspected stamps, and complete
`approvedSettingIds` and `approvedBindingIds` arrays; use an empty array when that
inventory is empty. Do not add IDs from another operation or settings screen.
Changed, missing or extra rows conflict without cleanup; inspect again rather
than widening the request.

Cleanup atomically removes only approved legacy settings and noncanonical
unqualified instance bindings, then retains exact row counts. Valid runtime
references, tenant/qualified bindings and infrastructure secrets are preserved.
Cancellation restores the rows and receipt together. Recover a lost response by
retrying the same operation: a committed receipt returns counts without another
deletion. Cleanup never rotates or deletes external secrets. Application writes
of retired credentials are rejected, but this does not revoke raw database
privileges or stop an obsolete executable; verify those fences independently.

## Runtime Behavior

The browser receives an encrypted HttpOnly BFF cookie. Provider access tokens,
OAuth session material, and platform bearer tokens remain server-side.

In AT Protocol-only mode:

- `/auth/providers` advertises only the ready AT Protocol handle flow;
- the login page opens the handle field immediately;
- Local Identity login and registration fail closed;
- unlinked verified DIDs are provisioned without a local password;
- repeated or concurrent first login converges on one account.

Supported-provider sessions continue under the provider that issued them until normal
expiry. Changing the primary provider controls new sign-in admission; it does
not reinterpret an existing cookie as a different authority.

## Email Verification Is Explicit

A successful provider sign-in does not by itself verify an email address.
ISLAMU Event records provider verification only when the authenticated identity
explicitly supplies `email_verified=true`. Missing, malformed, and false claims
remain unverified, including Google identities brokered through Keycloak. Configure the provider's
claim mapping if applications need its verified-mailbox evidence; do not replace
missing evidence with a blanket verified default.

AT Protocol identities without an email address remain valid passwordless
identities. Event's outbound-email setting does not change provider verification
or take over the provider's recovery workflow.

## Switching Providers Safely

Use **Administration -> Instance Settings -> Authentication and Authorization
Providers**. The selector offers Local Identity, Keycloak, and AT Protocol.

Before switching:

- confirm the current administrator already has an exact account binding for
  the target provider;
- keep the target provider healthy and reachable;
- do not disable the only provider linked to the current administrator;
- keep AT Protocol enabled while it is primary.

The server performs the authoritative self-lockout check. The confirmation
dialog is guidance, not authorization.

## Break-Glass Recovery

If every interactive administrator path is lost but the target DID is already
linked, follow
[Lost Instance Administrator Access](troubleshooting-and-health.md#recipe-7-lost-instance-administrator-access).
The recovery tool does not create accounts, resolve handles, change onboarding
state, or grant tenant authority.

## Related

- [Environment Variables](environment-variables.md)
- [Troubleshooting & Operational Health](troubleshooting-and-health.md)
- [First-Run Administration](../administration-and-branding/admin-guide.md)
