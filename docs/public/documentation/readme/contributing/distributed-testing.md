# Run isolated distributed tests

The distributed test project starts the real LocalDefault application, including
PostgreSQL, Redis, RabbitMQ, Mailpit, Keycloak, Cerbos, and object storage. It
requires a Docker-compatible runtime and sufficient memory for that graph.
Fast ownership tests and discovery require no containers.

The OpenAPI document checks run the API against a migrated SQLite database.
They request the runtime document over HTTP, including the variants with
different authentication settings. The SetupLive authority checks and
PostgreSQL provider tests still require a Docker-compatible runtime.

If SetupLive times out in the security workflow, open the **Write Security
Test Evidence Summary** step. The last `[setup-security]` line shows the
latest fixture phase and elapsed time. Check the TRX report for completed
test results. A fixture checkpoint alone does not confirm a test passed.

```bash
dotnet test --project tests/Event.Distributed.IntegrationTests/Event.Distributed.IntegrationTests.csproj -c Release -- --treenode-filter '/*/*/AppHostOwnershipTests/*' --minimum-expected-tests 30
dotnet test --project tests/Event.Distributed.IntegrationTests/Event.Distributed.IntegrationTests.csproj -c Release -- --treenode-filter '/*/*/AppHostRuntimeTests/*' --minimum-expected-tests 7 --maximum-parallel-tests 1
```

Use your explicitly selected Docker-compatible endpoint. For rootless Podman,
set `DOCKER_HOST` to its live Unix socket and set
`TESTCONTAINERS_RYUK_DISABLED=true` and
`TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/var/run/docker.sock` when running other
Testcontainers cases alongside these tests. Never restart or prune somebody
else's runtime to prepare a test. Set `TMPDIR` to a disk-backed scratch location
with sufficient free space.

The daemon control client does not forward ambient tracing headers or baggage.
This does not disable application tracing, change credentials or extend request
deadlines. A successful read-only daemon probe proves transport only, not that
the application graph started or that owned cleanup completed.

The distributed CI job checks that Split and Standalone use the same local
container images, then downloads the images before starting either topology.
The test host only starts images already present on the selected Docker
endpoint. If startup reports an image inspection failure, check the image
inventory and the selected endpoint before retrying.

Ensure the selected engine is actually running before starting assurance tests.
Docker Desktop can answer version, info and container-list requests from cache
while its VM is stopped; the first uncached inventory request can then wait for
VM startup. Use a separately bounded read-only inventory check on that same
endpoint and retain its readiness result. Do not reset the runtime or change
global resource-saving settings. The asynchronous daemon client's five-second
request budget and three-second connection allowance remain unchanged.
A lost DELETE response leaves an unknown outcome: retain the failure and inspect
the exact resource rather than replaying the mutation or declaring cleanup complete.

Load probes use a dedicated process owner built and staged with the distributed
test project. Use Linux x64 with glibc, accessible procfs child lists, pidfds and
`close_range(CLOEXEC)` support; unsupported native behavior fails initialization.
Build the project before using its output directory so the owner executable and
runtime files are present.

Cancellation or controller exit closes a private lease. The owner then terminates
and reaps its descendants, including those whose parent exited or which changed
sessions, without signalling unrelated process groups. Allow its separate
ten-second cleanup budget; retain any primary and cleanup failures. Killing the
owner itself with `SIGKILL` is outside that guarantee. Passing lifecycle tests
does not establish application capacity or complete distributed assurance.

Each case creates its own run ID, root directory, marker, data volumes, and
dynamic ports. The fixture supplies `ISLAMU_TEST_RUN_ID` and `ISLAMU_TEST_ROOT`;
do not point them at existing storage. The directory basename must match the
run ID, and `.islamu-test-owner` must contain that ID. Populated, foreign, and
symbolic directories are rejected before any application builder runs.

The default Standard profile keeps the existing Split or Standalone layout.
The dedicated ExternalIdentitySharedBff profile starts Split with a separate
SQLite identity file under its owned root and two named BFF processes:
`explore-blazor` and `explore-blazor-peer`. Both use the same real API and normally
share their generated BFF cookie-protection authority; API protection remains
separate. Both BFFs expose dynamic HTTP, HTTPS, and private readiness endpoints.
Browser sessions use a dedicated session authority with a generated password and
the owner's stable run-ID namespace. Both peers use that same backend and namespace,
including the calibration variant with independent valid cookie-protection keys.
The application cache remains separate. Credentials and owned volumes differ
between owners; a BFF process restart within one owner retains its session inputs.
The C# fixture selects this closed profile through `ISLAMU_TEST_PROFILE`.
Do not select it in an interactive dotenv file or provide your own identity
path, host, or credential values. Profile inputs without valid ownership, foreign
coordinates, canonical/flat conflicts, and symbolic stores are rejected.

Automated runs explicitly select the Environment secret authority and the
`Assurance` environment. They ignore repository dotenv and shared User Secrets.
Inherited application configuration is discarded; payment-provider mode, storage
paths and identity credentials must come from the fixture's explicit inputs.
Aspire's own local store also stays beneath the run's owned directory.
Each fixture uses a private in-memory bootstrap test provider and injects its
own cryptographically generated database/provider credentials into child environments,
and real Data Protection ring/admission documents using the documented
`DATABASE_*`, `CERBOS_POSTGRES_PASSWORD`, `KEYCLOAK_ADMIN*`,
`STORAGE_S3_*`, `AUTHENTICATION_LOCAL_JWT_KEY`, and `EVENT_DP_*` keys.
Browser cases additionally generate `INSTANCE_BOOTSTRAP_LOCAL_PASSWORD` and
test-only `ISLAMU_TEST_REPLACEMENT_PASSWORD` for the required first-use password
replacement, plus an owned password-blocklist file and its SHA-256.
The test process environment is unchanged. Credentials are not test artifacts;
never upload them or copy them into logs. Database initialization files contain
only environment-variable references, not credential values.

Split and Standalone cases wait for the migration service and actual private
HTTP readiness. Workers and rate limiting remain enabled. Cancellation and
concurrent-owner cases exercise cleanup; disposal removes only resources named
by the owning fixture and carrying its ownership labels. A foreign container
attached to an owned volume is preserved, and cleanup reports the conflict while
retaining the volume and root. Changed or symbolic ownership markers/paths also
prevent directory cleanup. If cleanup fails, retain the error and inspect the exact
run ID before removing anything. A compilation or discovery pass alone is not
evidence that the application became healthy.

The assurance parent can encounter unrelated containers whose named volumes
have no source path in Docker's runtime listing. An explicitly empty volume
source is accepted for these containers in known Docker states. Their validated
volume names still block conflicting cleanup, and overlapping bind paths remain
errors. This does not qualify an owned mount or permit deleting unrelated
containers; owned mounts still require exact source-path evidence.

For owned containers, the parent checks detailed inspection when Docker's list
response omits a named volume's source path. Inspection must match the same
container, image and mount identities before supplying that path. Foreign bind
consumers are checked using the runtime paths from complete listings, including
stopped containers. Configured paths can differ on Docker Desktop. Failed or
partial responses prevent cleanup; they never mean that no consumers exist.
Do not prune unrelated containers to make the check pass.

On startup failure, cancellation reaches the actual host and cleanup waits for
its execution to finish. If execution cannot be observed or does not settle
within the cleanup deadline, the run's stores remain available for investigation.
The startup error and any stop/disposal error remain part of the reported failure.

The delayed-startup, build-without-start, and missing/duplicate execution
observation checks pass. They prove cancellation and safe retention when execution
cannot be established. The distributed lane is not yet green: fresh migrations
currently stop at the discovery source-catalog guard. Passing ownership or discovery checks
must not be reported as successful full application execution.
The 60 ownership and profile checks pass, including resource input projection,
native acceptance of independent valid keys, rejection of the four invalid peer
authorities, and session credential/namespace isolation between owners.
The new two-BFF/external-identity scenarios are still pending actual runtime
verification; compiling their fixture or checking their projected inputs is not
proof of cookie compatibility or worker recovery.
The startup-cancellation cases separately target PostgreSQL resource `Starting`
and PostgreSQL health; the former describes Aspire's resource state rather than
an observed running database server. Both actual cases remain pending.
