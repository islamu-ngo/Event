ABOUTME: Contributor guide for the Blazor BFF host and client application boundaries.
ABOUTME: Keeps token handling, proxying, render policy, service state, and client generation source-grounded.

# Blazor Frontend Architecture

> **Audience:** Contributors | Frontend | AI agents
> **Status:** Implemented
> **Owner:** Frontend
> **Last Verified:** 2026-08-15
> **Source Anchors:** `Explore.Blazor/Program.cs`, `Explore.Blazor/Hosting/`, `Explore.Blazor/Extensions/`, `Explore.Blazor/Services/InProcessEventApiTransport.cs`, `Event.Standalone/Program.cs`, `Event.Standalone/Middleware/CombinedApiBridgeMiddleware.cs`, `Event.Web.BffHosting/Security/EventBffRequestEnricher.cs`, `Explore.Blazor/Components/ControlPlane/`, `Explore.Blazor.Client/Explore.Blazor.Client.csproj`, `Explore.Blazor.Client/Components/Discovery/`, `Explore.Blazor.Client/Services/`, `Explore.Blazor.Client/Services/EventPromotionService.cs`, `Explore.Blazor.Client/Services/RegistrationOrderService.cs`, `Explore.Blazor.Client/Layout/`, `Explore.Blazor.Client/Pages/Studio/StudioEventPromotions.razor`, `Explore.Blazor.Client/Pages/Registration/OrderRecovery.razor`, `Explore.Blazor.Client/Pages/Registration/GuestOrderRecovery.razor`, `Explore.Blazor.Client/Pages/Admin/Instance/`, `docs/RENDER_POLICIES.md`, `docs/DESIGN_SYSTEM.md`

## Scope

### AI client diagnostics and fallback parsing

`AiAssistantClientService` logs fixed failure categories and HTTP status codes,
never API exception objects, response bodies, conversation IDs or run IDs.
User-facing command results remain separate from diagnostic output.

Fallback response parsing accepts at most 65,536 characters with JSON depth 16.
Problem codes must be strings of at most 128 characters; raw problem responses
must be objects with one unambiguous `code` property. Invalid or oversized
fallbacks use the existing status-based failure result rather than exposing
parser failures. Generated API clients and confirmation request contracts are
unchanged by this boundary.

This document is the contributor-facing guide for `Explore.Blazor` and `Explore.Blazor.Client`. It focuses on the BFF trust boundary, proxy behavior, embedded control-plane shell, render-policy consumption, service/state patterns, and generated API client workflow.

Use the specialized docs for deep detail:

| Area | Primary documentation |
|---|---|
| API contract, HAL, idempotency | [API.md](API.md) |
| Task-first API usage | [API_COOKBOOK.md](API_COOKBOOK.md) |
| Auth/security model | [SECURITY_OVERVIEW.md](SECURITY_OVERVIEW.md) |
| Render policy and public SEO behavior | [RENDER_POLICIES.md](RENDER_POLICIES.md) |
| Design tokens, wrappers, CSS layers | [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md) |
| Accessibility rules | [ACCESSIBILITY.md](ACCESSIBILITY.md) |
| Localization stack | [LOCALIZATION.md](LOCALIZATION.md) |

## Private Authored Learning

`LearningHub` and `LearningPractice` register in the existing `Routes` catalog
as authenticated, noncached `/learning` and `/learning/demo/:practiceId`.
`RouteConfigurationPathBase` retains prefix ownership; the authentication guard
uses a base-relative login destination with the original escaped return URL.
The practice page reads the current identifier from `RouterStateService` during
parameter updates, following the established routed-page contract rather than
assuming Blazouter populates a Razor route parameter.

Both pages begin private reads only after interactive rendering. Components
consume `ILearningClientService`, with one scoped `LearningClientService`
implementation registered in DI. The facade uses generated `ILearningClient` through the existing
BFF boundary, snapshots tenant/account/self-or-managed-actor context and
invalidates pending work on authentication, current-user, actor or tenant changes.
Cancelled transports are not assumed to stop: generation and scope checks fence
late reads, writes and post-write refreshes. Disposal clears private state.
Static rendering contains no practice data or private transfer state.

The hub consumes the six current server-authored recipes. The practice surface
renders their choices, confirmation, result and reset/clear states without
mounting Studio or initializing live AI. Received HAL relations alone expose
actions; capability booleans are not grants. A mutation advances the display
only after a valid private receipt and fresh context/practice HAL reads.
An uncertain or unconfirmed save requires explicit reload before resubmission.
Completion notifications may synchronously replace scope, so success is checked
again after notification before returning a practice identifier or applied flag.

Mounted component and framework-static-rendering checks cover these boundaries.
Actual-host keyboard, screen-reader, theme, RTL and viewport assurance remains
part of programme exit, not a claim supplied by those tests. The backend
contracts and erasure rules remain in [CONTEXTUAL_LEARNING.md](CONTEXTUAL_LEARNING.md).

### Contextual Tour Presentation

GuideFlow 1.0.1 is a rendering dependency of the client, with its packaged
stylesheet/module referenced by the server document. One scoped coordinator
owns server-plan/claim/progress transitions; one mounted host owns presentation.
The target registry contains actual post-render element references from the
shell, Studio, event navigation and shared normal-AI rail, not synthetic cards
or guessed selectors. Context generations and owner disposal remove stale
targets. Existing dialogs and edited/saving content defer optional guidance.

The workspace rail reports its rendered navigation element to the layout through
an `ElementRendered` callback. The layout publishes that same element under the
existing shell target identity. A wrapper around a fixed-position rail has no
layout height and is not a valid spotlight target.

A current HAL `tour-plan` relation gates both plan reads and renderer mounting.
Server-derived due-family observations can produce a fresh invitation read;
they never acquire a claim automatically. Explicit Start claims, accepted
semantic receipts advance Next, and explicit skip/snooze use the original
current source. Help replay fetches a fresh plan before starting. Renderer
local storage is disabled. Uncertain writes are not replayed, and old outcomes
never use replacement tenant headers.

The authenticated interactive layout resolves its tenant before loading private
learning. Anonymous/static rendering retains public Help without initializing
the private renderer. Native component and Studio integration tests do not
replace the separate actual-host accessibility/audience gate.

## Guided Instance Administration

`InstanceGettingStartedSection` reads existing onboarding status/journey services;
it groups capability readiness and preflight checks without recreating server
requirements. `InstanceOnboarding` keeps one primary Finish setup action and a
native disclosure for optional site details. Provider state and restart/remediation
information remain visible rather than becoming a configured/not-configured guess.

Local completion transport failure is ambiguous because the transaction may have
committed before the response was lost. The component clears its transient password
and never resubmits. Refresh first attempts the private journey; only when that is
unavailable does it read the public status and accept the exact terminal tuple
`Completed` + `Local`. That tuple renders the sign-in/replacement handoff, advances
the local request generation and deletes BFF-held setup authority. Nonterminal
public status never hydrates private profile, readiness or operation data and never
forgets active setup authority.

`InstanceOperatorIdentityAdminService` loads generated form metadata only when the
identity document advertises `form-options`. Metadata populates native labeled
kind/country selectors; document HAL and revision still own editing. The generated
`HalResourceOfOperatorIdentityFormOptionsDto` is registered in
`AppJsonSerializerContext`, including unknown extension-data round-tripping.

For exact authenticated GET status calls, the server-side
`SetupSecretForwardingHandler` omits setup authority and retains the forwarded
bearer, matching the shared BFF request enricher. Exact GET journey calls retain
both the bearer and independently resolved setup credential: a signed-in
pre-administrator still needs setup authority. The API selects bearer authentication
for that read and independently checks active setup or persisted administrator
authority, so a stale setup cookie cannot replace the ordinary principal after
completion. Credential forwarding is not a setup-lifecycle decision. Anonymous
setup reads and completion writes keep their existing requirements; no token is
exposed to a browser component.

## Project Roles

| Project | Role | Must not own |
|---|---|---|
| `Explore.Blazor` | Server/BFF host: OIDC login, HttpOnly cookie session, Split YARP proxy or Standalone in-process bridge, BFF endpoints, token forwarding, antiforgery, rate limiting. | Raw domain logic or browser token storage. |
| `Explore.Blazor.Client` | Razor UI, pages/components, embedded control-plane pages, scoped UI state, typed service layer, generated API DTO consumption. | API authorization decisions, raw access-token persistence, direct controller logic, or backend contract mirrors. |

The browser never owns access tokens. Interactive UI calls go through the BFF or generated client services; API remains the hard authorization boundary.

## Generated Client Record Ownership

`schemas/openapi_islamu-event.json` and `src/Explore.Blazor.Client/nswag.json` remain the authoritative generated-client inputs. The `GenerateApiClient` MSBuild target runs pinned NSwag 14.6.3, fixes the known `void` response artifact, applies `eng/tools/Explore.GeneratedContracts`, and performs final byte normalization.

Use [RECORD_CONTRACTS.md](RECORD_CONTRACTS.md) when changing record eligibility, mutable exclusions, AOT extension data, or generated-client construction.

- Plain generated response/value contracts are nominal record classes with init-only properties. Construct them with object initializers and create changed snapshots with `with`.
- Protocol input graphs, HAL resources, inherited contracts, `EventApiClient`, exceptions, file wrappers, and the reasoned mutable edit/service inventory remain classes.
- `[JsonExtensionData] AdditionalProperties` remains settable on records because System.Text.Json AOT populates extension data after construction.
- Generated records emit value-free diagnostic text; `ToString()` never enumerates PII, tokens, free text, or other member values.
- Mutable generated class names are explicit in `eng/tools/Explore.GeneratedContracts/mutable-generated-contracts.txt`; adding or removing an entry requires a consuming behavior test.
- Generated output is never hand-edited. Run `dotnet msbuild src/Explore.Blazor.Client/Explore.Blazor.Client.csproj -target:GenerateApiClient -property:Configuration=Release`, then the focused client and architecture tests.

## Hosting Topology: Split and Standalone

`Explore.API`, `Explore.Blazor`, and `Event.Standalone` are the three application composition roots. AppHost defaults `Hosting:Topology` to `Split`; `Hosting:Topology=Standalone` is an explicit opt-in that starts `Event.Standalone`, not a different API contract or authorization model.

| Topology | Composition | Browser `/api/*` path | BFF-to-API typed clients |
|---|---|---|---|
| Split | `Explore.Blazor` and `Explore.API` run as separate hosts. | YARP forwards the request to the API host. | Normal outbound HTTP transport. |
| Standalone | `Event.Standalone` composes the reusable API and Blazor host modules in one process and on one listener. | The Combined bridge dispatches into the existing API pipeline in-process; YARP is not registered and there is no loopback/self-proxy. | `InProcessEventApiHttpMessageHandler` dispatches a synthetic request through the API pipeline. |

The Standalone topology keeps one API endpoint graph: controller routes, API versioning, authentication schemes, authorization, rate limits, and API middleware remain API-owned. The Blazor `Combined` profile omits only Split transport concerns (YARP and remote-API readiness); it retains the BFF, OIDC session, Razor/static assets, SignalR, render policy, antiforgery issuance, and BFF endpoint graph.

`Event.Standalone` owns the combined host's runtime `appsettings*.json` files.
Its publication excludes the referenced API and Blazor executable-root
configuration files before SDK conflict resolution, while retaining their
assemblies and static assets. This resolves `NETSDK1152` through explicit
composition-root ownership, not by suppressing duplicate-output diagnostics.
Split publication still retains each independently hosted application's own
configuration. Secret authority and deployment overrides remain unchanged.
The combined root also references the existing primary database migrations,
Data Protection provider migrations and embedded privacy-authority migrations
directly. SDK build/publish dependency
resolution includes those startup assemblies; publication must not depend on
unrelated projects having already produced binaries in the workspace.
Verify a new publication directory and its dependency manifest, not just DLL
presence in an output reused from earlier builds.

Version and boundary invariants stay fixed across both topologies: `Explore.API` continues to own `/api/*` behavior, including route policy and version parsing from the `Accept` media-type parameter, `?api-version=`, or `X-Api-Version`. Standalone does not add URL-version segments or alternate API policy.

Operationally, AppHost selects Standalone for local topology runs; direct `Event.Standalone` launch profiles remain available for development. `docker-compose.yml` remains Split-only, and no standalone Docker descriptor exists yet; a Standalone topology selection does not set the primary provider to SQLite.

### One-process bridge and cookie-to-API token flow

An authenticated browser request to `/api/*` in Standalone crosses an explicit in-process trust boundary:

1. `CombinedApiBridgeMiddleware` classifies the BFF cookie session. A request without that session continues to the normal API `MultiAuth` selection, so external bearer-token and API-key clients keep their existing behavior.
2. For a valid BFF session, the bridge validates antiforgery for unsafe requests before it forwards anything. It resolves the server-held access token, trusted tenant hint, setup secret, and support-access session through `EventBffRequestEnricher`.
3. Browser-supplied `Authorization`, API-key, setup-secret, tenant, support-access, cookie, and unsafe correlation headers are removed. The bridge adds only the trusted server-derived values.
4. The cookie principal is cleared before the API pipeline runs. The API authenticates the reconstructed bearer token through `MultiAuth`; the BFF cookie is never the API principal.

This cookie-to-API token conversion fails closed: a valid BFF cookie without a usable server-held access token receives `401` (apart from the documented anonymous onboarding/setup paths), rather than falling through as the cookie identity or an attacker-supplied credential.

`InProcessEventApiHttpMessageHandler` is the separate server-side bridge used by generated `IEventApiClient` services in the Combined profile. It creates an isolated HTTP context and service scope, copies HTTP semantics and permitted headers, but does not copy browser cookies, `Host`, or an ambient principal. It is an in-process transport implementation, not permission to bypass API authentication or Application authorization.

The internal base URI uses the HTTPS scheme so that API HTTPS-redirection
middleware does not redirect synthetic requests away from their selected
handlers. Dispatch remains in process; this does not introduce a network hop.

Trusted server-generated batches coordinate at most eight active transport
requests and 32 FIFO waiters. Waiting observes request cancellation; overflow
returns non-cacheable `429` with `Retry-After: 1`. Each acquired transport slot
still enters native `EarlyRequestAdmission`, which remains zero-queue and
enforces its unchanged process, internal and time-window budgets. Transport
coordination does not replay work or cache identity decisions.

The public-experience service retains unavailable public settings and shell
results for its existing five-minute cache interval, returning no stale public
operator identity. Cached consumers therefore do not repeatedly refetch the
same fail-closed result during rendering. Explicit reads, `ResetCache`, and
expiry can obtain fresh public configuration. This cache does not contain
browser-session validation or private action authority.

`MapSelectedStaticAssets` marks identity-independent manifest assets with
`PublicStaticAssetMetadata` and explicit anonymous access in both ordinary and
Assurance selection. For these endpoints only, GET/HEAD requests run with an
anonymous principal and without Cookie/Authorization headers. The BFF boundary
restores the incoming request state afterward and runs before Standalone's
outer authentication as well as Blazor authentication. Host, HTTPS, security
headers and native admission still execute; pages, unknown paths, mutations
and API operations retain their existing authentication requirements.

Local identity validation distinguishes rejection from unavailability.
`BffAdminClaimsTransformation.ValidateLocalSessionAsync` preserves definitive
identity rejection, but translates throttling, server failures, transport errors,
non-caller timeouts and open circuits into `BffSessionAuthorityUnavailableException`.
The HTTP boundary returns a non-cacheable `503` without signing out or revoking
the native ticket. Standalone installs that boundary before its outer
authentication and cookie-to-API bridge. An unavailable circuit activity does
not reach its handler and does not permanently revoke the original circuit;
the next activity must validate afresh. Caller cancellation and definitive
revocation retain their existing behavior. No identity-validity cache or
admission-limit exemption is introduced.

### Antiforgery boundaries and Standalone limits

Both Topology modes issue `XSRF-TOKEN` from the BFF and require unsafe browser API requests to send it as `X-CSRF-TOKEN`. Split performs this check at the BFF proxy boundary; Standalone performs the same check in the Combined bridge before entering the API pipeline. Direct API bearer-token or API-key callers do not have a browser cookie boundary and are not subject to BFF antiforgery.

Standalone couples UI and API availability, deployment, and scaling to one process. Choose Split when independent host scaling, independently deployed failure domains, or a network boundary between BFF and API is required. Combined removes the network hop and YARP proxy diagnostics; it does not relax token secrecy, header sanitation, API authorization, HAL affordance gating, or the requirement to keep browser tokens out of client storage.

The three application composition roots use the same contract: AppHost defaults to Split, while explicit Standalone uses `WithHttpEndpoint(name: "http")` for dynamic/non-guaranteed internal HTTP and explicit HTTPS `https://localhost:7180`; direct `Event.Standalone` launch profiles reserve `http://localhost:5180`. AppHost waits for migration completion and selected infrastructure, then `Event.Standalone` owns Combined startup/readiness once. Revert by selecting Split again; this does not roll back data. Standalone neither changes the SQLite provider choice nor adds `docker-compose.yml`; API routes remain `/api/...` with non-URL API versioning, never `/api/v1/...` (see [the support matrix](ARCHITECTURE.md#hosting-topology)).

## Render Mode Boundary

`Explore.Blazor` may keep its render-policy-controlled public app behavior, including the existing configurable Interactive Server, WebAssembly, or Auto paths documented in [RENDER_POLICIES.md](RENDER_POLICIES.md).

Every host renders the shared `Routes` component with its effective render mode.
Configured administration hosts send root requests to `/settings/instance`.
`AdminSettingsPage` composes `UnifiedAdminSettingsLayout` for instance and tenant
settings; host classification selects navigation, never authority.

Instance-administration UI primitives follow the same MudBlazor, token,
CSS-isolation, and HAL affordance conventions as the rest of the client.

The embedded instance console owns the public tenant-plan workflows. `/admin/instance/plans` creates structured plan drafts and `/admin/instance/plans/{key}` creates or edits version drafts, validates drafts, previews setting diffs, publishes or archives versions with typed confirmation, and clones published versions. Version lifecycle relations live on each `versions[]` resource, never on the root plan. `/admin/instance/tenants/{tenantId}/configuration` switches published plan assignments and applies or rolls them back with typed confirmation; rollback uses the separately returned eligible previous assignment. Every mutation is exposed only from the matching server-emitted HAL relation and matches the resource identifier in the advertised link before rendering or dispatch.

The instance overview provider grid also renders one server-derived
secret-authority card. Its contract is limited to provider name, bounded status,
and remediation code; it never exposes values, binding identifiers, paths, keys,
URLs, or provider diagnostics. No secret mutation control is rendered because the
overview advertises no such HAL action; deployment-owned recovery stays in the
operator runbook.

`GetControlPlaneOverviewQueryHandler` includes the selected Local provider in
the authentication summary before enabled external providers. Its SMTP warning
uses persisted instance settings rather than AppHost environment values;
optional disabled SMTP can remain healthy while the overview reports missing
host or sender configuration.

Domain inventory remains an Event-owned read model. The domain page follows its HAL `settings` or `edit` relation into `/settings/instance?section=domain`; DNS-provider verification and certificate probing are operator-managed because Event does not expose verification, test, or retry endpoints for that resource.

Whole-instance configuration export lives at
`/settings/instance?section=configuration-manifest` in both deployment modes.
The section explains that the file covers instance configuration and all active
tenants, omits secrets and operational/sovereign records, and is bootstrap
configuration rather than a data backup. Overrides and portable download
actions render only from the matching control-plane overview HAL relations.
The tenant settings navigation never exposes this instance-authority action.

## Public Home Discovery Boundary

The server deduplicates canonical identities within each home section. Featured and Upcoming are independent, so carousel assignment cannot remove an imminent event from the chronological Upcoming shelf. Recently Added prefers candidates absent from both, then Featured-only candidates, then Upcoming candidates as needed; the selected cards retain newest-added order. Other shelves retain exclusive earlier-assignment priority. Selection is bounded to 1000 candidates and 10 batches per section. Proven exhaustion is empty/short; timeout, uncertain exhaustion and budget limits are failed states. The browser preserves the server's allowed overlap and does not reallocate cards.

Home responses use `PrivateNoStore`, and public-experience configuration reads are authoritative. One application-controlled `OperationNow` is shared across section and refill occurrence reads; the HTTP model accepts only the public selection context, not this timestamp. Component tests compare assigned identities with the rendered hero, upcoming and card layouts.

`UpcomingEventList` receives the response's `GeneratedAtUtc`. Relative day labels
use the already-public event `Timezone` through the existing `DateTimeHelper`,
while ongoing status uses the matching occurrence's UTC start/end and explicit
open-ended discriminator. The renderer does not sample browser time, assume
UTC for missing timezone metadata, or treat an unspecified end as indefinite.
The matching start time comes before secondary titles and remains available in
the link's accessible name. Metadata wraps, while secondary titles retain their
one-line truncation and short columns do not stretch into empty card positions.

`/home` renders the same discovery composition for anonymous and authenticated visitors unless the existing organization-centric shell branch is authoritative. `HomeDiscoveryExperience` owns one persisted `HomeDiscoveryDto`, so PublicSeo prerendering can hydrate without issuing a duplicate discovery request. The obsolete standalone marketing page has been removed.

`HomeDiscoveryService` is the only client orchestrator for `GET /api/public-experience/home`. It resolves URL context before saved user context, sends only `areaId` and `mode`, and persists only `home_discovery.area_id` and `home_discovery.mode`. Area names and centroids come from the server-owned coarse public area DTO; generic location/address DTOs are not consumed.

Browser geolocation is requested only from the explicit “Use my current location” action. The browser compares the one-shot, low-accuracy result with configured coarse centroids, immediately reduces it to an area ID, and never sends or stores the origin. The BFF `Permissions-Policy` is `geolocation=(self)`; camera, microphone, and payment remain disabled. Online mode preserves the selected area so returning to area discovery does not require another location request.

The composite response owns section truth, ordering, and failure status. An event can correctly appear in both Featured and Upcoming, and Recently Added may repeat it after exhausting higher novelty bands. Online, spotlight and curated shelves remain subject to exclusive allocation. The UI uses the manual `HeroCarousel`, the dedicated link-based `UpcomingEventList`, the production `EventCard` for spotlight and compact rails, and native `EventHorizontalRail`; edit/delete affordances remain HAL-gated. Upcoming returns at most 18 items so responsive layouts can expose one, two, or three six-item columns; other standard sections return at most 10 items. Up to two explicit curated rails are included, each section has a one-second budget, and the full composition has a three-second budget.

## BFF Endpoint Families

BFF endpoints are split by concern in `Explore.Blazor/Extensions/` and wired through the server host.

| Endpoint family | Representative routes | Source |
|---|---|---|
| Authentication | `/auth/challenge`, `/auth/login`, `/auth/signout`, `/auth/status`, `/auth/providers`, `/auth/debug`, `/signin-atproto` | `BffAuthEndpoints.cs` |
| Auth refresh support | `/bff/auth/refresh-schemes`, `/bff/auth/refresh-session`, `/bff/auth/refresh-session/internal` | `BffAuthEndpoints.cs` |
| AT Protocol OAuth publication | `/oauth/client-metadata.json`, `/oauth/jwks.json` | `AtprotoOAuthEndpointExtensions.cs` |
| User/session view | `/bff/me` | `BffPreferenceEndpoints.cs` |
| Preferences and appearance | `/bff/theme`, `/bff/language`, `/bff/direction`, `/bff/ui-themes`, `/bff/appearance/*` | `BffPreferenceEndpoints.cs` |
| White-label manifest | `/manifest.webmanifest` | `BffManifestEndpoints.cs` |
| Configuration manifest export | `/bff/admin/instance/configuration-manifest/export` | `BffConfigurationManifestEndpoints.cs` |
| Setup secret | `GET/POST/DELETE /bff/setup-secret`, `/bff/setup-secret/sync` | `BffSetupSecretEndpoints.cs` |
| Storage upload proxy | `/bff/storage/upload-session`, `/bff/storage/upload-proxy` | `BffStorageEndpoints.cs` |
| Registration provider embed host | `/bff/registration-provider-embed/tenants/{tenantId}/events/{eventId}/workflows/{workflowId}/requirements/{requirementId}/channels/{channelId}/bindings/{bindingId}` | `BffRegistrationProviderEmbedEndpoints.cs` |
| Support access | `/bff/support-access/current`, `/bff/support-access/sessions`, `/bff/support-access/sessions/current/stop`, `/bff/support-access/tenants/{targetTenantId}/sessions`, `/bff/support-access/tenants/{targetTenantId}/sessions/{sessionId}/audit-events`, `/bff/support-access/sessions/{sessionId}/force-stop` | `BffSupportAccessEndpoints.cs` |

Keep new BFF endpoints in the smallest matching extension file. `BffEndpointExtensions.cs` should remain the facade/orchestrator, not a dumping ground for endpoint logic. `AntiforgeryEndpointExtensions.cs` provides `ValidateAntiforgery()` request-token validation filters for state-changing BFF endpoints. The manifest endpoint resolves public-experience branding through the server-side API client and falls back to generic install metadata when branding cannot be read; do not reintroduce a static tenant-branded manifest file.

Configuration-manifest download is an authenticated, safe `GET` through the
fixed same-origin BFF route. Immediately before forwarding, both the client
adapter and BFF reload the control-plane overview and require the exact
`export-configuration-overrides` or `export-configuration-portable` HAL
relation. The BFF never follows a browser-provided URL or HAL href, calls only
the generated authoritative API operation, buffers at most 4 MiB, and accepts only
the exact manifest media type and per-view filename. Responses are `no-store`;
downstream failures preserve safe status codes without forwarding provider
bodies. Access tokens and raw API authority remain server-side.

Registration-provider embeds are BFF-mediated only. The client builds only the same-origin BFF URL from the server lineage; the BFF fetches the launch descriptor from the API, rejects query strings, lineage mismatch, unavailable descriptors, non-embed modes, non-HTTPS targets, and local/private literal hosts, then emits a per-route CSP with exact `frame-src`. The iframe is sandboxed and paired with a new-tab fallback. `RegistrationProviderLaunchState` treats iframe load/navigation as display status only; completion authority is the polled order/requirement status from API/HAL resources.

The Studio integrations route is `/studio/events/{eventId}/integrations`. It renders when the event resource contains `manage-registration-channels` or `view-registration-provider-health`; health-only access hides mutation controls. Connection, origin, binding, mapping, publish, channel, manual-import, poll, retry, and resolve actions are dispatched only through the matching HAL links and checked again by `RegistrationProviderIntegrationService` before the generated client call.

## Proxy, Bridge, And Token Forwarding

There are two related but separate transport paths:

1. **Browser-to-API path** — in Split, `YarpProxyExtensions.cs` proxies `/api/*` calls; in Standalone, `CombinedApiBridgeMiddleware` applies the same enrichment in-process. Both paths:
   - forwards the server-side access token as `Authorization: Bearer ...`,
   - forwards trusted tenant context when route context is available,
   - strips any browser-supplied `X-Setup-Secret` value and forwards only the value returned by `ISetupSecretResolver`,
   - strips browser-supplied `X-Support-Access-*` values and forwards only the BFF-owned support-access session id when an active actor-bound session is stored server-side.
2. **Server-side typed client path** — `HttpClientExtensions.cs` registers outgoing clients with separate handlers:
   - `AccessTokenForwardingHandler`,
   - `TenantHeaderForwardingHandler`,
   - `SetupSecretForwardingHandler`,
   - `SupportAccessForwardingHandler`,
   - `BffCookieForwardingHandler` for self/BFF calls that must preserve cookie/XSRF context.

All server-side handlers use `UseCookies = false` where applicable to avoid pooled `CookieContainer` leakage between requests. The setup-secret handler includes the exact `GET /api/instanceonboarding/journey` read so protected setup authority reaches the site-profile/readiness snapshot. The API authenticates that exact read with the existing SetupSecret scheme, allowing the status policy to materialize `complete-local` on a ready Local journey. This does not authorize other methods or descendant routes; forged and expired setup cookies remain rejected.

## Dedicated Admin Host Classification

Dedicated control-plane hostnames are static BFF configuration, not tenant database routing state. Configure exact hosts or origins under `Bff:AdminHosts`, for example `admin.example.org` or `https://admin.example.org`. Wildcards are invalid because admin hosts must not overlap tenant subdomains or tenant custom domains.

Host classification runs against `HttpContext.Request.Host` after `UseEventBffForwardedHeaders()` applies trusted forwarded headers. The tenant subdomain and custom-domain resolvers skip configured admin hosts, so `admin.example.org` is not resolved as tenant slug `admin` under `example.org` and is not looked up as a tenant-owned custom domain.

Optional admin-host IP allowlisting is configured with `Bff:AdminHostAllowedIpRanges` using exact IP addresses or CIDR ranges, for example `203.0.113.10` or `203.0.113.0/24`. When the allowlist is set, admin-host requests fail closed with `403` if the remote address is missing or outside the configured ranges. Public and tenant hosts are not affected by this allowlist.

Supported now: exact admin-host classification, optional IP/CIDR allowlisting, server-side BFF cookies, and the existing CSP/frame protections. Deferred: per-admin-host cookie domain/name switching, a separate mutation rate-limit policy, and per-admin-host CSP variants. MFA for instance administrators should be enforced by the identity provider policy rather than by browser-side checks.

## Setup Secret Boundary

Setup-secret handling is intentionally BFF-owned:

1. The browser sees only BFF-mediated cookie/session state, not the raw setup-secret persistence model.
2. Setup-secret forwarding uses `ISetupSecretResolver` with this trusted source order: BFF-owned setup handshake/session state, protected BFF-issued setup cookie, then explicit local/development/bootstrap configuration fallback. Inbound request headers are never a setup-secret source.
3. The setup cookie is protected with time-limited ASP.NET Core Data Protection, `HttpOnly`, invalidated by the BFF setup-secret endpoints, and `Secure` outside local development. The cookie and server-side entry use a 30-minute rolling inactivity timeout refreshed by successful status and synchronization calls.
4. `SameSite=Lax` is intentional because onboarding may cross top-level OIDC redirects before the first administrator completes setup.
5. Setup-secret validation is rate-limited at the BFF edge and again at the API edge.
6. Completed Interactive and ConfiguredAdministrator states retain their authoritative Local, Keycloak, or Atproto provider. The BFF admits fresh sign-in for those completed states without reopening setup authority; unknown providers and inconsistent status remain closed.
7. A fresh Local sign-in with server-verified instance-administrator authority and completed setup defaults to `/settings/instance?section=getting-started` instead of loading the public shell. Explicit safe return URLs and non-administrator destinations remain unchanged.
8. Browser-proxied exact `GET /api/instanceonboarding/status` and `GET /api/instanceonboarding/journey` retain the BFF-owned bearer identity when present. Authenticated status omits the setup credential; journey may carry an independently resolved setup credential alongside the bearer. The BFF has no authoritative completion snapshot in this forwarding path and must not infer one from sign-in or roles. On journey, API bearer validation takes precedence and active setup or persisted administrator authority is checked independently ([API contract](API.md#authoritative-instance-onboarding-journey)). After completion a retained setup credential grants nothing: the administrator can still read, but another authenticated account cannot. Browser-supplied authority headers remain stripped.
6. The BFF limiter partitions requests by authenticated user when available, then antiforgery/session cookie state, then IP as the final fallback.

When debugging onboarding, check both BFF setup-secret endpoints and API setup-secret validation rather than adding client-side storage shortcuts.

## Onboarding UI Contract

`/setup` is the dedicated pre-authentication operator gateway and renders through `SetupLayout`, separate from authenticated application/admin navigation. The instance wizard refreshes through one generated journey request, including bootstrap state, profile, provider readiness, identity and preflight. It no longer merges independently timed status, branding, provider and preflight requests. Overlapping refreshes share one task and disposal cancels the request.

The `save-profile` HAL relation exposes the existing profile PATCH operation. A successful save is awaited before one journey refresh; failed saves do not present newly evaluated readiness. Provider navigation skips deployment-managed authorization only when configured and explicitly ready. Failed journey reads discard old actions rather than substitute defaults.

This projection change does not change the authorization page render mode or repair the reported loss of interactivity. Browser reproduction remains a separate evidence gate; no render/navigation root cause has been established.

Contributor rules:

1. The task list and completion state are server-derived. Refresh/retry calls the services again; components do not persist a competing workflow state machine in browser storage.
2. The reusable task component is display-only. It renders server status, warnings, blockers, remediation, and links; it does not calculate authorization, deployment mode, provider readiness, or completion. Completed tasks may retain management links: when the server exposes `manage-authentication`, the configured authentication-provider task opens `/onboarding/auth-provider` before launch and `/settings/instance?section=auth-providers` after launch so operators can diagnose, repair, or reconcile the Keycloak realm.
3. Deployment mode and dedicated BFF admin hosts are read-only deployment facts in this UI. They are not controls or onboarding choices.
4. Blocking preflight items disable launch. Ordinary warnings do not; a server-classified serious warning may expose an explicit acknowledgement control. The completion request remains idempotent and server-guarded.
5. On successful single-tenant launch, follow the server-confirmed events/instance-settings handoff. On multi-tenant platform launch, navigate to `/admin/instance`; do not require or synthesize a tenant. First-tenant creation/onboarding is a separate tenant-scoped flow.
6. All onboarding copy is resolved through `ITranslationService`. Preserve semantic headings, labeled controls, keyboard focus, and live status announcements through the existing accessibility announcer service for validation, refresh, provider verification, preflight, and launch outcomes.
7. Setup-secret authority, platform-admin authority, tenant context, tenant-admin authority, and provider readiness are server decisions. Never derive onboarding actions or handoffs from serialized claims or configured-credential flags; use server status and HAL links. Missing or errored authoritative task/provider state fails closed and must not produce a locally synthesized completion state or management affordance.
8. Access/refresh/provider tokens, setup secrets, provider administrator credentials, and raw provider responses never enter browser storage, browser-facing DTOs, logs, traces, or support diagnostics.
9. Authorization onboarding is one responsive column. Blank deployment intent renders native Local/Cerbos radio controls with Local selected and Cerbos behind a native `<details>` disclosure. Explicit Local and successfully reconciling/ready Cerbos skip the chooser from server status; final Cerbos failure opens a locked remediation view. Endpoint presence alone must not select Cerbos, and the browser must not start automatic verification or policy publication.
10. Authorization-page skipping is independent from authentication management. Deployment-provided Keycloak metadata or secrets never remove the pre-launch provider editor or the post-launch HAL-authorized admin route used for realm creation, diagnosis, repair, reconciliation, and secret rotation.

## Support Access Boundary

Admin support access follows the same BFF-owned trust model as tokens, tenant hints, and setup secrets:

1. Browser code never owns support-access authority claims, tenant role grants, target-tenant tokens, or a durable impersonated identity.
2. `POST /bff/support-access/sessions` starts a session through the API and stores only an opaque active-session reference in `IBffSupportAccessSessionStore`, keyed to the authenticated user and OIDC `sid`.
3. `GET /bff/support-access/current` rechecks the API current-session endpoint and refreshes or clears the BFF store. This lets the shell recover after a refresh without making persisted active sessions ambient authority for ordinary API calls.
4. `POST /bff/support-access/sessions/current/stop` resolves the active owned session from the store or API current-session endpoint, stops it through the API, and clears the BFF store on success.
5. `GET /bff/support-access/tenants/{targetTenantId}/sessions` and `GET /bff/support-access/tenants/{targetTenantId}/sessions/{sessionId}/audit-events` expose bounded history and audit evidence through the same API authorization/HAL pipeline used by the operator console and tenant evidence view.
6. `POST /bff/support-access/sessions/{sessionId}/force-stop` is an antiforgery-protected emergency revocation path. On success it clears the current BFF store entry when the revoked session is the actor's active session.
7. `BffProxyHeaderSanitizer`, YARP transforms, and `SupportAccessForwardingHandler` remove all inbound `X-Support-Access-*` values before adding a trusted `X-Support-Access-Session-Id` from server-side state.
8. The API validates that forwarded session id against persisted support-access state, actor identity, resolved tenant, expiry, mode, and governance settings on each request that asks for support context.
9. Blazor UI affordances still come from BFF-confirmed state and API/HAL `_links`, not from local roles or serialized claims. The global shell banner is a visibility/safety control, not an authorization source.
10. Tenant admins review support-access evidence from tenant settings through `TenantSupportAccessEvidenceSection`. The view is read-only, resolves the current tenant through the tenant onboarding status endpoint, and renders audit drill-in only when a session resource contains the `audit-events` HAL link.

## Dynamic Auth Scheme Management & AT Protocol OAuth

Dynamic authentication scheme management allows the server BFF host (`Explore.Blazor`) to register, configure, update, and remove authentication schemes (Keycloak OIDC, Google SSO, and AT Protocol OAuth) at runtime without requiring an application restart.

### Dynamic Scheme Architecture

1. **`DynamicAuthSchemeManager`**: Implements `IDynamicAuthSchemeManager`. It reads provider settings from API endpoints (`GetInstanceOnboardingAuthProviderConfigurationAsync`) and environment variables (`Keycloak:Authority`, `Google:ClientId`, etc.).
2. **Startup & Setup Hydration**: At initial startup, environment-configured providers are registered first. Post-onboarding configuration or setup secret synchronization calls `RefreshSchemesAsync(setupSecret)` to reload settings from the backend API.
3. **Scheme Registration & Invalidation**: Dynamically updates cached `OpenIdConnectOptions` in `IOptionsMonitorCache<OpenIdConnectOptions>` and manages active schemes in `IAuthenticationSchemeProvider`.
4. **Scheme Refresh Endpoint**: `/bff/auth/refresh-schemes` allows authorized admin workflows or onboarding completion to trigger immediate scheme re-evaluations across the BFF.

### AT Protocol OAuth Boundary

AT Protocol authentication uses a custom authentication handler (`AtprotoAuthenticationHandler`) rather than standard OIDC:

1. **Client Metadata Publication**: `GET /oauth/client-metadata.json` publishes authoritative client metadata (including client ID, HTTPS callback redirect URIs, scope `atproto transition:generic`, grant types `authorization_code` and `refresh_token`, and token auth method `private_key_jwt`).
2. **Public Key Set (JWKS)**: `GET /oauth/jwks.json` serves public keys from `AtprotoClientKeyProvider` for rotation-aware ES256 client assertion signing.
3. **PKCE & DPoP Tokens**: The flow enforces mandatory PKCE (`S256`) and DPoP (Demonstrating Proof-of-Possession) bound access tokens.
4. **Session Persistence & Identity Resolution**: `ApiBackedOAuthStateStore` and `AtprotoTenantSessionHandoffStore` share the private `ApiBackedAtprotoTransientStore`; the BFF has no database reference or alternate transient cache. `ApiBackedOAuthSessionStore` retains durable OAuth-session ownership, and `AtprotoIdentityCache` remains discovery-only.
5. **Browser Correlation**: `AtprotoBrowserProof` protects one fixed-expiry, host-only HTTPS cookie and derives an independent HMAC binding per flow. State/handoff adapters validate recovered origin, tenant and browser binding before candidate-bound consumption. Cross-origin authoritative callbacks issue only opaque handoffs; the destination issues the first-party session cookie after proof validation. Proof is checked again immediately before cookie sign-in.

## Analytics Diagnostic Boundary

Analytics interop failures use operation-specific warning templates and the
exception type only. `AnalyticsInterop` never attaches JavaScript exceptions or
logs event names, distinct identifiers, navigation paths, traits, or bootstrap
arguments. Analytics forwarding and consent behavior are unchanged; diagnostic
redaction applies at the shared interop boundary, including direct callers.

## Auth Diagnostic Boundary

Authentication challenge and OIDC callback failures are intentionally safe by default:

1. Server redirects back to `/login` include only `challengeError=1`, a normalized `errorCode`, and a correlation ID.
2. Raw IdP exception text, token endpoint response bodies, client IDs, client-secret prefixes, client-secret lengths, and `errorDetail` query values are not browser-visible.
3. BFF logs use safe structured fields from `ISafeAuthDiagnosticsPolicy`; provider response bodies and secret-derived metadata stay out of production-path logs.
4. The login page renders a generic failure message and provider choices. It must not render legacy `errorDetail` query values if an old URL is reused.

## BFF Antiforgery Boundary

Cookie-authenticated BFF mutations use a double-submit-style antiforgery contract:

1. `UseAntiforgeryTokenMiddleware` issues a JavaScript-readable `XSRF-TOKEN` cookie on non-static `GET` requests by calling `IAntiforgery.GetAndStoreTokens`. Static assets bypass token issuance so ASP.NET antiforgery does not mark images, scripts, and styles `no-store`.
2. `Program.cs` configures ASP.NET Core antiforgery to validate the `X-CSRF-TOKEN` request header.
3. `BrowserCredentialsMessageHandler` sends browser credentials, and `BffAntiforgeryMessageHandler` adds `X-CSRF-TOKEN` for `POST`, `PUT`, `PATCH`, and `DELETE` requests when the token cookie is present.
4. `BffCookieForwardingHandler` preserves cookie/XSRF context for InteractiveServer self-calls that legitimately call BFF endpoints from the server.
5. Unsafe preference and appearance BFF endpoints must call `.ValidateAntiforgery()`. Missing or invalid tokens return `400` with `Antiforgery validation failed`.
6. Positive protected examples include `/bff/auth/refresh-schemes`, `/bff/auth/refresh-session`, `/bff/support-access/sessions`, `/bff/support-access/sessions/current/stop`, `/bff/support-access/sessions/{sessionId}/force-stop`, `/bff/storage/upload-session`, `/bff/storage/upload-proxy`, and the preference/appearance mutation endpoints.
7. InteractiveServer storage-upload self-calls use a short-lived Data Protection protected `X-ISLAMU-BFF-SELF-CALL` token bound to the method, path, host, and authenticated user so they can pass the same endpoint filter without exposing browser tokens or setup secrets.
8. Documented exceptions are setup-secret bootstrap endpoints and `/bff/auth/refresh-session/internal`; these use separate credentials/authorization constraints because initial setup and server-side onboarding calls cannot reliably satisfy browser antiforgery semantics.

## Authenticated Localization Preference Owner

`/bff/language` and `/bff/direction` persist through the existing authenticated
`PATCH /api/user/appearance` operation before updating culture cookies. The
native command selects the current tenant's owner before constructing its
handler. `HumanSettingsMutationPreparation` binds only the supplied language and
direction effects to the original human subject, credential and physical owner.
The handler uses that prepared attempt instead of opening a second transaction.

Parent-equivalent values remove the user's override. The ordinary writer
validates that choice against its retained System/Tenant image using
`HierarchicalSettingMerge` and `AppearanceSettingGroup`, including canonical
language/direction normalization and parent locks. Acquiring and completing the
same source excludes later parent changes; cache invalidation follows successful
settlement. Theme mode and active profile are outside this intent. This uses the
existing ordinary-settings provider support and grants no additional database
rights.

`AppearanceResolutionService` resolves the same current tenant/user setting group
when reading effective appearance. It overlays only language and direction on the
selected profile, configured preset or fallback theme. Saving a preference and
reading it back therefore use the same hierarchy without replacing theme mode or
the active profile.

Language selection invokes the existing browser BFF mutation bridge, including
its same-origin antiforgery handling, in every interactive render mode. The BFF's
language and ASP.NET culture cookies must reach the browser; an InteractiveServer
HTTP self-call can save the database preference while losing those response
cookies. `LanguageProvider` seeds its first render from the request UI culture
before persisting hydration state, so a prerendered English default cannot replace
the selected request culture during hydration. Once a newer language selection
owns the live UI culture, an earlier initialization cannot overwrite it when
that initialization completes.

## Storage Upload Proxy Boundary

Browser-mediated storage uploads use BFF-owned upload sessions rather than caller-supplied destination URLs:

1. The browser asks `/bff/storage/upload-session` for an upload session. The BFF calls the provider-neutral API upload-session endpoint server-side and stores the approved session metadata in distributed cache.
2. The BFF accepts only exact, parameter-free `image/jpeg`, `image/png`, `image/gif`, or `image/webp` declarations with a matching simple `.jpg`/`.jpeg`, `.png`, `.gif`, or `.webp` file extension.
3. The browser receives an opaque `uploadSessionId` and expiry. It does not receive a raw provider object key, local path, or trusted upload destination.
4. The browser uploads bytes to `/bff/storage/upload-proxy` with `uploadSessionId`, `contentType`, and `file`. The proxy rechecks the form declaration, multipart file declaration, extension, authenticated user, reserved content type, expected size, and consumed state before streaming bytes to the API upload-session content endpoint.
5. `/bff/storage/upload-proxy` rejects SVG, BMP, AVIF, MIME parameters, MIME/extension mismatches, arbitrary HTTPS URLs, local filesystem paths, provider object keys, and presigned-looking values before forwarding.
6. Upload sessions are short-lived, user-bound, content-type-bound, and consumed after successful proxy upload. Both storage BFF endpoints remain protected by authorization and antiforgery validation.
7. Event images, User profile pictures, and Organization logos use this provider-neutral session/proxy path exclusively. Browser code has no direct provider PUT or caller-authored storage-record fallback.
8. The AI composer advertises the same four formats and requires the browser MIME, simple extension, and detected byte signature to agree before base64 encoding. The API remains authoritative for complete raster validation.

The Application boundary and ATProto importer additionally accept AVIF, but AVIF is not part of the current browser/AI chooser contract. Rejecting uploaded SVG does not remove deliberate static SVG presentation assets such as trusted application icons and illustrations; those packaged assets are not user-controlled storage content.

## Auth-State Serialization Boundary

The browser authentication state is intentionally display-only:

1. `Explore.Blazor` configures `AddAuthenticationStateSerialization` with `AuthStateSerializationPolicy.SerializeDisplaySafeClaimsAsync`.
2. Serialized claims are limited to display/name hints: `name`, `preferred_username`, `given_name`, and `family_name`.
3. Serialized claims exclude email, `sub`, `sid`, `ClaimTypes.NameIdentifier`, `internal_user_id`, tenant identifiers, roles, permissions, admin claims, tokens, and any action-authority claims.
4. UI authorization, tenancy, feature access, and action affordances must come from BFF status endpoints, API/HAL `_links`, or other server-confirmed service responses.
5. Browser claim checks are not an authority source. If a UI action needs authority metadata and no HAL/status contract exists, record the missing affordance instead of synthesizing it from roles or cached claims.

## API Client Generation

`Explore.Blazor.Client/Explore.Blazor.Client.csproj` runs the NSwag generation target before `CoreCompile`:

1. API DTO/controller contract changes are made first.
2. The API build refreshes the checked-in build-time OpenAPI contract at `schemas/openapi_islamu-event.json`.
3. The Blazor client build regenerates `Explore.Blazor.Client/Clients/EventApiClient.g.cs`.
4. Pages/components consume application services, not `EventApiClient` directly.

Generated DTOs preserve HAL `_links` through extension data. Per-resource UI affordances must be gated by HAL links from the API, not by duplicating role checks in Razor components. Admin authorization-provider setup/sync UI surfaces server-confirmed status, sync, and manual-package download affordances; deployment-managed retry refreshes the authoritative DTO after the server completes reconciliation, and the browser never owns Cerbos Admin API credentials or access tokens.

`EventApiClient.g.cs` and every NSwag DTO remain generated classes; correct the API/OpenAPI source and rerun `GenerateApiClient` rather than patching generated output or wrapping it solely to obtain record syntax. Handwritten immutable presentation results, filters, and persistence snapshots may be sealed records. Forms, edit models, component/service identity state, auth/PII hydration state, and framework-deserialized BFF payloads remain classes when their lifecycle is mutable.

Local record state is only shallowly immutable. Snapshot constructors or `init` members copy mutable input collections when later caller mutation would violate the published state; member-list results expose defensive `IReadOnlyList<T>` snapshots and upload bytes expose copied `ReadOnlyMemory<byte>` without changing base64 JSON behavior. Record equality still compares collection members by their own equality semantics. `AppJsonSerializerContext` registers only local/browser-safe contracts actually used by AOT paths. Provider credential contracts are not registered, and local-storage round trips use the source-generated options.

### Localization Admin Service Boundary

Localization administration in `Explore.Blazor.Client` goes through
`ILocalizationAdminService` and the BFF/API proxy path. The client can request
configuration, test provider connectivity, rotate/write-only TMS secrets through
server endpoints, export from TMS, and import/export static bundles. It never
calls Tolgee/Weblate directly and never receives plaintext TMS API keys.

Static bundle import/export service methods are client hooks over
`/api/admin/localization/bundle`; UI components should keep raw bundle JSON out
of logs/snackbars and rely on the service result message for safe feedback.

### Webhook Management UI

Webhook management uses generated API clients plus client service wrappers. Components must preserve API HAL resources and render create/update/delete/test/retry/rotate/open-portal actions only when the matching `_links` relation is present.

LocalProvider endpoint management is handled in ISLAMU Event. Svix advanced endpoint management is delegated to the backend-generated App Portal route, exposed in the UI only when the API emits the provider portal affordance. The browser never receives the Svix API token, endpoint signing secrets, secret refs, raw payload JSON, or full delivery response bodies.

### Registration Client Outcome Handling

Registration components consume `IEventRegistrationService` and shared workflow helpers rather than calling `EventApiClient` directly. The generated create-registration client contract still returns `BaseCommandResponseOfGuid`; no NSwag regeneration is required when only the server message semantics change and the response shape stays stable.

Blazor registration flows must classify that command response through `EventListRegistrationWorkflow.ResolveOutcome` so the modal, event list, and preview workspace share the same user-facing states:

1. `Confirmed` for normal successful create responses.
2. `Waitlisted` when the API reports that one or more selected sessions were waitlisted.
3. `AlreadyRegistered` when an idempotent repeat submit returns the existing registration.
4. `Failed` for safe service-layer failures.

`EventRegistrationService` converts generated-client `ApiException` values into bounded `FailureCode`, `Message`, and `Errors` values. Components should display those safe messages and log exceptions with structured context; they must not show raw exception text, provider response bodies, database details, bearer-token errors, or generated-client stack details. Public event detail, list, preview, and sidebar surfaces render native participation only from `start-registration` or `sign-in-to-register`, and external participation only from `external-registration`. The sign-in relation reuses the existing login interception; it does not add an API login route. They never infer an action from participation mode, roles, claims, or a raw DTO URL.

Studio participation configuration lives at `/studio/events/{eventId}/registration`. Both the sidebar entry and direct route fail closed unless the event resource contains `configure-participation`. The editor preserves the participation resource's own concurrency stamp, submits through `IEventService`, and keeps dependent mode, obligation, identity-access, and recovery choices within the Domain-valid combinations. Attendee-facing participation links never authorize the Studio route.

Create Event collects participation handling explicitly and defaults only to `INFORMATION_ONLY + NOT_APPLICABLE`. Registration policy remains an independent scope/admission choice and never implies platform-managed, guest, or recovery behavior.

### Studio Promotions And Checkout

Studio promotion management lives at `/studio/events/{eventId}/promotions`. The event shell exposes the section only when the event resource has `create-promotion` and identifies a ticket-catalog version. The loaded promotion collection must independently advertise `create-promotion`; each item must independently advertise `revise-promotion`, `publish`, `revoke`, or `rotate-promotion-code` before the matching control is rendered or dispatched. Revoke sends no caller-selected effective timestamp; the server owns the immediate decision time. Status, roles, claims, and local booleans never substitute for those exact relations.

`StudioEventPromotions` calls `IEventPromotionService`; `EventPromotionService` is the only promotion-specific wrapper over the NSwag-generated `IEventApiClient`. Management reads contain masked display labels, not lookup digests or internal code identifiers. Create and code-rotation responses reveal the organizer-entered plaintext code once so it can be copied. The component clears that value and all code inputs on acknowledgement, event/catalog identity change, mutation failure, and disposal; subsequent reads continue to show only the masked label.

Authenticated and guest checkout recovery use the same server-authored order state but different transport authority. `/registration/events/{eventId}/orders/{orderId}` uses the BFF-held authenticated session. `/registration/guest/events/{eventId}/orders/{orderId}` requires the opaque capability captured from `X-Registration-Order-Capability` at guest-order creation and kept only in the scoped `IGuestRegistrationOrderCapabilityStore`; the generated client sends it on guest operations. Neither page stores bearer tokens or capabilities in browser storage, logs them, or derives guest authority from route IDs.

Both recovery pages call `IRegistrationOrderService`, clear the entered code as soon as an apply request starts, and render apply/remove/finalize controls only from `apply-promotion`, `remove-promotion`, and `finalize`. They display the server-calculated pre-discount organizer amount, promotion discount, post-discount organizer amount, platform fee, voluntary contribution, and final total as separate fields. A zero-due order can finalize when the server emits `finalize`.

The Phase 18 attendee recovery UI consumes `start-payment`, `payment-status`, `checkout-redirect`, and `retry-payment` only through `IRegistrationOrderService`. Each explicit start or retry generates a fresh UUIDv7 idempotency key; guest operations preserve the same-session capability only in scoped memory. `checkout-redirect` is relative so tenant PathBase remains authoritative. `BffClient` imports `bff.js` and executes issue with browser `fetch`, same-origin credentials, the readable antiforgery token, and optional header-only guest capability; it never uses InteractiveServer `BffSelfClient` for the cookie response. Each issue has a UUIDv7 operation ID and JS `AbortController`. A newer issue aborts the previous operation; .NET cancellation and disposal call the JS abort function. `PaymentStatusPanel` rechecks the exact payment/HAL identity before exposing a native `target="_blank" rel="opener"` link to the constant BFF path; preparing the ticket and opening checkout are separate user gestures so popup blocking cannot convert the flow into an untracked failure. The panel consumes the generated contract's exact PascalCase values `Created`, `Processing`, `RequiresAction`, `Unknown`, `Failed`, `Cancelled`, `Succeeded`, and `NeedsReconciliation`. Nonterminal states use one tracked serial polling task with progressive 3/5/10/15-second capped backoff, require the current `payment-status` relation, and stop at the earliest authoritative payment/order expiry. Expiry removes retry/checkout affordances, renders truthful non-success copy, and reloads the order once. Route disposal cancels the tracked task. Focused actionable errors use focus as their sole announcement channel, while nonfocused transitions use the global accessibility announcer without a duplicate local live region. Bounded load, poll, mutation, and browser-bridge failures are rendered without raw exception text or unhandled console errors. Succeeded reloads the order whether it arrives from start/retry, polling, or the first post-return status read. Provider success/cancel callbacks land on `/registration/payment-recovery`, whose copy explicitly does not confirm payment, instructs the user to return to the original registration tab, and offers a typed browser action that focuses the opener and closes the checkout tab; absent/closed openers fail safely with visible guidance and a Browse events fallback. Studio order-list and payment-detail loads both use generation, cancellation, event/order/relation, and disposal guards so prior-event responses cannot overwrite current navigation. Studio loads the bounded status, last-update, and reconciliation projection only when an order advertises `studio-payment-status`, and each order owns a unique heading ID. No provider, account, session, payment, request, customer, or mutation surface is exposed.

A configured `PublicBaseUrl` application subpath becomes the BFF `PathBase`. Relative HAL issue links, constant consume links, and payment-recovery redirects therefore remain under prefixes such as `/events`; the client validates them against `NavigationManager.BaseUri` without falling back to root paths.

The Split BFF stores one-time Checkout targets only in Redis and fails closed when that store is unavailable; ordinary distributed-cache memory fallback does not apply to payment tickets. Combined standalone uses a bounded in-memory store with expiry scavenging. Both profiles validate the same exact Checkout-host allowlist and expose no provider URL to component state.

Promotion loads and mutations are cancellation- and disposal-aware so stale completions cannot replace a newer event/order state. Guest route changes clear the previous order before capability lookup and fail closed when the new event/order tuple has no stored capability. Load/success messages use polite announcements, failures use alert/assertive announcements, and one-time or mutation feedback receives programmatic focus. Scoped styles use design tokens and logical properties so the same structure remains keyboard-visible and RTL-safe.

### Studio Ticket Catalog Management

Studio ticket authoring lives at `/studio/events/{eventId}/tickets`. Navigation and direct-route availability use an OR gate: the event must contain `manage-ticket-types` or `manage-capacity-pools`. The two relations do not imply each other. Ticket-type create/edit/delete controls require ticket authority plus the exact catalog or item HAL relation, while capacity-pool controls require pool authority plus their own exact relation.

`EventTicketCatalogEditor` loads through `IEventTicketingService` and keeps the generated API client behind that scoped service. Catalog lifecycle buttons come from `create-draft`, `clone-draft`, and `publish`; item controls come from `create-type`, `create-pool`, `edit`, and `delete`. Pricing uses integer minor-unit contracts and normalized lookup metadata. The client does not infer authority from roles, event provenance, catalog status alone, or local DTO booleans.

For paid drafts, the editor follows `preflight`, `commercial-disclosures`, `payment-connection`, `start-onboarding`, and `publish` only when each exact relation is present. Preflight is display state, not publish authority: the server repeats it when publishing. Payment connection UI displays only status, merchant country, charge-capability state, requirements state, supported currencies, and readiness timestamp. Starting onboarding navigates only to the returned absolute HTTP(S) URL; return and refresh redirects do not make the UI treat the connection as ready. Instance and tenant Admin policy sections use their policy resource's `edit` relation, display the instance ceiling/effective tenant policy read-only otherwise, and never derive authority from admin claims.

### Instance Monetization Administration

The instance settings layout includes a Monetization section backed by `IPlatformMonetizationService` and the separate `GET|PUT /api/instance/settings/platform-monetization` resource. It displays fee and contribution revisions read-only when HAL omits `edit`, and enables save controls only when that exact relation exists. Fee and contribution defaults remain disabled and zero. Contribution heading, body, and basis-point options come from the API and are not hardcoded client authority or checkout values.

### Community Event Provenance And Claims

`COMMUNITY_REPORTED` provenance is immutable disclosure metadata. `EventCard` renders its "Community reported" badge in every layout outside tenant-configurable card fields, while `EventDetail` and `EventDetailsSidebar` reuse `EventProvenancePanel` for typed DTO facts. The panel may open only sanitized same-origin HAL redirect links in a new tab with opener isolation; it must never render a raw external DTO destination or invent source dates, domains, or verification state.

Correction, unsafe-link reporting, claim submission, and withdrawal remain HAL-driven through `suggest-correction`, `report-external-link`, `claim-event`, and item-level `withdraw-claim`. Fixed reporting intents submit reason `other` with `event_correction_suggestion` or `unsafe_external_link` as the subcategory. The signed-in claimant collection is filtered to the displayed event, but withdrawal visibility comes only from each claim item's `withdraw-claim` link; roles, browser claims, and local claimant-ID comparisons are never authorization sources. Reviewed public actions load through `public-actions`, render only sanitized item-level redirect links, and visibly disclose the DTO-provided destination domain without using the raw destination URL.

### Event Management And Moderation UI

Event detail and profile surfaces are HAL-driven management views:

1. `EventService.GetEventByIdAsync` tries public detail first. If the public route returns `404` for a hidden/moderated event, it falls back to authenticated `GetEventManagementDetailsAsync`; `401`, `403`, and `404` on the management route still fail closed.
2. Actor profile event lists merge public actor events with `GetManagedEventsByActorAsync` results when the current principal is authorized. Managed duplicates win so status and HAL data stay authoritative.
3. Event topbar actions must read link relations from the event DTO. Light moderation uses `moderate-light`, heavy redaction uses `moderate-heavy`, reversible restore uses `unmoderate`, and safe audit history uses `moderation-history`.
4. Event session reads default to the anonymous-safe public program route. Management views pass `includeManagedSessions: true` to `IEventSessionService.GetSessionsByEventAsync` only from a current server-provided HAL management context. That branch reads only the managed collection and returns no sessions on `401`, `403`, or `404`; it never merges or falls back to public program data.
5. The Blazor service exposes explicit `ModerateEventLightAsync`, `ModerateEventHeavyAsync`, and `UnmoderateEventAsync` methods. Do not reintroduce a generic `ModerateEventAsync` compatibility alias; the API contract intentionally split light and heavy semantics.
6. Moderated event cards and sidebars may show a red/error "Moderated" state only after the API returned the authorized management DTO. Public visitors should not receive moderated event data at all.
7. Heavy redaction is destructive and must require explicit user confirmation in UI before calling the API. The API remains authoritative for redaction, deletion, notification, and authorization outcomes.

### Canonical Studio Event Workspace

Studio context loads actor-owned events through `EventRepository.GetEventsByActorWithDetails`.
SQLite orders the first-session instant with the existing offset-aware collation;
tenant/deletion filters, database-side ordering and title/ID tie-breaks remain active.

Initial event creation acquires human-source and discovery enrollment custody
before the privacy or primary transaction begins. It retains those leases through
settlement and receipt reconciliation. Lost connector custody never permits a
replacement lease or replay; transport and reconciliation evidence retain their
known-committed or unknown-outcome classification through cleanup.

Resource management uses the audience collection's `manage-resources` relation
for both Overview actions and direct-route mounting. The event's public
`resources` relation is not management authority. Collection results are
accepted only for the captured current event/context generation. After a
confirmed details save, the editor clears its old resource before reading fresh
authority; denied or non-editable responses cannot revive the form. The saved
receipt and workspace link remain outside that form.

An initial proposal with an unavailable timezone retains its original session
instants and metadata without converting them through a guessed timezone.
Program editing and submission remain blocked until an explicit valid-zone
selection reprojects those instants. Explicit graph days require unique local
dates; duplicate dates return indexed `Days[index].LocalDate` validation before
graph persistence rather than losing an admitted temp-key reference.

Both confirmed Draft and Publish creation outcomes navigate to
`/studio/events/{eventId}`. `Routes.razor` contains the actual Blazouter
`RouteConfig` registrations; page attributes alone do not register these
routes. The root renders `StudioEventOverview`, while `/details` reuses
`EventEdit` for event details and appearance. Persisted session composers live
at `/studio/events/{eventId}/sessions/create` and
`/studio/events/{eventId}/sessions/{sessionId}/edit`, returning to `/schedule`
after saving. `/resources` and `/analytics` are registered contextual modules;
analytics means governed **Answer analytics**, not a general event report.
Creation at `/events/create` and public session detail remain independent.
The old edit/session management URLs, `/event-created/{eventId}` and redundant
`/publication` destination have no aliases.

The Overview consumes current `StudioEventContextState.Event`, the managed
program summary, managed session collection and advertised publish-readiness
contract. Program items and server warnings are rendered by the existing
`EventProgramSummaryView`; each session's own `edit` relation gates its editor
link. Readiness and publication use `publish-readiness` and `publish`, including
the current concurrency stamp. Server HTTP links establish authority; browser
links are explicitly mapped to canonical Studio routes. Public program links
do not authorize a managed read, and failed managed reads never substitute a
public program.

`StudioEventShell` subscribes to context changes and reads the current resource
instead of retaining a local DTO. Force reload and auth invalidation clear old
authority immediately. Generation-keyed Overview, resources and analytics
content is disposed when that authority changes. Overview sub-loads and publish
callbacks compare the captured event and generation before accepting results;
analytics additionally fences form/version requests. Cancellation bounds
component lifetime but does not replace generation acceptance. The new
Overview and canonical session content use `InteractiveAuto`; the existing
shell is not migrated wholesale.

Creation, event details and persisted session forms use native `NavigationLock`
with browser confirmation for internal transitions. Dirty callbacks cover
fields and local program edits; a confirmed save clears dirty state before
navigation. Disposal removes the native registration. Overlapping
confirmations use the navigation cancellation token, so an obsolete response
cannot authorize a later destination. External `beforeunload` confirmation is
advisory and browser-controlled, not a guarantee against process termination.
Routed tests consume the actual `RouteConfig` list and subscribe to render
signals before transitions and controlled completion; native interception
must be verified by the current-binary test gate.

A confirmed save remains saved even when destination navigation fails. The
page presents a workspace link and does not create again. An unknown creation
outcome remains a separate retained-input state requiring authoritative
reconciliation. All events returns to the existing actor-scoped list without
inventing new portfolio filters or changing active actor selection.

### Inline Event Program Preparation

`CreateEvent` owns the complete local program. Its existing
`ScheduleTimelineComposer` renders scheduled and unscheduled rows and offers
keyboard-operable edit, duplicate, remove and move actions.
Move callbacks identify the adjacent local row within the displayed day group,
not a direction in the flat list. The parent swaps those identities only when
their local day matches, preserving dated and unscheduled group boundaries.
`EventSessionForm` edits an isolated `SessionEditorModel` copy inline. Save replaces the row with
the same local identity; Save and add another starts an empty editor; Cancel
discards the copy. Duplicates receive distinct local identities and graph temp
keys. None of these operations saves a parent, writes a persisted session or
navigates.

An optional generated `CreateEventDraftRequestDto` initialization input is
captured once into local parent and session state. Source, AI proposal and
template-associated rows retain their day/room/location temp references,
kind, slug, image, template, languages, speakers and Islamic metadata. This
initialization is not another AI confirmation or execution authority. Changing
the event's property template does not erase session template metadata.

`CreateEventProgramMapper` is the single submission mapper for both Draft and
Publish. It snapshots the generated parent graph through the existing AOT
`AppJsonSerializerContext`, clones each row and its mutable metadata, and emits
the full generated `Sessions` collection with explicit list-order values.
Collections are read-only and the submitted graph shares no mutable edit state.
The generated transport input remains the existing protocol class, not a new
public DTO. The component does not mutate or replay the submitted snapshot.

Title-only rows retain null schedules. Drafts may have no rows or a mixture of
scheduled and unscheduled rows; publishing checks every prepared row rather
than selecting a scheduled subset. Fixed schedules require both instants and
a later end. Open-ended schedules retain a start without an end. Start and end
dates are separate, so an overnight interval does not depend on implicit
rollover. Incomplete date/time pairs stay in the open editor with an error.
All wall times are converted in the event timezone at submit, including after
a timezone change. `DateTimeHelper` rejects nonexistent or newly ambiguous
times, and preserves an unchanged saved ambiguous occurrence's offset.
Persisted CreateSession/EditSession use the same end-date callbacks and pass
their selected end date into the existing mapper.
Their start-date callbacks shift an existing end date by the same whole-day
interval, preserving explicit overnight duration when moving an item. Changing
the end date remains an independent edit.

The submission guard runs before form reset or validation, so a pending
request cannot be replaced by another native form submission. A definite
rejection keeps parent fields, local rows and indexed server errors available
for correction. A missing response, unexpected server failure or post-send
cancellation is an unknown save outcome: input remains, and this page disables
creation rather than assuming rollback or automatically replaying. The
existing managed-event list opens separately for authoritative reconciliation;
there is no local reset or guessed verification that re-enables creation.

A confirmed event ID is recorded before navigating. If navigation fails, the
page still reports a saved event and exposes the existing destination link;
another create is blocked. Both draft and published saves enter that event's
canonical Studio Overview at `/studio/events/{eventId}`. The standalone
EventCreated destination has been removed. Local keys and navigation links grant no
server permission; existing provenance, native authorization and HAL
affordances remain authoritative.

### AI Assistant Client Surface

The product assistant follows the same BFF and service-layer boundary:

1. Razor components use `IAiAssistantClientService`, not `IEventApiClient` directly.
2. `AiAssistantClientService` calls generated API client methods through the BFF/YARP path and returns safe command results or HAL resources.
3. `AiAssistantConversationState` owns selected conversation, reference search results, selected references, loading/error state, and HAL affordance helpers.
4. Confirm/Reject proposal buttons are rendered only when the proposed action has `confirm-action` / `reject-action` links.
5. Reference event affordances are rendered only when the reference HAL resource has an `event` link.
6. AI run progress uses polling through the run-status endpoint; no Blazor streaming transport is active for assistant runs.
7. Browser code must not display or log raw provider payloads, full prompt content, API keys, endpoint URLs, model secrets, or local authorization claims.

### Notification Preference Matrix

Notification preference UI consumes the generated API client through `INotificationService` and renders the reusable `Components/Notifications/NotificationPreferenceMatrix` component.

1. `/settings/personal/notifications` renders the focused current-user matrix; `/settings/personal` includes it in searchable View all.
2. Organization and group profile pages render scoped notification-preference tabs using the same component with organization or group scope ids.
3. Save and global-mute controls render only when the HAL resource includes `save` and `set-mute` links. Components must not inspect roles or claims to decide whether preference cells are editable.
4. The matrix sends only generated DTOs through the service layer; Razor components do not call `EventApiClient` directly.
5. The component announces load, save, mute, and error states through the accessibility announcer service and uses scoped CSS with logical properties.
6. Current-user settings render `WebPushSubscriptionPanel` only when the matrix includes the `push` channel. Enrollment is gated by the `subscribe-web-push` HAL relation; unsubscribe is gated by the subscription resource's `unsubscribe` relation.
7. `IWebPushBrowserInterop` loads `/js/web-push.js`. `Notification.requestPermission()` and `PushManager.subscribe()` run only from the explicit Enable action, never during page load or component initialization.
8. `/push-service-worker.js` suppresses OS popups while an app window is visible, posts a refresh message to the notification bell, replaces displayed notifications by tag, summarizes excessive visible entries, and focuses an existing same-origin window on click.
9. `INotificationService.GetVapidPublicKeyAsync()` calls the NSwag-generated `GetVapidPublicKeyAsync()` operation through the BFF's exact `/vapid-public-key` proxy route. Browser code receives only the plain-text public key; access tokens and the VAPID private key remain behind the BFF/API boundary.
10. Notification polling originates in `/js/notification-refresh.js` and invokes `NotificationRefreshStreamClient.HandleNotificationPoll`. Server-side timer callbacks must not issue tenant-scoped requests outside inbound circuit activity. Refresh callbacks are serialized and stop with the component's browser lifecycle.
11. `ETagMiddleware` bypasses response capture for endpoints declaring `text/event-stream`. The initial notification event must reach the client while the stream remains open; waiting for stream completion buffers it indefinitely.

## Render And Public Experience

Route rendering decisions are governed by runtime policy services and documented in [RENDER_POLICIES.md](RENDER_POLICIES.md). In Blazor code, the important contributor rules are:

1. Do not hardcode server/static/interactive route behavior in components.
2. Use `RuntimeRenderPolicyService` and the public-experience services instead of duplicating route-group logic.
3. `PublicExperienceService` caches public experience settings and shell data client-side for five minutes.
4. Tenant public-experience settings are source data; component code should treat them as inputs and degrade safely when optional sections are absent.

The broader hierarchical settings cascade belongs in configuration/render-policy docs, not in component code.

## Service And State Patterns

Pages should stay thin. They call scoped services that encapsulate generated-client calls, mapping, and UI-friendly error handling.

`LocalAccountRecovery` resolves authenticated account actions through the injected
`IUserService.GetCurrentUserResourceAsync` read, which delegates to the registered
generated client without the profile service's auto-sync behavior. Its InteractiveServer circuit cannot
use a cookie-only browser fetch to authenticate directly to `/api/user` in
Standalone. The returned HAL links still exclusively control available actions;
public discovery and credential submission retain their existing BFF boundaries.

Use URL/query state for filters and pagination whenever it represents navigable state. Use scoped services for cross-component UI state only when URL state is insufficient.

Source-grounded examples:

| Pattern | Examples |
|---|---|
| Layout/shell state | `DockLayoutState`, `UiShellState`, `MainLayout.razor.cs`, `WorkspaceNavigationHost.razor.cs`, `Workspaces/EventsWorkspaceNavigation.razor.cs` |
| AI assistant state & client service | `AiAssistantState`, `AiAssistantConversationState`, `IAiAssistantClientService`, `AiAssistantClientService` |
| Control plane & admin settings | `InstanceOnboardingService`, `TenantPublicExperienceAdminService`, `TenantBrandingSettingsAdminService`, `AtprotoFederationSettingsService`, `CustomPropertyAdminService`, `FooterAdminService`, `ListmonkIntegrationSettingsService`, `TenantStorageSettingsAdminService` |
| Support access management | `SupportAccessClientService`, `SupportAccessConsoleSection.razor`, `TenantSupportAccessEvidenceSection.razor` |
| Localization & accessibility | `LocalizationAdminService`, `TranslationService`, `LanguagePreferenceService`, `AccessibilityAnnouncerService`, `AccessibilityFocusService` |
| Image storage & upload handling | `ImageUploadClient`, `ImageStorageService`, `ImageFileReaderService`, `ImagePreviewService` |
| Web push & interop | `NotificationService`, `WebPushBrowserInterop`, `BrowserActionInterop`, `AnalyticsInterop`, `CookieConsentInterop` |
| Cross-component event bridge | `CookieConsentStateService`, `AppearanceState`, `TenantNavLinksState` |
| Public-experience & lookup cache | `PublicExperienceService`, `HomeDiscoveryService`, `LookupCacheService` |
| Render & routing decisions | `RuntimeRenderPolicyService`, `StartupRoutingService` |

Keep component lifecycle async and cancellation-aware for long-running loads. UI authorization is for affordance and navigation clarity only; API authorization remains authoritative.

### Local identity administration facade contract

Interface injection remains the default for application services. The approved concrete exception is exactly `Explore.Blazor.Client.Services.InstanceAdmin.LocalIdentityAdministrationService`, injected only by `UnifiedAdminSettingsLayout` in `Pages.Admin.Components` and `LocalAccountsSection` in `Pages.Admin.Instance.Components`. This is a generated-client facade, not a framework type, state container, or interop adapter. Other concrete services and additional consumers do not inherit this permission, even if they have the same short name or an identical dependency shape. No additional interface is required for this facade.

- `AddSharedApplicationServices` registers the sealed facade directly once, unkeyed and scoped. Singleton, transient, factory, keyed, or duplicate registrations do not satisfy this contract.
- Its only retained fields are private readonly references to `ILocalIdentityAdministrationClient` and `IInstanceOverviewService`. No other instance or static fields are allowed: credentials, response DTOs, tasks, delegates, collections, or other per-call state must not survive in the facade. It has no state-bearing base class or storage/cache dependency.
- Each operation uses native server HAL discovery and the generated client. Reset/reconcile require target-bound HAL and typed subject/operation IDs; links do not become arbitrary transport URLs. Results retain their generated shape, exact operation/subject checks, and Issued-versus-Replayed one-time credential rules. Cancellation is checked after awaited issuance before handing any result back to the component.
- Only the active `LocalAccountsSection` owns transient form and one-time handover state. Dismissal, supersession, cancellation, and disposal clear or invalidate it; a late response cannot populate another interaction or component in the same DI scope. Neither the facade nor shared UI state caches the handover.

`BlazorClientArchitectureTests` Rule 1.04 discovers compiled `[Inject]` properties, including private inherited injections, and recognizes the exact service/consumer types rather than source spellings. Companion tests check the exact two consumers, the real shared registration, and dependency-only field shape. Synthetic probes reject unrelated or same-name types, additional/inherited consumers, wrong lifetimes, hidden registrations, mutable dependencies, and instance/static credential or response retention. `LocalIdentityAdministrationServiceTests`, `LocalAccountsSectionTests`, and `UnifiedAdminSettingsLayoutTests` exercise native generated transport, HAL gating, and one-time UI behavior; structural recognition does not replace those behavioral checks.

### Guest registration model and interop ownership

`GuestRegistrationStartPhase` and `GuestRegistrationCancellationOutcome` live in the existing `Explore.Blazor.Client.Models` namespace, outside interface-only `Contracts/Services/I*.cs` files. They remain nominal local UI enums, not generated API DTO mirrors or string-based state. Their declaration order and numeric values are unchanged.

`IAnonymousRegistrationChallengeSolver` remains the service contract. Its scoped implementation is `Services/Interop/AnonymousRegistrationChallengeSolver.cs`, the actual adapter to `./js/anonymous-registration-challenge-interop.js`; no pass-through wrapper is needed. `RegistrationOrderService` owns orchestration and consumes numeric progress through that interface. The adapter keeps its bounded solve lifetime, per-call callback/module/worker ownership, and awaited cancellation cleanup in `finally`, before success or failure escapes. Registration components keep their existing cancellation, uncertain-response recovery, and progress behavior.

### Actor profiles and organization evidence

- `/actors/{actorId}` is the only Actor profile page and renders the authoritative
  global Actor detail. There is no separate tenant-contextual browser route;
  tenant-aware consumers use the exact
  `GET /api/actor/by-tenant/{tenantId}/{id}` API lookup when they need approved public local overrides.
- `ActorProfile` obtains data through `IActorService`. It does not inspect roles or claims; subscribe controls come only from item/detail HAL.
- `OrganizationTenantEvidencePanel` is present only when the organization detail HAL contains `legitimacy-evidence`. Upload requires both `prepare-evidence-upload` and `submit-evidence`; item review and protected document actions require `review-evidence` and `document`.
- Browser PDF upload starts through the organization-specific BFF route. The UI never receives or submits the tenant participation storage owner.

### Workspace shell contract

`WorkspaceRegistry` is the compile-time source of authoritative rail order: Events, Studio, AI, then Settings. `AppWorkspaceRail` filters that ordered list using authentication and server-returned `WorkspaceAvailabilityDto`; it does not alphabetize destinations or infer capabilities from claims. The same semantic navigation is CSS-projected to the Xs bottom rail, while `WorkspaceNavigationHost` swaps contextual providers without re-registering the shell dock.

`UiShellState` owns route-derived active workspace, session-only Personal Settings origin, last routes, and revocation fallback. `ShellPreferencesService` restores only server-authorized workspace, actor, and Settings-scope values; authenticated dock state uses server-backed user settings, anonymous state uses tenant-discriminated local storage, and viewport/content-floor projection never persists.

Personal Settings has a separate in-page information architecture. `/settings/personal` is searchable View all and `/settings/personal/{section}` is the focused deep link; one local metadata registry owns section order, labels, keywords, and render types. `SettingsLayout` places `Personal settings sections` before content in the DOM, projects it as a sticky vertical column below the fixed app bar on desktop, and returns it to normal document flow above content below `59.997em`. `SettingsScopeSelector` remains a distinct `Settings scopes` navigation and renders only when the server returned at least one administrative scope.

## Ticket Purchase Governance Boundary

`BffTicketPurchaseEndpoints` owns the same-origin browser boundary:

- `/bff/events/{eventId}/registration-orders/{orderId}/purchase-authority` requires cookie authentication and antiforgery;
- `/bff/events/{eventId}/registration-orders/guest/{orderId}/purchase-authority` requires antiforgery and forwards the opaque order capability from `X-Registration-Order-Capability`;
- both create UUIDv7 idempotency keys server-side, apply a partitioned rate limit, ignore unknown tenant/quantity/policy fields, and return private/no-store responses;
- OAuth bearer tokens remain in the BFF handler chain and never enter browser code.

`TicketPurchaseGovernancePanel` renders only when the order HAL resource includes `reserve-purchase-authority`. Authenticated purchases show the stable account rule. Guest purchases offer verified-contact and name-only modes in a native `fieldset`; name-only mode displays an assertive, order-scoped limitation. Submission goes through `ITicketPurchaseGovernanceService`, not directly to the API, and status changes use a polite live region.

The panel is mounted on authenticated and guest order-recovery pages. Its scoped CSS uses logical properties and existing MudBlazor/design tokens, preserving RTL layout, native focus behavior, keyboard operation, and theme contrast.

## Participant Readiness Boundary

`BffParticipantReadinessEndpoints` exposes one same-origin exact-resource route. Anonymous guest reads forward the opaque order capability in `X-Registration-Order-Capability`; authenticated reads use the BFF cookie/token pipeline. Completion, approval, and revocation require cookie authorization, antiforgery before the dedicated partitioned rate limit, and independent API authorization. No browser request supplies tenant, user, organizer actor, readiness, or lifecycle state.

`ParticipantReadinessPanel` is mounted for each assigned participant in `RegistrationParticipantEditor`. `IParticipantReadinessService` consumes only the PII-minimal generated HAL resource. The panel maps bounded status/support codes through `ITranslationService`, renders complete/approve/revoke controls only when the matching HAL relation exists, disables all actions until the exact asynchronous operation completes, and renders generic errors without exception or private evidence.

Each panel owns assignment-qualified heading and outcome IDs so multiple participants remain valid in one document. Loading and nonfocused transitions use polite status semantics; mutation errors render an assertive focusable outcome before focus moves to it. Scoped CSS uses logical block/inline spacing and border properties for RTL safety.

## Styling, Accessibility, Localization, And Analytics

Do not duplicate the specialized docs in this guide.

| Topic | Blazor-specific rule | Deep doc |
|---|---|---|
| Styling | Use shared wrappers and CSS isolation; avoid ad hoc MudBlazor overrides. | [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md) |
| Accessibility | Preserve semantic labels, keyboard flow, and testable states in components. | [ACCESSIBILITY.md](ACCESSIBILITY.md) |
| Localization | Use `ITranslationService`, `LanguageProvider`, `LanguagePicker`, `MudBlazorLocalizer`, and RTL integration points; do not hardcode onboarding status text. | [LOCALIZATION.md](LOCALIZATION.md) |
| Analytics | `AnalyticsInitializer` owns browser bootstrap and consent-sensitive pageview tracking; server business metrics stay in handlers. | [OPERATIONS.md](OPERATIONS.md) |

## Common Pitfalls

1. Calling `EventApiClient` directly from a Razor component instead of through a UI service.
2. Gating edit/delete buttons with client roles instead of API-emitted HAL links.
3. Storing tokens or setup secrets in browser storage.
4. Adding custom correlation headers where .NET/OpenTelemetry `Activity` flow already handles trace propagation.
5. Updating DTOs without refreshing `schemas/openapi_islamu-event.json` and rebuilding the generated client.
6. Repeating render-policy, design-system, localization, or accessibility reference tables inside Blazor-specific docs.
7. Enabling an AI assistant button without the corresponding HAL link from the API.
8. Reconstructing onboarding tasks, authority, deployment-mode choices, or completion state from claims or browser-local state instead of server status/HAL resources.

## Related Docs

- [API.md](API.md)
- [API_COOKBOOK.md](API_COOKBOOK.md)
- [SECURITY_OVERVIEW.md](SECURITY_OVERVIEW.md)
- [DEPLOYMENT_MODES.md](DEPLOYMENT_MODES.md)
- [SELF_HOSTING.md](SELF_HOSTING.md)
- [RENDER_POLICIES.md](RENDER_POLICIES.md)
- [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md)
- [ACCESSIBILITY.md](ACCESSIBILITY.md)
- [LOCALIZATION.md](LOCALIZATION.md)
- [TROUBLESHOOTING.md](TROUBLESHOOTING.md)
