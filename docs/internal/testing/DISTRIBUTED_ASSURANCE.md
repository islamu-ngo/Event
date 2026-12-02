# Owned distributed assurance

> Audience: maintainers of the AppHost and runtime tests.

For fresh migration, actual-role readiness, original-work recovery and evidence
interpretation, use [native runtime qualification](NATIVE_RUNTIME_QUALIFICATION.md).

`Event.Distributed.IntegrationTests` executes the real AppHost using
`Aspire.Hosting.Testing` 13.4.6 and TUnit. `Harness` tests exercise admission,
directory ownership, concurrent disposal, and cryptographic separation;
discovery creates no application, container, socket, or credential authority.
`Distributed` tests start the selected LocalDefault Split or Standalone graph.
They require migration completion and HTTP readiness on the private operational
listener. The environment is `Assurance`, so production worker registration and
rate limiters retain their normal enabled behavior rather than the `Testing`
environment's substitutions.

## Daemon context isolation

The dedicated daemon handler does not propagate ambient activity headers or
baggage to the privileged Unix API. This is handler-scoped: it does not replace
the global propagator, clear the caller's activity or disable application
tracing. Proxy, cookie, redirect, endpoint and daemon-identity rules remain
unchanged, as do the three-second connect and five-second request bounds.

`SecurityExecutionEvidenceDaemonTransportTests` checks header names on an actual
local Unix peer under a synthetic W3C activity, decodes the response and preserves
the caller activity. Its separate explicit version/info/container/image/image probe checks
read-only acquisition on the selected daemon. Neither proves resource custody,
workload completion, cleanup or registered candidate admission.

## Engine readiness before bounded daemon exchanges

`SelectedDaemon` retains asynchronous Unix connection, HTTP and response-body
operations, a five-second request budget and a three-second connection allowance.
GET retains incremental byte, JSON-depth and duplicate-property bounds.
Cancellation after transmitting a mutation does not establish cleanup success.

A Docker Desktop API proxy can serve version, info and container inventory from
cache while its VM is stopped. Those successful responses do not establish that
the engine can serve image inventory or execute a workload. On October 31, 2026,
the selected runtime log showed image inventory starting the VM at 16:40:19 UTC;
the engine became ready at 16:40:31 UTC, after both five-second probes expired.
This explains that reproduction without attributing it to .NET socket completion.

Establish actual engine readiness separately, before starting assurance requests:
use a bounded read-only uncached inventory operation on the same selected socket.
Record its status, duration and the runtime's startup transition separately from
the subsequent native test results. This prerequisite neither extends the
client's request deadline nor retries a failed mutation. Do not reset the daemon,
change global resource-saving settings, substitute an endpoint or claim that a
cached health response proves readiness. A ready-engine probe still does not
prove resource custody, workload completion or owned cleanup.

## Controlled cleanup child

The configured-resource join retains foreign named-volume conflicts even when
Docker reports an explicitly empty mount `Source` on an exited or dead foreign
container. Such historical rows do not establish owned custody: their volume
names still conflict with declared or retained volumes, and bind mounts on the
same row still undergo canonical-path and overlap checks. Missing, null or
malformed sources, live-container empty sources and owned empty sources remain
rejected. All other mount-parser callers retain the strict canonical-source
contract. Do not prune unrelated containers to make qualification pass.

For a live container whose list response abbreviates a named-volume source,
the parent obtains detailed inspection from the same selected daemon. The
container ID, image ID and complete mount identity set must agree; only an
explicitly empty volume source may be completed from that inspection. The
strict configured-resource parser still requires the physical source, and
foreign volume-name and bind-path conflicts remain disqualifying. Inspection
never turns a foreign container into an owned resource.

`ManagedCleanupChildTests.OwnedFixtureRemainsLiveUntilItsNativeOwnerStopsIt`
is an explicit native diagnostic child, not an assurance journey. It starts
the genuine Split fixture and remains pending until its owning native process
controller stops it. Its bounded cancellation disposes the fixture when a
controller fails to stop the invocation. Ordinary test execution does not
select this child; its `NativeCleanupChild` category is separate from the
registered runtime, browser and load profiles.

A parent cleanup regression must use the child's actual discovered UID and
candidate-qualified assembly inputs. It must observe genuine fixture,
container and mount custody before forcing termination. The intentionally
killed child cannot produce an admitted execution result. The parent must
separately prove exclusive-resource cleanup and preservation of foreign
consumers; merely observing the child's failure proves neither. Do not qualify
modified child sources against a prior candidate or count this helper as a
passing registered case.

The parent diagnostic can select a separate clean checkout through
`ISLAMU_NATIVE_CLEANUP_REPOSITORY` (an absolute repository path). This permits
uncommitted parent regression work without representing dirty child inputs as
the committed candidate. The selected checkout still passes the ordinary
candidate, compiled-input and served-asset checks; the override grants no
admission exception.

Owning-assembly metadata is bounded to 32 MiB. The current native
`Explore.Application.dll` contains 15,332,280 metadata bytes, so the former
8 MiB cap rejected a genuine build before child execution. The larger bound
does not change allowed metadata fields, duplicate rejection, candidate joins
or output-index custody. Regression cases accept a 16 MiB metadata fixture and
reject a 33 MiB fixture; this is build-admission proof, not runtime cleanup proof.

Served package roots may come from owning project references. Admission follows
only the bounded source-declared reference closure. Every traversed project needs
a candidate-tracked lock and an unambiguous matching restore index; package version
and content hash must agree. Roots outside that closure or with ambiguous identity
are rejected. The fingerprint includes each traversed owner's lock and restore
bytes. This proves input provenance, not native execution or resource cleanup.

Native-tool metadata inspection can race the original process exiting. A single
aggregated `managed_metadata_unavailable` is treated as disappearance only after
the original process identity is no longer live. Aggregates from a still-live
process or with independent failures remain errors. Disappearance never qualifies
the tool.

Cached image references use canonical registry/repository/tag or digest keys.
Short Docker Hub names are expanded without changing requested tag or digest
meaning. Equivalent aliases must resolve to the same initial cached image ID;
conflicts fail closed. Native image inspection and original-image membership
checks still run; normalization never pulls, retags or substitutes an image.

Untagged-image cache sentinels (`<none>:<none>` in `RepoTags` and
`<none>@<none>` in `RepoDigests`) grant no selectable reference. Their image IDs
remain in the initial cache inventory. The same sentinel on multiple untagged
images is not an alias conflict; wrong-field or malformed sentinel forms still
fail closed.

The fixture's native inspection parser stores container and image identities as
bare 64-digit hexadecimal hashes. Managed container associations publish the
image as a `sha256:` digest. Formatting belongs at that publication boundary;
association equality compares the published digest. The regression composes
the inspection parser with publication so a manually constructed identity cannot
hide a mismatch. This composition check does not claim native resource cleanup.

## Load-process custody

`K6LoadRunner` launches workload and version probes through the separately staged
`ISLAMU.ReleaseEngineering own-load-process` executable. The test project builds
that executable and copies its complete output into `LoadProcessOwner/`; running
an old test output directory does not rebuild the owner.

The owner requires Linux x64, glibc, procfs child lists, pidfds, non-reaping
`waitid`, and `close_range(CLOEXEC)`. Initialization checks the required behavior.
It becomes a child subreaper in its own disposable process, never in the test
host. Native spawn and exclusive waiting retain each child lifetime until its
pidfd is acquired. Termination uses those descriptors, not numeric process-group
signals. Repeated direct-child adoption covers descendants whose parent exited
or which created a new session.

The controller sends the executable, arguments and explicitly admitted environment
over a bounded private stdin protocol. Workload output cannot inherit that
protocol. Closing the sole stdin lease requests cancellation, including during
startup or controller exit. Cleanup has its own ten-second budget and succeeds
only after kernel `ECHILD` and actual EOF on both workload output pipes.
Primary and cleanup failures remain separate; deadline expiry retains the
runner's cancellation exception contract. Root CPU, RSS and timing measurements
exclude helper startup and descendant cleanup.

The owner cannot guarantee cleanup if it is itself killed with `SIGKILL`.
Process-harness results establish only this lifecycle contract, not application
readiness, offered-load correctness, capacity or final candidate admission.

## Native benchmark compilation

Baseline benchmark launches allow 600 seconds for BenchmarkDotNet's generated
project build. The retained native SDK build completed in 3:00.93 after the
default 120-second attempt timed out without executing any benchmarks. This
allowance changes compilation time only: adaptive measurement settings,
precision, worker provenance and result admission remain unchanged. Smoke
launches retain their existing in-process Dry job. Command-contract tests do
not establish a measured baseline.

The native benchmark failure wrapper emits the first cause's exception type
and stack frames without file information. BenchmarkDotNet validation retains
this wrapper message but can suppress console output from setup. The wrapper
never formats the original exception message or argument values; original
causes remain privately retained. A setup failure is not a measurement or an
admitted result.

## Ownership admission

`TestingResourceIsolation.Admit` runs before dotenv loading and before the Aspire
builder. Both `ISLAMU_TEST_RUN_ID` (32 hexadecimal UUID digits) and
`ISLAMU_TEST_ROOT` (absolute canonical directory ending in that run ID) are
required together. The fixture creates an otherwise empty directory containing
`.islamu-test-owner`, whose entire contents equal the run ID. Admission rejects
symbolic path components, symbolic markers, mismatched markers, populated roots,
interactive profiles, and authority/environment conflicts. An exclusive
`.apphost-claim` creation prevents a second AppHost from claiming that directory.

Admission requires `DOTNET_ENVIRONMENT=Assurance`,
`ASPNETCORE_ENVIRONMENT=Assurance` when supplied, `SECRET_PROVIDER=Environment`,
`SecretProvider__Provider=Environment` when supplied,
`ISLAMU_ASPIRE_MODE=local-default`, and `Hosting__Topology=Split` or `Standalone`.
The default `ISLAMU_TEST_PROFILE=Standard` retains CoLocated identity and the
existing Split/Standalone graphs. `ExternalIdentitySharedBff` requires Split,
External identity, Sqlite, and the exact derived `<owned-root>/identity.sqlite`
filename. Flat identity coordinates are required; canonical aliases may only
repeat those exact values. Other nonempty identity settings, including remote
coordinates and credentials, are rejected. Symbolic stores and symbolic parents
are rejected before resource construction. Explicit profile selection without
ownership, unknown profiles, and undefined fixture enums are rejected.
Erasure remains EmbeddedSqlite, webhook delivery Local, the configuration
manifest Off, and AgentBrowser seeding disabled. These are explicit fixture
inputs, not new ordinary hosting defaults.

The immutable admitted profile is checked again after owned configuration is
rebuilt. The existing BFF configuration is one local `AddBff` function; Standard
calls it once, while the external profile calls it for `explore-blazor` and
`explore-blazor-peer`. Both reference the same real API, migrations, cache, and
selected platform resources. They are separate named project processes, with
their own dynamic HTTP/HTTPS/operations endpoints. Readiness includes the peer.

Before reading application settings, the owned builder discards ambient
configuration providers. It retains the fixture's dedicated in-memory authority
source only when that source carries the matching run ID, plus explicit fixture
arguments and five framework metadata keys: `AppHost:Directory`, `AppHost:Path`,
`AppHost:Sha256`, `DcpPublisher:CliPath`, and `DcpPublisher:RandomizePorts`.
The fixture sets `Aspire:Store:Path` beneath its owned root. Inherited payment,
storage, identity, or credential settings cannot enter the effective application
configuration, including settings placed under a lookalike `TestingEnvironment`
prefix in another provider. Harness cases evaluate the real project environment
callbacks for both topologies with synthetic live-provider canaries.

Every selected named volume receives the `islamu-test-<run-id>-` prefix. Fixed
host ports are removed; Aspire allocates endpoints. Storage and embedded erasure
files are rooted under the owned directory. Repository configuration/policy
mounts remain read-only. Foreign writable binds are rejected. Owned containers
have an explicit process limit because a zero limit through the Podman Docker
API can prevent their first fork.

The fixture disposes its actual `DistributedApplication` before removing its
exact volume names and then its marked directory. It never prunes containers,
resets an interactive database, or removes resources discovered by broad name
search. A failed cleanup is a failure, not a successful test.
Container removal additionally requires both the exact run label and a resource
name from the constructed application. A foreign consumer of an owned volume
causes cleanup to fail and retain the volume and root. Directory components and
the marker are revalidated before store removal and again before deleting the
root. Concurrent callers await one disposal task. Cancellation terminates and
reaps only the fixture's Docker CLI child and drains its output readers;
the actual AppHost execution is observed before store cleanup. In owned mode,
the fixture registers a single-assignment `TestingApplicationExecution` observer.
AppHost gives it the task from its existing `RunAsync()` call and awaits that same
task. A failure requests termination through `IHostApplicationLifetime.StopApplication()`;
the fixture then joins the observed task, with a 30-second startup-failure deadline
and a 60-second cleanup deadline. A missing observation or unsettled execution
retains stores, and creation/stop/disposal errors retain their original causes.
Duplicate observation permanently invalidates completion proof, and AppHost still
awaits its actual execution if attachment fails. A task faulted with an
`OperationCanceledException` remains a failure; only an observed task whose state
is actually Canceled is accepted as completed cancellation.
The testing facade's startup/stop tasks and lifecycle notification tokens alone
are not used as proof that a pending hosted startup callback has finished.

Volume-consumer checks read the selected Unix daemon's unfiltered
`/v1.40/containers/json?all=true` runtime inventory. Container inspection can
retain configured bind paths that differ from daemon runtime paths; it is not
the consumer-location authority. Require HTTP 200 without Content-Range, disable
redirects/cookies/proxy/tracing headers, and bound each response to 4 MiB. Parse two
complete duplicate-free inventories, require equal exact container-ID sets, and
retain the union of their consumers. A membership change permits one fresh
attempt; failures remain attached if complete reobservation does not succeed.
Volume names and canonical overlapping bind paths identify consumers regardless
of whether they are running. The parent accepts explicitly empty foreign volume
sources only with a known Docker state; owned sources still require the separate
exact model/inspection join. Daemon errors do not prove resource absence.

Current verification is incomplete: fresh Split and Standalone runs stop at
`discovery_traversal_source_catalog_drift` during migration. The delayed
host-lifecycle witness now passes: cancellation reaches the real callback,
startup remains pending until its gate is released, and later disposal preserves
both the original resource failure and the injected disposal failure. Actual
build-without-start cleanup also settles execution before removing its root;
missing and duplicate observations retain roots, including a duplicate while
startup is still held. The 34-case Harness passes, including the faulted versus
canceled task controls. A separate healthy-host witness is intended to verify
errors from an actually started service's stop callback. Full readiness, cancelled
application startup, and concurrent healthy application owners remain open gates.
The passing ownership/projection, foreign-volume-consumer, Docker-child
cancellation, and builder-failure checks do not replace those gates.

## Explicit ephemeral authority

Each fixture generates an independent immutable authority snapshot. Aspire's
testing builder injects that snapshot into the AppHost as a test-only bootstrap
provider mock in memory; it is not a new production secret provider. Ordinary
AppHost profiles retain their existing authority selection. Actual child
services explicitly select Environment and receive only their own consumer's
values through resource environment projection. The test process environment
is never mutated. Concurrent owners have different passwords, JWT keys, and
Data Protection key rings. Nothing reads repository dotenv or shared User
Secrets. Credential values are never files, command-line arguments, or evidence.
Within the external profile, the two BFFs normally receive the same generated BFF
ring/admission; the API retains its independent partition. Neither BFF receives
identity database coordinates. The closed `OwnedBffPeerProtection` fixture enum
also admits an independent valid BFF authority for the peer: both providers must
accept their own protected payload and reject the other provider's payload.
That variant changes only the peer's Data Protection input. Both peer variants
use the same dedicated session backend, generated session password, and stable
owner run-ID namespace. Independent owners generate different session credentials
and namespaces; process restart does not change them within an owner. AppHost
supplies the dedicated resource endpoint and owns its labelled, prefixed volume.
The enum can select a wrong partition, generation below the admitted floor, expired
admission, or revoked active key for the peer only. These are fixture fault
inputs, not AppHost configuration hooks. Revocation imports the same owned ring
into the existing ephemeral test repository, invokes real `IKeyManager.RevokeKey`,
and refreshes native ring/admission hashes and inventory without generating a
different active key. The shared authority's default constructor is unchanged.

Existing documented environment keys used are:

- `BFF_SESSION_REDIS_PASSWORD` and `BFF_SESSION_NAMESPACE`; the dedicated session
  resource supplies `BFF_SESSION_REDIS_ENDPOINT`, without sharing API/cache credentials.
  The AppHost derives that endpoint from Aspire's endpoint scheme; Aspire 13 enables
  Redis TLS by default, so the projection resolves to `rediss://…`. The AppHost does
  not duplicate the scheme, and it does not use `UriExpression` because that URI
  embeds the password in user information, which the BFF contract rejects. AppHost
  composition is local-development-only; production API, Blazor, and standalone
  images receive the endpoint from deployment configuration and have no AppHost
  project reference. Ordinary Redis caching remains optional and independent of the
  key-ring design.  `RedisBffTicketStore` selects transport security from the URI scheme and
  fails closed if the endpoint, namespace, or password is missing or malformed; a
  plaintext projection must not be treated as a successful session authority.
  Aspire DCP gives a stopped executable a shorter local budget than the BFF's
  intentional 25-second graceful-shutdown window, so the runtime witness uses the
  terminal `Finished`/`Exited` resource state rather than the command's transient
  success flag. Production deployments retain the 25-second grace period and  do not use AppHost or DCP. When a test deliberately stops and starts the BFF
  session authority, DCP replaces that container with a new native ID. The fixture
  permits that replacement only for the explicitly restarted authority, and only
  while the owner/resource labels, image, volume names and targets, and sole volume
  consumer remain identical; any changed volume binding still fails. The witness
  requires the terminal resource state before starting the BFF again; a bounded
  health probe is supporting unavailability evidence and cannot replace that state.
  It then requires a successful start and a healthy restart to prove recovery.
  The parent witness uses the approved 20-minute allowance because a cold native
  start, BFF restart and authority restart all run within one test. DCP may also remove a test-owned volume concurrently with
  cleanup; an already-absent volume is treated as settled, while changed volume
  metadata and foreign consumers still fail the proof.

- `DATABASE_{PURPOSE}_USERNAME` and `DATABASE_{PURPOSE}_PASSWORD`, where PURPOSE
  is `MIGRATOR`, `RUNTIME`, `GLOBAL`, `LOCAL_IDENTITY_WRITER`, `INSTANCE_KEY_READ`,
  `INSTANCE_KEY_WRITE`, `INSTANCE_KEY_ISSUANCE`, `PLATFORM_KEY_REPORT`,
  `EMAIL_POLICY_INSTANCE_MUTATION`, `EMAIL_POLICY_TENANT_MUTATION`, or
  `TENANT_RETIREMENT`.
- `CERBOS_POSTGRES_PASSWORD`, `KEYCLOAK_ADMIN`, `KEYCLOAK_ADMIN_PASSWORD`,
  `STORAGE_S3_ACCESS_KEY_ID`, `STORAGE_S3_SECRET_ACCESS_KEY`, and
  `AUTHENTICATION_LOCAL_JWT_KEY`.
- `EVENT_DP_{PARTITION}_RING`, `EVENT_DP_{PARTITION}_ADMISSION`,
  `EVENT_DP_{PARTITION}_ADMISSION_SHA256`, and
  `EVENT_DP_{PARTITION}_MINIMUM_GENERATION`, for `API`, `BFF`, and `COMBINED`.
- `INSTANCE_BOOTSTRAP_LOCAL_PASSWORD` and test-only
  `ISLAMU_TEST_REPLACEMENT_PASSWORD` for the genuine first-use password-change
  flow. `BootstrapIdentifier`, `BootstrapPassword`, and
  `BootstrapReplacementPassword` are test inputs, never report fields.

The optional `configuredAdministrator` fixture argument selects the actual Local
configured-administrator bootstrap with a UUIDv7 subject, generated temporary
credential, and synthetic email. `deploymentMode` selects SingleTenant or
MultiTenant for browser flows. A generated canary password blocklist and its
SHA-256 are injected through `AUTHENTICATION_LOCAL_PASSWORD_BLOCKLIST_PATH` and
`AUTHENTICATION_LOCAL_PASSWORD_BLOCKLIST_SHA256`. These inputs exercise the
normal password policy and bootstrap; they do not bypass authentication.

The existing `ExternalDataProtectionTestAuthority` creates real key rings and
admission documents. A temporary SQL initialization file references container
environment variables using psql `\getenv` and escaped psql literal parameters;
it contains no credential values. It creates isolated PostgreSQL purpose logins
with `NOSUPERUSER` and `NOBYPASSRLS`; role creation is a provider bootstrap
primitive that EF migrations do not supply. The migration service then applies
the actual schema and enrollment contracts in the migrator-owned `assurance`
schema. The private initialization file is deleted with its owner.

## API and provenance

`OwnedAppHostFixture.CreateAsync(topology, cancellationToken)` constructs the
owner; `StartAsync(cancellationToken)` waits for migration and HTTP readiness;
`CreateHttpClient(resourceName, endpointName)` exposes Aspire's assigned endpoint.
Split resources are `explore-api` and `explore-blazor`; Standalone is
`event-standalone`. `operations` is the private readiness endpoint and `http`
is the public endpoint. Browser/load cases use this same project and fixture.
The optional `profile` argument selects `OwnedAppHostProfile`; the external
profile additionally exposes `explore-blazor-peer`. `peerProtection` defaults to
Shared and is valid only with that external profile when selecting a fault.
The new profile's initial Harness Red run was 10 intended failures and 40 passes;
the expanded post-implementation Harness passes all 60 cases, including actual
resource environment callbacks and native Data Protection admission for the
shared, independent-valid, and four rejected peer authorities, plus generated
session credential/namespace isolation between owners. The new session-resource
graph has its own callback checks; these fixture checks do not establish backend
availability. Actual cross-process/worker gates
remain pending. A projection or provider check does not prove successful peer startup,
cookie reuse, worker restart, or delivery recovery.

`CancelledStartupDisposesOnlyItsOwnedRoot(false)` retains cancellation after
PostgreSQL health. The `true` variant arms the native resource notification wait
before startup and cancels when the owned `postgres` resource reaches `Starting`.
That state is an orchestration observation, not proof that the PostgreSQL binary
or server is running. Both variants require the actual AppHost execution to
settle and the owned root to disappear after fixture cleanup. Their actual
runtime results remain pending.

Public Aspire API facts were checked against the official
[testing](https://aspire.dev/testing/overview/),
[resource model](https://aspire.dev/architecture/resource-model/), and
[volume](https://aspire.dev/fundamentals/persist-data-volumes/) documentation
on 2026-10-23. No external source
or example implementation was copied. Admission, ownership lifecycle, and test
arrangement were independently designed from this repository's authority and
operational-listener contracts. The hub owns the package/license register,
central pin, solution/CI routing, and `.env.example` parity.
