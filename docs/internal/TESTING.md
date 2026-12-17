ABOUTME: Test strategy, framework conventions, host profiles, and per-project roles for TUnit-based testing.
ABOUTME: Covers 3 host profiles, fixture model, builders/seeds, database lifecycle, and CI integration.

# Testing

> **Audience:** Contributors | Architects | AI agents
> **Status:** Implemented
> **Owner:** Contributor Experience
> **Last Verified:** 2026-12-07
> **Source Anchors:** `tests/`, `eng/release/tests/`, `.github/workflows/`

## Codebase Test Metrics & Guardrail Scale (2026-09-03 Checkpoint)

| Metric / Dimension | Value as of 2026-09-03 | Architectural Context |
|---|---|---|
| **Total Test Scale** | **32 projects / 1,783 test files** | **455,176 total test lines of code** |
| **Backend Test LOC** | **338,497 LOC** | Pure backend test surface (excludes UI/client tests) |
| **Backend Test:Code Ratio** | **≈ 0.68** (338.5k test / 500.8k prod) | Exceptionally dense test coverage across all layers |
| **API Integration Tests** | 347 files / 93.8k LOC | `Event.API.IntegrationTests` (full stack HTTP, auth, HATEOAS) |
| **Persistence Integration Tests** | 239 files / 90.6k LOC | `Event.Persistence.IntegrationTests` (real engine providers) |
| **Application Unit Tests** | 282 files / 52.1k LOC | `Event.Application.UnitTests` (CQRS handlers, validation, mapping) |
| **Infrastructure Tests** | 191 files / 54.0k LOC | `Explore.Infrastructure.Tests` (external adapters, storage, auth fallback) |
| **Domain Unit Tests** | 125 files / 25.1k LOC | `Event.Domain.UnitTests` (pure domain logic, lifecycle rules) |
| **Architecture Rule Tests** | **89 files / 22,792 LOC** | `Event.Architecture.Tests` (NetArchTest compile/structure guardrails) |
| **CI/CD Security Workflows** | 21 GitHub Actions workflows | CodeQL, Scorecard, secret-scanning, dep-review, contract checks |
| **Supply Chain Posture** | Locked NuGet Restore | Commit SHA-pinned actions, `RestoreLockedMode`, 150 pinned packages |
| **Code Hygiene** | **0 TODO / 0 FIXME / 0 HACK** | 0 `[Obsolete]`, 0 `NotImplementedException`, ~95% ABOUTME coverage |

---

## Test execution versus measured coverage

A passing TRX proves test execution, not line or branch coverage. In particular,
five provider issuance reports with 16 passed cases each and zero skips do not
establish coverage unless those runs used the collector and produced validated
Cobertura files for the same commit.

`_build-test.yml` enables the repository's existing MTP `--coverage` arguments
only when `collect-coverage` is true, using `eng/coverage/product.config` and
absolute `--coverage-output` paths. Provider smoke, behavior, issuance and
secret-binding reports use
`artifacts/coverage/runtime-<provider>-<suite>.cobertura.xml`; unique filenames
prevent successive selections from overwriting each other. Each provider
validates attempted selections, retains reports for 30 days and uploads explicit
files to Codecov without waiting for the broad integration job. Codecov combines
same-commit provider and fast/runtime reports; test failures are not converted
into success by publication.

Before broad persistence execution, the runtime lane runs the 33 bounded HTTP
and signed Dedicated/Combined issuance contracts. It validates, retains and
publishes their distinct `runtime-IssuanceHttp.cobertura.xml` immediately, so a
later broad-suite timeout cannot discard completed endpoint measurement.
The full API integration selection still runs with its existing collector flags. Broad
runtime cancellation cleanup publishes only the separately retained validated
artifact when the `coverage-ready` output confirms validation, never raw XML.
If cleanup cannot finish, publication is skipped and its absent measurement must be
reported as missing. Migration subprocesses are not instrumented, and persistence
provider tests do not prove coverage of API HTTP endpoints. Inspect product
assemblies and covered lines in the actual XML before interpreting PR percentages;
no test count, local workflow validation or Codecov upload implies that Sonar
received coverage. See [Coverage Publication Policy](CI_CD_GOVERNANCE.md#coverage-publication-policy).

## Framework

The project uses [TUnit](https://github.com/thomhurst/TUnit) — a modern, fast, parallel .NET testing framework.

Key TUnit features used:

| Feature | Usage |
|---------|-------|
| `[Test]` | Test method marker |
| `[Before(Test)]` / `[After(Test)]` | Per-test setup/teardown |
| `[Before(Class)]` / `[After(Class)]` | Per-class lifecycle hooks |
| `[NotInParallel]` | Serialize tests sharing resources |
| `Assert.That(x).IsEqualTo(y)` | Fluent async assertions |
| `Assert.Multiple()` | Group multiple assertions |

### Ordinary Commercial And Recovery Domain Ownership

`EventAddOnLifecycleTests` and `TicketingRecoveryInvariantTests` in
`Event.Domain.UnitTests/Entities/` own the add-on catalog, checked commercial
totals, inventory/refund replay and ticketing recovery state assertions. They
run in the existing ordinary Domain CI lane. The former standalone mutation
projects and their Stryker configurations are retired after named replacement
proof; no mutation score or test-count target justifies removing an invariant.
See the [scoped cohort dispositions](testing/TEST_COHORT_DISPOSITIONS.md) for the
complete mapping and bounded evidence.

Build after edits, then select one class at a time using the pinned runner:

```bash
dotnet build tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release --verbosity quiet
dotnet run --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/EventAddOnLifecycleTests/*" --minimum-expected-tests 12 --report-trx
dotnet run --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/TicketingRecoveryInvariantTests/*" --minimum-expected-tests 7 --report-trx
```

The four filter segments are assembly, namespace, class and method. Use
`--results-directory <unique-run-directory>` to preserve independent TRX artifacts.
Require every mapped identity, passing outcomes and zero unexpected skips;
`--minimum-expected-tests` only rejects an insufficient total. Immediate state
comparisons after rejected/replayed operations prevent later valid transitions
from hiding a partial mutation. These pure in-memory tests prove no real-provider
race, distributed exactly-once effect or production authentication boundary.

## Execution Profiles & Resource Governance

### Focused local evidence

`eng/verify scope event-creation` selects lifecycle and readiness (3 + 14 cases);
`eng/verify scope api-key-issuance` selects receipt identity and serialization (42 + 10).
Neither checks live access or publication. Preview with `--plan`. A zero test exit alone cannot pass.

The private version 1 plan records HEAD, index, input and tool hashes. Each project runs discovery
against its Release binary before the no-build test. `VerificationEvidence` pins two independent
SHA-256 projections: ordinally sorted UTF-8 lines `uid|namespace.class.method` from JSON discovery,
and `testId|namespace.class.method` from TRX definitions, each with a final LF. IDs include data rows.
When changing cases, review the actual test inputs and compare both projections on clean repeat runs
before updating either expectation. Never learn the expected set from the candidate during verification.

The reader joins definitions, entries and terminal results and checks timestamps, counters and outcome.
Exit 4 means missing proof or drift, not a passing assertion. Disposable runner output can contain
arguments; share neither that output nor the private evidence directory. Keep only the bounded receipt.

### Reusing focused builds

A compatible run can reuse a Release build, **not** its test result. The local stamp includes
MSBuild evaluation, imported project text, linked files, selected compiler settings, resolved
package assets and the output tree. Changing a file without advancing its timestamp is still a
change. A missing stamp or output forces compilation; an unreadable graph cannot certify a result.
Test discovery and execution still run on a hit. This costs more than a timestamp check but
protects against removed items, stale generated files and stale test assemblies.

The helper restores locked assets before evaluation. On a miss it builds without another
restore and compares the full evaluation before and after compilation. A changed import,
compiler setting or package input prevents publication of a new receipt.
The build receipt binds the evaluated graph, including runtime-copy metadata and supported
fixture bytes. Resume and finalization evaluate completed projects again. A newer cache
entry cannot certify a previous attempt. An unsupported copy input blocks verification
rather than allowing the helper to inspect private configuration.
These two project graphs use declared build inputs. If adding a custom target that reads
undeclared files during compilation, use a fresh direct build instead until those inputs
are represented in the evaluation. The helper does not trace arbitrary target execution.

Prepare the pinned SDK and locked dependencies first. The helper uses only the local feed and
existing package cache for restore. If either is incomplete, restore the named project with
`dotnet restore PROJECT --locked-mode` in a trusted, connected environment before starting a new run.

All TUnit assemblies in `tests/` and `eng/` (the set registered in `Explore.slnx`, proven equal to the discovered set by `TestExecutionGovernanceArchitectureTests`) share `tests/Shared/Execution/TestExecutionProfile.cs` and `tests/Shared/Execution/BoundedTestDiscoveryHook.cs` to replace TUnit's unconstrained `4 * CPU cores` concurrency default with memory-aware parallelism:

| Profile (`ISLAMU_EXECUTION_PROFILE`) | `UnitPure` | `IntegrationContainer` | `Distributed` | MSBuild / Roslyn (`Directory.Build.props`) |
|---|---|---|---|---|
| `constrained` | `2` (or `1` < 12 GiB) | `1` | `1` | `UseSharedCompilation=false`, `BuildInParallel=false`, `-m:1 -nr:false` |
| `balanced` *(default)* | `2`–`6` by free RAM | `1` (< 24 GiB) to `3` (>= 48 GiB) | `1` | Standard SDK defaults |
| `performance` | Up to `Environment.ProcessorCount` | Up to `4` | `2` | Standard SDK defaults |

Precedence order for `MaximumParallelTests` is strictly: `--maximum-parallel-tests` CLI flag > `TUNIT_MAX_PARALLEL_TESTS` > `ISLAMU_TEST_PARALLEL_LIMIT` > `ISLAMU_EXECUTION_PROFILE` / adaptive memory ceiling (reading Linux `/proc/meminfo` `MemAvailable`, cgroup v2 `memory.max`, or cross-platform `GC.GetGCMemoryInfo()`). Static `[assembly: ParallelLimiter<T>]` attributes are forbidden (`Event.Architecture.Tests` `TestExecutionGovernanceArchitectureTests` enforces this across all TUnit assemblies).

### Container Memory Ceilings, Lazy Boot & Reuse Safety

- Every Testcontainers builder chains `.ApplyBoundedResourcePolicy(...)` from `tests/Shared/Containers/TestcontainersBuilderExtensions.cs` + `tests/Shared/Containers/ContainerResourceBounds.cs`, capping `HostConfig.Memory`: `Redis`/`Mailpit` (`128 MiB`), `Cerbos`/`Svix` (`256 MiB`), `RabbitMq`/`Generic` (`512 MiB`), `MySql`/`MariaDb` (`768 MiB`), `Keycloak` (`1024 MiB`, with Keycloak JVM heap capped via `JAVA_OPTS_APPEND`), `SqlServer` (`2048 MiB`), and `PostgreSql`/`PostGis` (`4096 MiB`). Override defaults with `ISLAMU_CONTAINER_MEMORY_MB` and `ISLAMU_KEYCLOAK_HEAP_MB`.
- Opt-in container reuse (`ISLAMU_TEST_CONTAINER_REUSE=true`) is automatically suppressed (`disableReuse` / `hasAssuranceOwner` / explicit container name) whenever `AssuranceOwnershipContext` or custom container naming is active.
- Multi-provider fixtures (`AdmissionAuthorityProviderFixture`, `SemanticValueNonTransactionalProviderFixture`, `MySqlMigrationGuardFixture`) start containers lazily on first `CreateOptionsAsync(...)` call under `SemaphoreSlim(1, 1)` instead of spawning 3 engines eagerly in `InitializeAsync()`.
- `PostgreSqlContainerFixture.CreateIsolatedDatabaseAsync()` creates and disposes per-test logical databases (`test_<guid>`) on one shared `PerAssembly` container instead of booting redundant Postgres instances.

### Portable Workstation Setup & `AGENTS.local.md` Templates

Always build one project cleanly before passing `--no-build` sequentially one test project at a time.

- **Linux (Arch, Fedora, Ubuntu, etc.)**: Relocate `TMPDIR` off RAM-backed `/tmp` `tmpfs` (`mkdir -m 700 -p "$HOME/.cache/agent-tmp" && export TMPDIR="$HOME/.cache/agent-tmp"`). Rootless Podman uses `DOCKER_HOST=unix:///run/user/$(id -u)/podman/podman.sock`, `TESTCONTAINERS_RYUK_DISABLED=true`, and `TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE`. Nested systemd/container cgroup v2 parent slices are walked automatically by `TestExecutionProfile`.
- **macOS & Windows**: `/var/folders` (APFS) and `%TEMP%` (NTFS) are already disk-backed (no `TMPDIR` relocation needed). On 24+ GiB machines running Docker Desktop / WSL2 / Colima / OrbStack, set `ISLAMU_CONTAINER_BUDGET_GIB` to your Linux VM memory limit (since `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes` reports host physical RAM on non-Linux OSes).

Copy the matching template into gitignored `AGENTS.local.md`:

```bash
# Constrained workstation / remote SSH — Linux & macOS (bash/zsh)
export ISLAMU_EXECUTION_PROFILE=constrained
export DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5
# Linux distros with tmpfs /tmp (Arch, Fedora, etc.): mkdir -m 700 -p "$HOME/.cache/agent-tmp" && export TMPDIR="$HOME/.cache/agent-tmp"
# macOS Docker Desktop/VM hosts: export ISLAMU_CONTAINER_BUDGET_GIB=8
```

```powershell
# Constrained workstation — Windows (PowerShell)
$env:ISLAMU_EXECUTION_PROFILE = "constrained"
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = "1"
$env:MSBUILDDISABLENODEREUSE = "1"
$env:DOTNET_GCConserveMemory = "5"
$env:ISLAMU_CONTAINER_BUDGET_GIB = "8"
```

```bash
# Dedicated high-RAM workstation (48 GiB+)
export ISLAMU_EXECUTION_PROFILE=performance
export ISLAMU_CONTAINER_MEMORY_MB=2048
export ISLAMU_TEST_CONTAINER_REUSE=true
```

## The 3-Ring Progressive Verification Model

To eliminate the 50% test diagnosis and 15% container troubleshooting bottleneck during agentic and contributor workflows, the repository strictly enforces a **3-Ring Progressive Verification** hierarchy:

| Ring | Scope & Cadence | Budget | Permitted Suites & Infrastructure | Purpose |
|---|---|---|---|---|
| **Ring 1: Inner Loop** | Subtask level (during active coding) | **< 2s** | In-memory TUnit slicing (`--treenode-filter`) in `Event.Domain.UnitTests` or `Event.Application.UnitTests`. **0 containers, 0 network, 0 DB lag**. | Instant Red/Green validation of business logic, state machines, and invariants. |
| **Ring 2: Phase Exit Gate** | Phase boundary (before phase commit) | **< 15s** | Release build (`dotnet build -c Release -v q`) + at most **one** selected project test against **one designated provider** (e.g. SQLite in-memory or single PostgreSQL container). | Ensure project-level integrity without matrix delays. |
| **Ring 3: PR Acceptance / Programme Exit** | Each PR before merge; final cross-capability gate when ready | Minutes | Affected provider matrix, EF migrations, architecture and other scope-required checks. | Verify every independently merged outcome and then the combined programme promises. |

Each programme retains one canonical plan/tasks/context triad, grouped into PR
scopes, phases and tasks. Each PR has its own acceptance boundary: run all checks
required by its actual changed contracts before merge, including applicable
provider/migration, security, public-contract and UI/runtime checks. Do not defer
the first validation of already merged changes to a later PR or run unrelated
architectural-layer suites. Final programme acceptance covers cross-capability
behavior after its prerequisites exist.

Record explicit programme-specific user verification overrides, including their
scope, unrun checks and resulting limits; they are not general permission to omit
another PR's checks. Preserve unchanged passing evidence and rerun only invalidated
checks after code/integration changes. Tier 4 documentation and agent-context-only
changes use metadata, relative links, scenario review and diff checks, with no .NET
build/test, provider matrix, browser, app or containers. This does not waive product
checks when executable behavior changes.

### Fast-Loop In-Memory Slicing vs Containerized Persistence Testing

- **In-Memory Domain Invariants (Ring 1)**: Pure algorithmic, normalization, validation, and state-machine tests (e.g., Unicode FormC normalization, string trimming, case-folding, regex matching, entity status transitions) MUST run in `Event.Domain.UnitTests` in **< 50ms**. Never write database integration tests to verify pure in-memory business logic.
- **Containerized Integration Tests (Ring 2/3)**: `Event.Persistence.IntegrationTests` and `Event.API.IntegrationTests` are reserved strictly for EF Core mapping annotations, SQL dialect translation, transactions, RLS filters, and HTTP middleware pipelines.

### Shared SQLite fixture

For relational tests that do not need PostgreSQL, use the test-support project in
[`tests/Event.Testing.Persistence`](../../tests/Event.Testing.Persistence/). `TestDatabaseTemplate` runs the
production migrator and seed once per test session. Take a separate clone for each writer scenario and dispose
it after the test. The clone uses SQLite's online backup API so it captures committed writes even in WAL mode;
copying only the database file is not equivalent. `TestDatabase` composes production persistence for that clone,
so contexts come from the production factories and the fixture can control time without replacing tenant
authority (`INV-TEST-002`, `INV-TENANT-001`). Keep PostgreSQL-specific behavior in its real-provider lane.

The static moderation scenario builders share a lazily migrated template for
the assembly. They take separate clones for primary and independent privacy
owners. A co-located privacy owner borrows the primary connection and uses its
existing schema. For save and transaction fault injection, `TestDatabase.CreateTenantContext`
uses an isolated pool with the same Runtime options, lease binding and provider
interceptors as the asynchronous factory. The scenario owns its additional
interceptors so an injected failure cannot follow a context into another test.

The API and Persistence projects link `tests/Shared/PersistenceTestDatabases.cs`
for synchronous host configuration and static scenario builders. Each test
assembly owns its migrated template. `MigratedSqliteWebApplicationFactory`
leases one clone per host, supplies its database path to production
registration, and releases it after host shutdown. The ordinary, security
and external API hosts keep their own authentication configuration. A host
with an existing provider can apply `ConfigureHostDefaults` for HTTP and
data protection without allocating a second database or replacing global
and tenant factories with a common test owner.

The Standalone replica and administrator startup cases share a provisioned
PostgreSQL cluster and reset its snapshot between scenarios. Serving settings
exclude the migrator login. Offline recovery opens the restored SQLite path
through the Global factory even when the previous host has stopped.

For architecture assertions, `ProviderModel.Create` requests the production
design-time model in Testing with no database connection. Schema override
tests use the Runtime tenant factory because the configured namespace is
itself under test. Model inspection does not exercise a live database.

`KeycloakSecuritySeed` reads the disposable realm's issuer and subject from
real tokens before the host starts. It persists account bindings and platform
grants through Global, then memberships and tenant grants through the selected
tenant's Runtime lease. The production guardrail host uses a separate clone
and the `ProductionGuardrail` environment. Its process-scoped bootstrap
settings are restored on disposal, so the guardrail cases run exclusively.

The tenant storage PATCH tests register an EF interceptor keyed by
`typeof(ITenantExploreDbContextFactory)` in the test host. The tenant pool
consumes that registration when constructed. This targets the selected
transaction without affecting request reads, the Global pool or hosts without
that registration. Observe both persisted leaves before injecting a failed
commit, then verify the database, cached settings and provider configuration.

Local admission leases the SQLite clone before bootstrap reads environment
settings. Its ordinary host uses the original registrations. Scenarios that
supply their own PostgreSQL or measurement database keep that owner. The
authenticated event, setup and worker fixtures select their provider before
building the host. A SQLite scenario therefore uses the same file for the
request, purpose-specific factories and subsequent reads. Fault scenarios
configure the relevant pool without replacing its factory.

`SmtpAuthenticatedFixture` retains the signed Local request and selects
the instance or tenant email pool before resolving the writer. Plan changes
use the mixed-settings owner. Interceptor cases create isolated pools with
the same validated database roles. The email preparation service obtains
administrator authorities only after it has verified the original subject,
credential and target. The same scoped authorities check the prepared
operation through final admission.

The deep native-operation check resolves each registered contract without
executing it. Where construction is deferred until a scope is selected, it
also resolves the implementation inside the construction guard. A failing
factory keeps its original exception and identifies the handler being built.

### PostgreSQL tenant and setup connections

`PostgreSqlTestDatabase` runs the production migrator with the enrolled purpose
logins. Its snapshot restores data in place so the catalogue still identifies
the same database. For actor ownership tests, `PostgreSqlContainerFixture.TenantFactory`
uses the restricted Runtime login and binds the exact tenant before returning
the context. The query interruption test uses a separate pool with the same
Runtime options. Setup uses `CreateMigratorContext` with its own lease. A
successful seed provides no evidence of what the Runtime login can read.

### Quarantine

A quarantined test keeps running and stays visible, but it no longer decides the required check. That lets a
feature change merge past a pre-existing failure without hiding the failure or repairing it out of scope
(`INV-VERIFY-001`, the Yak-Shaving rule of [ADR-028](adr/ADR-028-progressive-testing-and-quarantine.md), amended by
[ADR: Test quarantine and fail-late CI](adr/ADR-test-quarantine-and-fail-late-ci.md)).

When working on a feature or bug fix:

1. Do not fix pre-existing test rot or unrelated fixture failures inside the change. They belong to their own scope.
2. If a test fails outside the task's path, reproduce it on a clean checkout of `develop`. A failure that does not
   reproduce there is yours to fix.
3. If it reproduces, quarantine it in the change that observed it:
   - add `[Category("Quarantine")]` to the failing test method, or to its class when every test in it fails;
   - add one `quarantined_test` entry to `eng/enforcement/temporaries.json`: `id` `TMP-TEST-NNN`, `path` (the test
     file), `owner`, `reason` (the failure and where it reproduces), `removal_condition`, `invariant: INV-TEST-004`
     and `expires_on`;
   - record it in the plan's `*-context.md` under `Validation Baseline / Pre-Existing Technical Debt`.
4. Never skip, retry or delete the test to get a green run. The census fails any `[Skip]` or `[Retry]`
   (`INV-TEST-004`, baseline zero), and a deletion needs its own disposition.

What the mechanism guarantees:

- Every gating lane of `.github/workflows/_build-test.yml` excludes the category (`[Category!=Quarantine]`, or
  `[(Category!=Runtime)&(Category!=Quarantine)]` where a lane already filters). The reporting-only job
  `run-tests / Quarantined Tests (reporting only)` runs `[Category=Quarantine]` in every project that has an entry,
  writes the ledger rows and the outcome to its summary and retains the TRX files. The required check does not
  need that job. `EnforcementParityTests` fails when a gating lane forgets the exclusion, when the aggregate needs
  the reporting job, or when no reporting job exists.
- `TemporariesGovernanceTests` keeps code and ledger in step: a file carrying the category needs a live entry, an
  entry whose file no longer carries the category fails, and an expired entry fails even when nothing changed.
- Critical coverage is never quarantined. An entry under a `TenantIsolation/`, `Authorization/`, `Security/` or
  `Privacy/` folder fails; such a failure blocks the change and is fixed or escalated.
- The change that fixes the test removes the category and the ledger entry together.

#### Promoting a lane to the required check

A lane decides `run-tests / Build & Test` only when its job is in the `required-check` job's `needs`
(`EnforcementParityTests` then also requires its quarantine exclusion and its test floor). Before moving an
advisory, scheduled or manual lane (for example `security-tests.yml` or `performance-smoke.yml`) into the required
workflow:

- Every known failure in the lane is fixed or quarantined with an owner, expiry and removal condition.
- The workflow retains TRX files, logs, screenshots, videos and traces where applicable, and container
  diagnostics. Its summary records the trigger, ref, commit and each step's outcome, so repeat failures can be
  compared across runs without reproducing them locally.
- At least three recent scheduled or manual runs have been reviewed for repeat failures.
- [CI/CD Governance](CI_CD_GOVERNANCE.md) and [CI/CD Runbooks](CI_CD_RUNBOOKS.md) explain first triage steps and
  the approved rerun path.
- The lane declares a measured `--minimum-expected-tests` floor and a step timeout of the measured duration plus
  50 %, recorded in [Required check, lane floors and budgets](#required-check-lane-floors-and-budgets).

## Test Projects

Each project has a specific role. Run individually — never use solution-level `dotnet test`. The primary projects are listed below.

| Project | Layer | Role | Requires Infra |
|---------|-------|------|----------------|
| `Event.Domain.UnitTests` | Domain | Entity invariants, value objects, domain logic | No |
| `Event.Application.UnitTests` | Application | Handler logic, validation, mapping | No |
| `Event.Architecture.Tests` | Cross-cutting | Convention enforcement via reflection | No |
| `Explore.GeneratedContracts.Tests` | Tooling | Roslyn transformer classification, reversibility, privacy, and deterministic output | No |
| `Explore.Infrastructure.Tests` | Infrastructure | Provider adapters, configuration resolvers, authorization fallback behavior, and focused provider runtime checks | No for `Category!=Runtime`; Docker/Mailpit/RabbitMQ for runtime lanes |
| `Event.Persistence.IntegrationTests` | Persistence | EF Core queries, repository behavior, provider migrations | PostgreSQL plus the real-engine provider matrix |
| `Event.API.IntegrationTests` | API | HTTP endpoints, middleware, auth flows | Full stack |
| `Explore.Blazor.IntegrationTests` | BFF | Middleware pipeline, auth endpoints, delegating handlers | No |
| `Explore.Blazor.Client.Tests` | UI | Component rendering, service behavior | No |
| `Event.Wire.Contracts.UnitTests` | Wire contracts | Parsed/serialized protocol values and redacted bearer semantics | No |
| `Explore.Diagnostic.UnitTests` | Diagnostic tooling | Doctor exit codes, bounded command evidence, and redaction | No |
| `Event.Standalone.IntegrationTests` | Standalone host | In-process transport over migrated SQLite clones, combined host graph, configuration, and a live PostgreSQL replica-count witness | Yes, for the PostgreSQL witness |
| `Event.Distributed.IntegrationTests` | Real AppHost, browser and load | Owned resources/authorities, topology/lifecycle, actual browser scripts/journeys and bounded process/workload profiles | No host for Harness; selected real profiles require their documented runtime/browser/k6 tools |
| External `Configurator.Terminal.Tests` | Offline terminal (Configurator repository) | Definition workspace, localization and native secret/protected-save boundaries | No |
| `ISLAMU.ReleaseEngineering.Tests` | Release engineering | Commit/scope policy, release artifact, Git trust, renderer, tag-anchored attestation, provider adapter plans | No (spawns `git`, `ssh-keygen`, and disposable repositories under the temp directory) |
| `Event.Benchmarks` | Benchmarks | Advisory BenchmarkDotNet performance scenarios; build-only in PRs and executed by `performance-smoke.yml` | Optional PostgreSQL only for the dedicated provider benchmark |

### Instance-Scoped HAL And Bootstrap-Read Coverage

`Explore.Infrastructure.Tests/Authorization/InstanceScopedBatchAuthorizationTests`
proves that a three-link instance-setting batch evaluates without reading a tenant,
while `PrivateInstanceManagementHttpTests`, `TenantVisitorReadAccessHttpTests`,
`AuthorizationPipelineIntegrationTests` and `LocalRbacAuthorizationTests` form the
API acceptance slice (75 cases on the 2026-11-20 candidate). The latter proves
that instance administration reaches its actions without a tenant lease while
ordinary tenant and visitor admission still fails closed.

`InstanceBootstrapStartupNativeReadTests` is the native boundary witness: Runtime
cannot select `instance_bootstrap_states` directly, while
`IInstanceBootstrapStateReader` can observe explicit absence and the current row
through the Global contract. Mutation and startup owners keep the tracked
repository; replacing those guards with the tracker-free reader would weaken
`UPDATE`/generation fencing and is not a valid test simplification.

The distributed cleanup proof treats an absent DCP candidate as retryable until
native container evidence joins or the proof deadline expires. A concurrent
`docker rm` that reports "already in progress" is settled by re-inspecting the
exact owned container, not by accepting an unknown identity. Volume-consumer,
owner-label, baseline and foreign-resource checks remain mandatory.

### Run Commands

The [owned distributed assurance guide](testing/DISTRIBUTED_ASSURANCE.md)
defines the real AppHost profile, exact ownership inputs and current execution
limits. The fixture exclusively supplies `ISLAMU_TEST_RUN_ID`,
`ISLAMU_TEST_ROOT` and the browser-only `ISLAMU_TEST_REPLACEMENT_PASSWORD` through
its selected Environment authority. Their commented `.env.example` entries
document the interface; they are not interactive deployment settings. A passing
Harness selection proves its admission/ownership/projection checks only, not
healthy application startup or completed browser/load journeys.

The [browser](testing/BROWSER_ASSURANCE.md) and
[load](testing/LOAD_ASSURANCE.md) guides distinguish artifact/process controls
from actual host execution and measurement. The integrated project owns all
four categories; neither discovery nor a passing host-free selection admits
an unexecuted browser, enabled worker, load or recovery profile.

Native test projects declare the operations endpoint target host as `127.0.0.1`,
matching `OperationalEndpoints:Address`. Leaving the target host as `localhost`
can send probes through `::1`; the exact private-listener guard then correctly
returns 404 despite a matching port. Keep the explicit binding rather than
broadening the address guard or increasing readiness budgets.
The owned test topology also explicitly declares that IPv4 target in
`EffectiveHostAuthority:InstanceHosts`: the earlier host-authority guard otherwise
rejects it before the private-listener check. Neither guard accepts an undeclared
host or a mismatched local listener.

`AppHostCompositionContractTests` uses
`OwnedAppHostFixture.InspectCompositionAsync` to inspect the real AppHost resource
registration without starting the graph. Its internal
`ISLAMU_TEST_PROFILE=ClosedCompositionModel` profile accepts explicit topology,
run mode, privacy-erasure topology, optional migration stage and webhook-provider
inputs. Public fixture creation and startup reject that inspection-only profile.
The owned callback and cancellation token control completion; an arbitrary
callback exception or cancellation cannot become successful model evidence.
Builder disposal and owned-root cleanup remain part of that completion boundary.

These checks establish resource registration and the project-owned Docker
customization callback's environment/volume projection. They do not execute the
SDK publisher, build an image, start containers or establish service readiness.
Keep parsed solution, project, YAML and Compose contracts, and use the real
runtime lanes for authority, role, database, browser and load evidence.

The seven bundled Event setup test roots are removed. Portable engine and
packaging coverage belongs to Configurator. Event retains client adapter tests under
`Explore.Blazor.Client.Tests/SetupLive/`, wire/generated-contract guards,
bootstrap architecture tests and the serial 41-case
`SetupLiveAuthoritySecurityTests` API lane with its TRX and optional coverage.
The integration source is maintained with the portable `configurator-integrate`
skill and checked/built by the standalone Configurator CLI. Event has no exporter
gate or sibling runtime assembly dependency. Its native contract tests validate
synthetic interoperability vectors independently of Configurator compilation.
This boundary change does not call for a database-provider matrix.

The release-engine `SecurityChangeSelectionTests` exercise the actual native
predicate consumed by `security-tests.yml`. They preserve existing selections
and unrelated no-ops while covering API hosting/authentication,
Standalone/shared BFF ingress, empty detection and inaccessible input.
Run the in-memory selection slice with:

```bash
dotnet test --project eng/release/tests/ISLAMU.ReleaseEngineering.Tests/ISLAMU.ReleaseEngineering.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*SecurityChangeSelectionTests/*" --minimum-expected-tests 23 --no-progress
```

This tooling slice does not replace the selected API security/Cerbos runs or
candidate-bound provider, host and operational evidence.

`SecurityExecutionEvidenceTests` exercise measured TRX counts, artifact digests,
invocation identity, honest no-ops, traversal/entity/size rejection and producer
cleanup. `ReleaseCandidateVerificationTests` exercise the actual admission
decision and deterministic manifest digest. Their synthetic report inputs prove
protocol invariants, not execution of API security lanes.

API security-container observation joins each native creator receipt to the
exact cached image and its declared volume destinations. It accepts only fresh,
writable volume mounts with matching daemon mountpoints; unexpected bind mounts,
missing destinations and pre-existing volumes fail closed. Mounted identities
are observations, not authority to delete volumes. Parent cleanup removes only
proven container IDs with volume removal disabled. If the creating fixture did
not remove its volumes, cleanup admission fails and those volumes are retained.
The explicit `SecurityExecutionEvidenceApiResourceTests` interruption probe
checks that both anonymous volumes and a newly created foreign named volume
survive parent cleanup. Its ordinary parser cases cover mount substitution.

The explicit `SecurityExecutionEvidenceManagedCleanupTests` run a genuine
compiled child and terminate its native owner only after all declared containers
and managed project hosts have qualified. The child uses the same fifteen-minute
cold-start allowance as `RealTopologyCompletesMigrationAndBecomesHealthy`; its
native test command and process watchdog use the same 900-second limit. The
parent has a twenty-minute deadline for setup and owner-death checks, with
separately bounded teardown operations. These fixture lifetimes do not change
product readiness deadlines or capacity thresholds. Model-only tests do not
replace the real foreign-consumer and replaced-volume probes.

`SecurityControlRegisterTests` consume the shipped machine catalogue and reject
missing/duplicate identities, invalid ownership, missing mitigation pairs,
mixed ASVS versions and source-only closure claims. None is a prose/source-text
scrape or a substitute for its owning product boundary tests.

Host-lifetime regressions in `ApiHostLifetimeTests` and
`GracefulShutdownLifetimeTests` distinguish stopped/never-started host disposal
from process-global callback retention using non-inlined helpers and weak
references. `HostProcessSignalSubscriptions` is DI-created through
`AddServiceDefaults`; disposal removes each exact Console/ProcessExit delegate.
Minimal hosts calling the public startup extensions must include those service
defaults. All executable roots lexically dispose their application if startup
fails before `Run`. Callback behavior is unchanged, and detaching an event does
not wait for a callback already dispatched. These focused checks do not replace
full-project acceptance or prove the cause of an entire process-memory failure.

```bash
# Unit tests (no infrastructure needed)
dotnet test --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Explore.GeneratedContracts.Tests/Explore.GeneratedContracts.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Explore.Infrastructure.Tests/Explore.Infrastructure.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category!=Runtime]" --minimum-expected-tests 1
dotnet test --project tests/Event.Wire.Contracts.UnitTests/Event.Wire.Contracts.UnitTests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Explore.Diagnostic.UnitTests/Explore.Diagnostic.UnitTests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Event.Standalone.IntegrationTests/Event.Standalone.IntegrationTests.csproj --configuration Release --verbosity quiet

# Release engineering (no infrastructure needed — builds disposable Git repositories)
dotnet test --project eng/release/tests/ISLAMU.ReleaseEngineering.Tests/ISLAMU.ReleaseEngineering.Tests.csproj --configuration Release --verbosity quiet

# Integration tests (requires Docker infrastructure running)
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --verbosity quiet

# Runtime provider tests (requires Docker/Testcontainers)
dotnet test --project tests/Explore.Infrastructure.Tests/Explore.Infrastructure.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category=Email]" --minimum-expected-tests 1
dotnet test --project tests/Explore.Infrastructure.Tests/Explore.Infrastructure.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category=RabbitMQ]" --minimum-expected-tests 1

# BFF integration tests (no infrastructure needed — uses WebApplicationFactory with in-memory services)
dotnet test --project tests/Explore.Blazor.IntegrationTests/Explore.Blazor.IntegrationTests.csproj --configuration Release --verbosity quiet

# UI tests
dotnet test --project tests/Explore.Blazor.Client.Tests/Explore.Blazor.Client.Tests.csproj --configuration Release --verbosity quiet

# Benchmarks are non-gating and run only in the scheduled/manual performance workflow.
dotnet build tests/Event.Benchmarks/Event.Benchmarks.csproj --configuration Release --verbosity quiet

```

### Privacy-erasure DBML schema maintenance

`schemas/islamu-event.md` is a maintained DBML reference. Update its
privacy-erasure lifecycle tables and relationships in the same change as their
EF Core model or migration, then run the focused architecture contract:

```bash
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/PrivacyErasureContractArchitectureTests/*" --minimum-expected-tests 1
```

The contract requires the three lifecycle tables to remain documented; EF Core
migrations and their model snapshot remain the authoritative database shape.

### Event Lifecycle Focused Verification

Use these focused commands when changing nullable event-session scheduling, lifecycle transition endpoints, HAL lifecycle affordances, or generated lifecycle API contracts:

```bash
dotnet build src/Explore.API/Explore.API.csproj --configuration Release --verbosity minimal --no-restore -maxcpucount:1

# Domain rules (2 Event + 8 EventSession tests)
dotnet test --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventLifecycleRulesTests/*" --minimum-expected-tests 2
dotnet test --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventSessionLifecycleRulesTests/*" --minimum-expected-tests 8

# Domain entities (3 Event + 7 EventSession tests)
dotnet test --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventLifecycleTests/*" --minimum-expected-tests 3
dotnet test --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventSessionLifecycleTests/*" --minimum-expected-tests 7

# Application handlers and readiness (10 + 9 + 41 + 14 + 4 tests)
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventLifecycleTransitionCommandHandlerTests/*" --minimum-expected-tests 10
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/PublishEventCommandHandlerTests/*" --minimum-expected-tests 9
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventSessionLifecycleCommandHandlerTests/*" --minimum-expected-tests 41
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventLifecycleReadinessEvaluatorTests/*" --minimum-expected-tests 14
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/GetEventPublishReadinessRequestHandlerTests/*" --minimum-expected-tests 4

# Moderation, unmoderation, and import handlers (9 + 7 + 11 tests)
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/ModerateEventCommandHandlerTests/*" --minimum-expected-tests 9
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/UnmoderateEventCommandHandlerTests/*" --minimum-expected-tests 7
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/ImportEventCommandHandlerTests/*" --minimum-expected-tests 11
dotnet test --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release -- --treenode-filter "/*/*/EventSessionLifecycleCommandHandlerTests/Publish_WhenSessionIsReadyAndParentPublished_TransitionsToPublished" --minimum-expected-tests 1

# API lifecycle surfaces (11 + 16 + 4 + 6 tests)
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EventsControllerTests/*" --minimum-expected-tests 11
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EventSessionControllerTests/*" --minimum-expected-tests 16
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EventLifecycleHateoasPolicyTests/*" --minimum-expected-tests 4
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EventSessionVisibilityContractTests/*" --minimum-expected-tests 6

# Persistence resilience and provider materialization (3 + 3 + 1 + 1 tests)
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release -- --treenode-filter "/*/*/DomainLifecycleArchitectureTests/*" --minimum-expected-tests 3
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EfCoreUnitOfWorkRetryTests/*" --minimum-expected-tests 3 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EventLifecycleStatusMaterializationTests/*" --minimum-expected-tests 1 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EventLifecycleStatusSqliteMaterializationTests/*" --minimum-expected-tests 1 --maximum-parallel-tests 1

# PostgreSQL import, federation, seeding, and session constraints (1 + 6 + 1 + 10 + 4 + 8 tests)
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/ImportEventAmbiguousCommitPersistenceTests/*" --minimum-expected-tests 1 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/AtprotoInboundEventImportPersistenceTests/JetstreamApply_MaterializesNewEventAndSessionWithApprovedStatusMatrix" --minimum-expected-tests 6 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/AtprotoInboundEventImportPersistenceTests/JetstreamApply_RescheduledRefreshPublishesCancelledSessionBeforeRefreshingSchedule" --minimum-expected-tests 1 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/DatabaseSeederTests/SeedAsync_InDevelopment_RepairsOnlyPublishableSessionStatuses" --minimum-expected-tests 10 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/DatabaseSeederTests/SeedAsync_InDevelopment_PreservesPublishableStatusWhenScheduleIsInvalid" --minimum-expected-tests 4 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EventSessionLifecycleConstraintTests/*" --minimum-expected-tests 8 --maximum-parallel-tests 1

# Pending-model-change contract
Database__Provider=PostgreSql \
Database__Host=localhost \
Database__Port=5432 \
Database__Database=islamu_event_db \
Database__Schema=islamu_event \
Database__TlsMode=Prefer \
Database__TrustServerCertificate=false \
Database__Migrator__Username=explore \
Database__Migrator__Password=explore \
dotnet ef migrations has-pending-model-changes \
  --context ExploreDbContext \
  --project src/Explore.Persistence/Explore.Persistence.csproj \
  --startup-project src/Explore.API/Explore.API.csproj \
  --configuration Release
```

Do not combine lifecycle selectors with `|`: each focused command has its own exact minimum count, so a skipped selector cannot make the command appear green. The SQLite materialization command above is separate from the PostgreSQL round-trip and uses the dedicated `EventLifecycleStatusSqliteMaterializationTests` test.

The governed API-contract commands remain separate from lifecycle selectors:

```bash
dotnet build src/Explore.API/Explore.API.csproj --configuration Release --no-restore --verbosity minimal
dotnet build tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --no-restore --verbosity minimal
dotnet run --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/*/OpenApiDocument_*" --minimum-expected-tests 5 --no-progress
dotnet run --project eng/tools/Explore.ApiContractInventory/Explore.ApiContractInventory.csproj --configuration Release
dotnet build src/Explore.Blazor.Client/Explore.Blazor.Client.csproj --configuration Release --no-restore --verbosity quiet
```

The determinism pass repeats the API build, inventory command, and Blazor client build, then requires zero diff in `schemas/openapi_islamu-event.json`, `docs/internal/API_CONTRACT_INVENTORY.md`, and `src/Explore.Blazor.Client/Clients/EventApiTagClients.g.cs`.

The solution-level build can be blocked by unrelated Blazor WebAssembly task-host issues on local SDK/tooling states where the WebAssembly workload is not installed. For the pinned .NET SDK `10.0.403`, verify the workload with `dotnet workload list` and install the official ASP.NET Core Blazor WebAssembly prerequisite with `dotnet workload install wasm-tools` when Release builds fail in `ComputeWasmBuildAssets`, `Microsoft.NETCore.App.Runtime.Mono.browser-wasm`, or `Microsoft.NET.Sdk.WebAssembly.Pack` resolution. When the change is API/Application/HAL-only, prefer the API project build plus focused tests above and report any broader build blocker separately instead of weakening lifecycle tests.

### Support Access Focused Verification

Use these focused commands when changing support-access domain/session rules, trusted BFF forwarding, HAL affordances, operator console UX, tenant evidence UX, or support-access docs:

```bash
dotnet build src/Explore.Blazor/Explore.Blazor.csproj --configuration Release --no-restore -clp:ErrorsOnly
dotnet build tests/Explore.Blazor.Client.Tests/Explore.Blazor.Client.Tests.csproj --configuration Release --no-restore -clp:ErrorsOnly
dotnet test --project tests/Explore.Blazor.IntegrationTests/Explore.Blazor.IntegrationTests.csproj --configuration Release --no-build --treenode-filter "/*/*/BffSupportAccessEndpointsTests/*|/*/*/SupportAccessForwardingHandlerTests/*|/*/*/BffProxyHeaderSanitizerTests/*" --minimum-expected-tests 1
dotnet test --project tests/Explore.Blazor.Client.Tests/Explore.Blazor.Client.Tests.csproj --configuration Release --no-build --treenode-filter "/*/*/SupportAccessClientServiceTests/*|/*/*/TenantSupportAccessEvidenceSectionTests/*" --minimum-expected-tests 1
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --no-build --treenode-filter "/*/*/SupportAccessApiTests/*" --minimum-expected-tests 1
```

Support-access UI tests must assert affordances from HAL `_links`, not local role or claim checks. The tenant evidence view is intentionally read-only; tests should prove it does not render start or force-stop controls and only renders audit drill-in when the session resource contains an `audit-events` link.

### Authentic Keycloak Token Context Evidence

`KeycloakTokenContextHttpTests` uses `KeycloakTokenContextFixture`: each
condition gets a runtime-generated RSA authority, independent wrong-key
authority and issuer, controlled public metadata, and a TestServer host
registered through production `AddApiAuthentication`. No TestAuth handler,
signature/lifetime validator override or provider container is used.
The protected endpoint changes an in-memory revision only after ordinary
authentication and authorization succeed. Each negative asserts `401`,
unchanged revision and a valid control request on the same host. Both current
`JsonWebToken` and legacy `JwtSecurityToken` representations are exercised.
This fixture proves the authentication boundary, not persistence, tenant
membership, Local current-session authority or provider MFA.

Cases are independently signed, including genuinely expired tokens beyond
the normal five-minute skew, future not-before, wrong signing key, issuer,
API/BFF/resource audience, client restrictions, JOSE header and signed
access-purpose claims. Missing, duplicated/conflicting properties and wrong
JSON types cannot pass through claim coercion. A separate near-expiry case
retains normal provider skew. No sleep or wall-clock wait is used.

`KeycloakNativeTokenContextHttpTests` is a separate Runtime lane, using
`KeycloakContainerFixture` pinned to Keycloak 26.1.2 and the actual imported
test realm. It asserts fetched issuer/token-endpoint/JWKS metadata and
actual access/ID token shape; independent RSA verification checks both native
signatures before purpose rejection. It verifies access-only API audience
mapper effects, rejects an unmapped client, rejects native ID substitution
even when the handler's resource audience matches that ID token, and admits
a mapped service token only under the explicit client allowlist. Every
HTTP assertion still uses production JwtBearer. Fixture passwords and
confidential client credentials are generated per disposable container,
never stored in the realm file or logged. These tests are not proof of
an operator's live realm or MFA configuration.

`SecurityIntegrationTests` retains separate decoded signature-byte and
unsigned payload-tampering checks. Changing `exp` with the old signature is
tampering evidence, not authentic expiry evidence. Unexpected compact-token
shape fails instead of skipping an assertion. The former mislabeled
missing-audience success test now describes its actual mapped-audience
positive condition.

For the source-only security programme these checks are authored, **unrun**.
After the full implementation is complete, queue the Release API integration
project build and the two owning classes separately:

```bash
dotnet build tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/KeycloakTokenContextHttpTests/*" --minimum-expected-tests 1 --no-progress
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/KeycloakNativeTokenContextHttpTests/*" --minimum-expected-tests 1 --no-progress
```

Retain the repaired `SecurityIntegrationTests` and existing Local/ATProto
purpose/current-authority suites in final programme assurance. No API DTO,
OpenAPI, client or migration generation is required by this unit. The
release-engine change fragment allocation/validation is a separate final
queue item, not generated during source-only execution. Framework token
representation APIs, pinned provider claims/mappers and metadata acquisition
remain physically unverified until these queued checks run.

### Test Taxonomy And CI Lanes

Use TUnit metadata to route tests into the smallest lane that proves the behavior. TUnit uses `--treenode-filter` for metadata filtering; do not use VSTest-style `--filter` examples for TUnit projects.

| Lane | TUnit Metadata | Projects | Purpose | Default Frequency |
|------|----------------|----------|---------|-------------------|
| Unit | `[Category("Unit")]` or project-level unit suite excluding `[Category("Runtime")]` | `Event.Domain.UnitTests`, `Event.Application.UnitTests`, `Explore.Infrastructure.Tests` | Fast domain, handler, validator, mapping, service, provider, configuration, and fallback behavior | Every PR |
| Architecture | project-level architecture suite | `Event.Architecture.Tests` | Clean Architecture, naming, accessibility structure, authorization parity, and test-suite governance | Every PR |
| Component | `[Category("Component")]` or project-level UI suite | `Explore.Blazor.Client.Tests` | bUnit component, service, accessibility, wrapper, and design-system behavior | Every PR |
| API Contract | `[Category(TestCategories.Fast)]`, `[Category(TestCategories.Security)]`, `[Category(TestCategories.PolicyContract)]` | `Event.API.IntegrationTests` | HTTP serialization, HAL, ProblemDetails, auth matrix, Cerbos contract, and API surface rules | Every PR where possible |
| Real Runtime | `[NotInParallel("RealRuntimeDb")]` / provider fixtures | `Event.Persistence.IntegrationTests`, real-runtime API tests | Provider-specific EF Core, migrations, query filters, tenant isolation, and repository behavior | Merge/nightly |
| Email | `[Category("Email")]` | `Explore.Infrastructure.Tests`, `Event.API.IntegrationTests` | SMTP config, EmailDispatch outbox drain, Mailpit delivery, and operator replay | Deterministic tests in PR; full runtime in nightly/manual |
| RabbitMQ | `[Category("RabbitMQ")]` | `Explore.Infrastructure.Tests`, targeted runtime tests | Optional EmailDispatch pointer transport, topology, publish confirms, consumer settlement, DLQ replay/parking, and broker fixture readiness | Nightly/manual until reliability is proven |
| Runtime | `[Category("Runtime")]` | Provider-backed integration tests | Tests requiring Docker, a relational engine, broker, Mailpit, or Keycloak | Merge/nightly/manual by cost |
| Stress | stress fixture/category | `Event.API.IntegrationTests` | Rate limiting, retry headers, timeout, and high-volume middleware behavior | Nightly/manual |
| BFF Integration | BFF integration suite/categories | `Explore.Blazor.IntegrationTests` | Cookie auth, token refresh, YARP forwarding, tenant hints, and BFF middleware | Every PR for no-infra tests; explicit runtime lane for Keycloak/Redis-backed tests |
| Manual | `[Category("Manual")]` | Runtime and visual suites | Expensive, operator-reviewed, or artifact-heavy checks that should not block the normal PR lane | Manual/approved baseline lane |

Example TUnit filters:

```bash
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category=Security]"
dotnet test --project tests/Explore.Infrastructure.Tests/Explore.Infrastructure.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category!=Runtime]" --minimum-expected-tests 1
dotnet test --project tests/Explore.Infrastructure.Tests/Explore.Infrastructure.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category=Email]" --minimum-expected-tests 1
dotnet test --project tests/Explore.Infrastructure.Tests/Explore.Infrastructure.Tests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category=RabbitMQ]" --minimum-expected-tests 1
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj --configuration Release --verbosity quiet -- --treenode-filter "/*/*/*/*[Category=Email]" --minimum-expected-tests 1
```

#### Required check, lane floors and budgets

The branch-protection context `run-tests / Build & Test` is the `required-check` job of
`.github/workflows/_build-test.yml`. It always runs, depends on every gating job that runs `dotnet test` or
hosts a declared gate (`analyzed-build`, `static-checks`, `unit-tests`, `infrastructure-tests`,
`setup-live-tests`, `blazor-tests`, `standalone-tests`, `integration-tests`, `database-provider-matrix`; never
the reporting-only `quarantined-tests`, see [Quarantine](#quarantine)) and calls the release engine's
`decide-required-check`. The check passes only when every needed job succeeded, or was skipped because the caller
disabled it; a failed, cancelled or unexpectedly skipped job fails it. The fast jobs run side by side, and inside
each job every step after the build runs whenever the build succeeded, so one red lane never hides another result
(see [CI/CD Governance § Fail-late lanes](CI_CD_GOVERNANCE.md#fail-late-lanes-and-the-always-running-required-check)).

Every `dotnet test` step declares `--minimum-expected-tests`. Microsoft.Testing.Platform exits with code 9 when
fewer tests ran, and skipped tests do not count, so a lane whose filter, discovery or project silently shrinks
fails instead of reporting success. `EnforcementParityTests/EveryTestLaneDeclaresAFloor` enforces the declaration.
A floor is lowered only in the commit that deletes tests, next to that deletion's disposition. Each job's
summary shows one row per lane (outcome, executed count, floor, duration, TRX present or missing), written by
the release engine's `summarize-test-lanes` from the lane's TRX file and the workflow's own command.

Floors were measured on 2026-12-06 at `12527286c4` (CI job `146096774123`; lanes CI had not reached come from
local runs). Durations come from the first two runs of the parallel layout on 2026-12-10: pull-request run
`48437119688` and coverage run `48438848287` (its fast lanes passed apart from one release-engineering test); the
analyzed-build figures also include pull-request run `48476600139`. Each
timeout is the slower measurement plus 50 %. Step timeouts have a 5-minute minimum; job timeouts are rounded up to
the next 5 minutes.

| Job / lane | Floor | Source of the floor | Measured duration | Step timeout |
|---|---:|---|---:|---:|
| `analyzed-build` Build (whole solution, analyzers on) | — | — | 12.8, 14.4 and 16.3 min | 21 min (unchanged cap; 29 % above the slowest run) |
| Lane builds (own projects, analyzers off) | — | — | 2.3 to 3.9 min | 5 min (unit, infrastructure, Blazor), 6 min (SetupLive, Standalone) |
| `analyzed-build` Governance Gates | 69 | CI 57 + 4 parity rules added with the aggregate + 7 census, quarantine and parity tests (test-suite restoration Phase 2) + 1 lane-inventory rule | 6 s | 5 min |
| `analyzed-build` Architecture Tests | 795 | CI 783 + the same 4 + the same 7 + the same 1 | 100 and 104 s | 5 min |
| `setup-live-tests` SetupLive authority security gate | 41 | CI | 15.1 and 10.1 min | 40 min |
| Security workflow, API Security excluding SetupLive | 252 | [CI](https://github.com/islamu-ngo/Event/actions/runs/49055779295/job/150895773428) | 21 min 14 s | 30 min cooperative |
| Security workflow, Cerbos policy contracts | 151 | CI | 45 s | 10 min cooperative |
| Security workflow, SetupLive Security | 41 | [CI](https://github.com/islamu-ngo/Event/actions/runs/49173027153/job/151268540373) | reached all 41 fixture checkpoints before the former 23 min cutoff | 40 min |
| `unit-tests` Application | 5551 | CI | 52 and 67 s | 5 min |
| `unit-tests` Domain | 4317 | CI | 14 and 18 s | 5 min |
| `unit-tests` Distributed Ownership Harness | 255 | CI | 11 and 14 s | 5 min |
| `infrastructure-tests` Infrastructure (`Category!=Runtime`) | 3121 | CI 3114 + 7 `TestDatabaseContractTests` | 8.2 and 9.0 min | 14 min |
| `blazor-tests` Blazor Client | 3857 | local | 80 s | 5 min |
| `blazor-tests` Blazor Integration | 1078 | local | 5.7 and 5.5 min | 9 min |
| `unit-tests` Wire Contracts | 87 | local | 4 s | 5 min |
| `unit-tests` Generated Contract Tooling | 57 | local | 13 and 18 s | 5 min |
| `unit-tests` Diagnostic Commands | 68 | local | 12 and 15 s | 5 min |
| `standalone-tests` Standalone Host (excluding PostgreSQL) | 110 | [CI with coverage](https://github.com/islamu-ngo/Event/actions/runs/49049017589/job/150873496901) | 5 min 52 s CI, 4 min 25 s local | 14 min |
| `standalone-tests` Standalone PostgreSQL Host | 9 | same CI job, bootstrap startup and live replica composition | 11 min 41 s CI, 9 min 19 s local | 14 min |
| `analyzed-build` Release Engineering | 569 | local 534 + 35 decider and summary tests | 30 s | 5 min |
| `integration-tests` Issuance HTTP | 38 | discovery (no skip mechanism) | not yet measured | job budget |
| `integration-tests` Persistence | 12124 (provisional) | 12189 discovered minus 67 tests under provider-conditional `SkipAttribute` subclasses, plus 2 snapshot tests | not yet measured | job budget |
| `integration-tests` API | 9002 | discovery (no skip mechanism) | not yet measured | job budget |
| `integration-tests` Infrastructure Email / RabbitMQ | 112 / 54 | discovery (no skip mechanism) | not yet measured | job budget |
| `database-provider-matrix` lanes | unchanged (1, 2, 6, 16, 1) | provider contract owners; provider-conditional skips vary by engine | not yet measured | job budget |

Until 2026-12-09 every fast step ran in one serial job of about two hours, 60 % of it the SetupLive gate. The first
green pull-request run of the parallel layout finished in 22 minutes of wall time. These measurements predate the
Standalone fixture migration and do not establish timings for the reconciled delivery graph.

The Standalone job runs two serial steps with separate TRX and coverage files.
The eight startup scenarios and the replica composition case share a migrated
PostgreSQL container. The complementary step runs every other non-quarantined
case. The combined minimum rises from 117 to 119 and the job still has 25 minutes for
restore, build, both test steps and evidence collection. The former combined
test step took 8.9 and 7.0 minutes before the fixture migration and timed out
after 14 minutes on the migrated graph. Separate results show which group
failed even if the other group times out.

| Job | Measured | Job timeout |
|---|---:|---:|
| `analyzed-build` | 16.6, 18.2 and 20.8 min | 30 min (unchanged; 9.2 min above the slowest run) |
| `static-checks` | 2.6 and 3.1 min | 10 min |
| `unit-tests` | 5.3 and 7.0 min | 15 min |
| `infrastructure-tests` | 11.8 and 12.9 min | 20 min |
| `setup-live-tests` | 20.4 and 15.2 min | 55 min |
| `blazor-tests` | 10.5 and 10.9 min | 20 min |
| `standalone-tests` | 13.6 and 11.3 min | 25 min |

The distributed security job allows 345 minutes for serial runtime, browser and load selections.
Full topology scenarios allow 30 minutes including migration, seeding and application startup.
Peer rejection cases allow 15 minutes and require both a peer exit and an admission rejection.
In [the hosted run](https://github.com/islamu-ngo/Event/actions/runs/49173027153/job/151268540276),
a peer needed almost six minutes just to migrate and seed. Cancellation alone cannot prove rejection.

The serial `integration-tests` job has a provisional 330-minute limit.
[Coverage Evidence](https://github.com/islamu-ngo/Event/actions/runs/48438848287)
spent 6,608 seconds in Persistence before the old 120-minute job deadline.
API, email and RabbitMQ never started. Record each selection's duration and
completed results before calibrating the final budget and floors. Provider
matrix jobs retain their separate 45-minute limits.

### Multi-provider database verification

`eng/ci/postgresql-test-image.txt` pins the multi-platform PostgreSQL 18 Alpine
image by digest. The workflow checks its static `postgres-image` YAML anchor
against this file before starting dependent jobs. Update both together when
rotating the digest. The integration workflow's PostgreSQL services, the API and
Persistence fixtures, and the direct containers in Distributed and BenchmarkDotNet
use that same pin. The Distributed Security and Performance Smoke workflows
pre-pull the image because those direct containers run without pulling at
creation time. For a local supervised run, preload it on the same Docker
endpoint from the repository root:

```bash
docker --host "$DOCKER_HOST" pull "$(<eng/ci/postgresql-test-image.txt)"
```

When servicing the pin, verify service startup and the affected fixtures on the
new digest. The historical PostgreSQL 16 migration lane keeps its separate
image because it deliberately tests an older engine.

`PostgresMigrationAuthorityIsolationTests.CanonicalMigrationOwnsItsExecutionLeaseWithoutBindingTheCaller`
uses a fresh PostgreSQL cluster with the fixture's declared accounts and selected
credentials to exercise native installation with an unbound caller. This avoids
the general fixture's extra grants. It requires migration completion, unchanged
selected migrator identity and an empty, still-unbound caller context. A second
database in the fixture's cluster is not equivalent: native roles have an exact
database ownership contract, so that probes a different refusal.

The CI database matrix uses real engines for migration/runtime evidence; the
provider-model tests alone are not portability proof.

| Provider lane | CI-tested engine | CI database TLS | Required structured extras |
|---|---|---|---|
| PostgreSQL | 16.14 | `Disabled`, trust false (isolated CI only) | none |
| SQLite | runner-local persisted file | transport-neutral | single instance, local file, WAL, 30-second busy timeout |
| SQL Server | 2022 CU21 on Ubuntu 22.04 | `Required`, trust true (ephemeral CI certificate only) | none |
| MariaDB | 11.4.12 | `Disabled`, trust false (isolated CI only) | `ServerFlavor=MariaDb`, `ServerVersion=11.4.12` |
| MySQL | 8.4.6 | `Disabled`, trust false (isolated CI only) | `ServerFlavor=MySql`, `ServerVersion=8.4.6` |

These are CI-tested baselines, not a promise that every patch/minor engine
version is supported. Production server deployments use verified TLS; the CI
trust bypass/disabled settings are limited to ephemeral isolated services.

The provider contract also verifies physical namespaces: PostgreSQL and SQL
Server use a configured schema with unprefixed application names, while
SQLite, MariaDB, and MySQL use the fixed `ie_` prefix for application and
migration-history tables. Prefix overrides are rejected.

Every lane must:

1. start with a clean database/file and run `Event.MigrationService`;
2. run it again and prove migration/seeding idempotency;
3. exercise the shared provider behavioral contract for CRUD, tenant filters,
   soft delete, transactions, optimistic concurrency, outbox/idempotency,
   paging, provider locks/conflict classification, and Data Protection;
4. start the minimal runtime surface with `Database:Runtime` credentials;
5. use `HostedService` email dispatch on every non-PostgreSQL provider; and
6. retain provider-specific failure logs without connection strings or secrets.

Architecture tests also prove each non-PostgreSQL application/Data Protection
migration project owns generated migrations and the expected provider package.
Generated files are never patched to make a matrix lane pass.

The same five-engine matrix explicitly selects `ExternalApiKeyIssuanceProviderTests`
with a minimum of 14 executed cases and serial test scheduling. These cases use
independent real connections to witness writer or exact-row NOWAIT exclusion while
issuance holds its authorization fence, then execute the normal contender operation.
They also verify metadata-only replay, revoked authority and lost commit acknowledgement.
Each lane retains an `Issuance.trx` report; smoke and general behavior results alone
do not prove these issuance invariants. The matrix job explicitly selects Environment
authority before migration startup, so migration and runtime registration share it.
Environment authority supplies the existing
database inputs and newly generated, masked, process-local signing and identity-fence
keys; no plaintext secret is added to source.

Provider evidence upload uses an unquoted glob inside the YAML block scalar.
Quotes in that block are literal glob characters, not YAML quoting, and omit
TRX files while still allowing database diagnostic logs to produce an artifact.
Verify the downloaded artifact contains the per-provider issuance report rather
than assuming an upload step's success proves report retention.

### Unicode Location Search Provider Corpus

After the production migration service has completed twice on a disposable target,
run the structured-provider entrypoint with that target's authorized `Database:Runtime`
environment. Repeat for PostgreSQL, SQLite, SQL Server, MariaDB, and MySQL:

```bash
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj \
  --configuration Release \
  --treenode-filter '/*/*/PrimaryDatabaseProviderBehaviorContractTests/MigratedProviderExecutesUnicodeAddressSuggestionContract'
```

The corpus checks complete 500-unit text and normalization expansion, authoritative/script
semantics, literal wildcard characters, SQL membership and limit, provider-local ordering,
unsupported revisions, tenant/membership/governance canaries, a two-context stale write
after committed erasure, and four rejected handler PATCH scenarios using real repositories,
settings, and protected provider selections. Only the external Cerbos authorization boundary
is substituted. Invalid-input diagnostics reveal neither original nor derived address text.

Unsupported-revision probes temporarily remove only the two derived-key checks on the
disposable database (SQLite uses its connection-scoped check setting), write an unsupported
revision, assert no suggestion, repair through authorized promotion, and restore the checks.
This is test-only deliberate corruption, never a production fallback or reset procedure.
Seed identities are run-scoped so the structured corpus can repeat without resetting data.

Initial verification on 2026-09-06 used PostgreSQL 18, SQLite, SQL Server 2022 CU26,
MariaDB 11.4.7, and MySQL 8.4.6. All five completed the corpus with zero skips; elapsed
whole-corpus times were approximately 23–25 seconds, including seeding and concurrency
checks. These are local functional observations, not query latency benchmarks or claims
about the distinct CI engine versions above. Query-plan observations must report the
candidate-row scale and distinguish bounded output from substring scan work.

The exact first suggestion command and its typed parameters are replayed by the
existing test interceptor for one warm measurement and a native query plan. Plan
output keeps only operator names, provider, elapsed time, and matching-row count;
SQL text, parameter values, and raw XML/JSON plans are never printed. On the initial
small synthetic corpus (20 location rows before privacy/write canaries, four matches):

| Engine | Warm query, milliseconds | Observed operators |
| --- | ---: | --- |
| SQLite | 0.346 | SEARCH, USE temporary ordering |
| PostgreSQL | 2.826 | Limit, Sort, Hash Join, Seq Scan |
| SQL Server | 4.939 | Top, Sort, Nested Loops, Index Scan, Clustered Index Seek |
| MySQL | 0.926 | ref, eq_ref |
| MariaDB | 0.878 | ref, eq_ref |

These single local observations establish translated execution shape, not production
capacity. SQL Server collects its actual plan through `STATISTICS XML`; the other
engines use EXPLAIN. The substring predicate is not a promised B-tree seek.

### Privacy-erasure authority and restore lane

`EmbeddedPrivacyErasureRecoveryTests` uses a dedicated temporary local file,
not the primary database. It proves private-cache/WAL/busy-timeout storage
policy, restrictive permissions and symlink rejection, authority-first commit,
primary-only restore replay convergence, idempotent restart, dry-run/apply
retention, legal-hold pseudonymization/release, atomic floor movement, and
concurrent append/compaction serialization. Configuration
tests separately prove the one-writer and local-path bounds.

`ExternalDatabasePrivacyErasureAuthorityTests` and
`ExternalDatabasePrivacyErasureRestoreTests` use an explicit application
container plus a distinct authority container. They prove function-only
runtime ACLs, fresh-context concurrent allocation, and the real application-only restore path.
The authority class also proves state/evaluate execution and compact denial
under the runtime role, migrator-only hold-aware atomic floor advancement, and
denial of direct table deletion.
The restore fixture applies application migrations, seeds PII, executes
`pg_dump --format=custom` inside the application container, creates a unique
fixture-owned database from `template0`, and runs `pg_restore --exit-on-error`
without `--clean`. The test observes PII in the restored database before
replay, then verifies re-erasure, one local mirror/checkpoint/outbox convergence,
repeat idempotency, and an exact-field-equivalent authority fact snapshot.
The fixture disposes only its own Testcontainers; it never drops an operator or
user database, volume, container, or backup. This is the proven external application-only restore drill, and the authority database remains untouched throughout it.

The `ExternalDatabase` lane uses distinct primary and authority PostgreSQL
containers and preserves the existing function-only ACL and application-only
restore proof. Run all three focused selectors with a nonzero count; topology
tests remain serialized because they share restore fixtures:

```bash
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/EmbeddedPrivacyErasureRecoveryTests/*" --minimum-expected-tests 1 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/ExternalDatabasePrivacyErasureAuthorityTests/*" --minimum-expected-tests 1 --maximum-parallel-tests 1
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release -- --treenode-filter "/*/*/ExternalDatabasePrivacyErasureRestoreTests/*" --minimum-expected-tests 1 --maximum-parallel-tests 1
```

`Explore.Infrastructure.Tests` intentionally has both fast no-infrastructure tests and Docker-backed runtime tests. Docker-backed classes are `[Explicit]`, so an unfiltered developer run stays fast; a positive `Runtime`, `Email`, or `RabbitMQ` category filter opts into the matching container lane. Use `Category!=Runtime` for the fast local/PR lane. Use the `Email` category when changing SMTP or EmailDispatch behavior; it includes no-container configuration failure tests, Mailpit-backed SMTP/drain tests, and RabbitMQ consumer tests that deliver to Mailpit. Use the `RabbitMQ` category when changing optional broker transport, topology, publish-confirm, consumer settlement, DLQ replay, or parking behavior.

### Native Secret Authority Coverage

Secret authority tests run in the projects that own the behavior:

| Native suite | Coverage |
|---|---|
| `Explore.Infrastructure.Tests/Secrets/` | Selected authority acquisition, borrowed operation lifetime, session-local token maintenance, runtime sources, resolver/shared cache and revision evidence, writers, commitments/status, and prepared Data Protection |
| `Event.Domain.UnitTests/Secrets/` | Secret definition registry and consumer-specific rotation policy invariants |
| `Event.Persistence.IntegrationTests/Database/` | Database binding, bootstrap, migration acquisition, and provider contracts |
| `Event.API.IntegrationTests/`, `Explore.Blazor.IntegrationTests/`, `Event.Standalone.IntegrationTests/` | API, isolated BFF, and Combined serving-host composition/admission |

Use the corresponding project commands in this guide, selecting the affected
classes for bounded work. `SecretKitAuthenticationLifetimeTests` and
`SecretKitBorrowedOperationTests` cover the selected owner's lifetime;
`SharedSecretResolverCacheTests` covers shared cache behavior across scopes;
`SecretKitDataProtectionAdmissionTests` covers asynchronous exact two-value
preparation and fresh-authority readiness. Synchronous Data Protection consumers
read prepared memory, not the network.

Infisical authentication maintenance renews only the selected session's token.
It does not poll application secrets, relogin, or replay operations. Credential
activation follows consumer-specific rollout/restart policy, not generic
rotation factories or compatibility shims.

### Disabled Test Governance

A test is never disabled to get a green run. Do not comment out `[Test]` and do not add `[Skip]` or `[Retry]`: the
governance census counts both attributes under `INV-TEST-004`, whose baseline is zero, so either one fails
`Governance Census`. A test that fails for a reason outside the change is quarantined
([Quarantine](#quarantine)); a test that protects behavior which no longer exists is deleted with a disposition.
No backward-compatibility preservation tests are kept while the project is in development mode: if a test only
protects an obsolete API, DTO shape, route alias or UI behavior, delete it.

Use `[Explicit]` for valid, intentionally opt-in runtime or release-rehearsal tests whose infrastructure or duration makes them unsuitable for an unfiltered developer run. Keep a positive category filter documented so the evidence remains runnable. Below-floor rejection and SQLite compaction are covered in the focused lane; the external PostgreSQL runtime-role scenario remains a container-backed CI/rehearsal check. Infrastructure-gated tests move to a nightly or manual lane through category filters; they never stay hidden from governance.

`Event.Architecture.Tests.CodeHygieneTests` enforces that test source files do not contain commented-out `[Test]` markers.

### Critical Risk Traceability Matrix

| Risk | Primary Test Project(s) | Required Coverage |
|------|--------------------------|-------------------|
| Tenant isolation leaks | `Event.Persistence.IntegrationTests`, `Event.API.IntegrationTests` | EF named filters, repository queries, and API tenant binding |
| Authorization drift | `Event.Application.UnitTests`, `Event.API.IntegrationTests`, `Event.Architecture.Tests` | Handler authorization outcomes, endpoint 401/403/ProblemDetails, Cerbos/fallback parity |
| Infrastructure provider/config drift | `Explore.Infrastructure.Tests`, `Event.Architecture.Tests` | Provider adapters, deployment-mode settings, configuration resolvers, fallback authorization behavior, and governance keys |
| BFF token/header boundary failure | `Explore.Blazor.IntegrationTests` | Server-side token forwarding, setup-secret stripping/replacement, and trusted tenant hint forwarding |
| HAL/UI action mismatch | `Event.API.IntegrationTests`, `Explore.Blazor.Client.Tests` | HATEOAS link policies, response contracts, UI affordances gated by `_links` |
| Relational persistence regression | `Event.Persistence.IntegrationTests` | Provider-specific migrations, query translation, constraints, soft delete, tenant filters, and clean reset |
| Rate limiting/timeout/idempotency regressions | `Event.API.IntegrationTests` | Stress host policies, Retry-After metadata, ProblemDetails, idempotency and request-timeout middleware behavior |
| Accessibility/design-system drift | `Explore.Blazor.Client.Tests`, `Event.Architecture.Tests` | bUnit semantic component checks, structural accessibility guardrails, wrapper behavior |

### Email And Messaging Scenario Matrix

Email tests prove durable state and provider behavior at the lowest layer that can observe each risk. Unit tests can fake SMTP only when the behavior is pure decision logic; integration and runtime tests use real infrastructure such as PostgreSQL, Mailpit, RabbitMQ, and Keycloak.

The approved lifecycle-email workstream retains a stricter reviewed phase gate than the implementation-plan skill default. Each runtime phase runs one Release build and every directly affected full project named in its task ledger. Phases 1 and 7 include `Event.API.IntegrationTests`; they also run the explicit positive `Email` Infrastructure/Mailpit lane and record the exact non-zero test count. A broad OR filter or `--minimum-expected-tests 1` alone is not release evidence for new lifecycle behavior.

| Planned phase | Full project additions beyond the owning lower layers |
|---|---|
| Phase 0B Coop | Infrastructure and API integration plus Architecture |
| Phase 1 recipient delivery | Infrastructure, API integration, Architecture, and explicit Mailpit |
| Phase 4 event/session triggers | Infrastructure, API integration, and Architecture |
| Phase 5 reporter communication | Infrastructure, API, Blazor Client, Blazor BFF, and Architecture |
| Phase 7 reminders | Infrastructure, API integration, Architecture, and explicit Mailpit |

| Scenario | Primary Test Project | Required Evidence |
|---|---|---|
| Direct SMTP to local capture service | `Explore.Infrastructure.Tests` | `SmtpEmailServiceMailpitTests` connects to Mailpit and sends one message; `SmtpEmailServiceConfigurationTests` proves missing SMTP config fails before provider handoff without leaking secrets. |
| SMTP settings resolution | `Explore.Infrastructure.Tests` | `SmtpConfigResolverTests` proves active tenant context reaches the hierarchical settings resolver, system-default and tenant-override values do not share cache entries, required settings fail closed, and defaults are bounded. |
| Basic EmailDispatch drain | `Explore.Infrastructure.Tests`, `Event.Persistence.IntegrationTests` | `EmailDispatchDrainMailpitTests` proves a pending outbox row is claimed, sent through Mailpit, marked `Sent`, records succeeded attempt/completed receipt state, and duplicate consumers produce one Mailpit message; persistence tests cover PostgreSQL state transitions. |
| Tenant pause, retry, dead-letter, unknown, and replay | `Explore.Infrastructure.Tests`, `Event.Persistence.IntegrationTests`, `Event.API.IntegrationTests` | `EmailDispatchDrainServiceTests` covers retry, exhausted dead-letter, timeout-like unknown, and stale-processing recovery behavior; repository/API tests prevent sends while paused, keep failures inspectable, and expose operator actions through authorized HAL links. |
| Quartz and hosted-service triggers | `Event.API.IntegrationTests` | `EmailDispatchQuartzJobsTests` and `EmailDispatchProcessorTests` prove trigger wrappers delegate to the shared drain service and do not own SMTP, RabbitMQ, or payload logic; `EmailDispatchHealthCheckTests` proves Quartz, HostedService, Disabled, and scheduler-disabled readiness states; `QuartzSchemaInitializerTests` and `QuartzSqliteDurableSchedulingTests` prove the embedded DDL is complete, idempotent, non-destructive, and that scheduled state survives a scheduler restart on SQLite. |
| RabbitMQ fixture, topology, and pointer publish | `Explore.Infrastructure.Tests` | `RabbitMqContainerFixtureTests` starts a real broker with AMQP and management diagnostics; `RabbitMqEmailDispatchTransportLiveTests` proves enabled topology declaration, healthy readiness, confirmed publish, mandatory-return outcomes, and pointer-only broker payloads against a real broker; publish metadata is persisted, nack/timeout paths fail safely, and `EmailDispatchRabbitMqHealthCheckTests` proves disabled, healthy-enabled, and unhealthy transport readiness states without leaking secrets. |
| RabbitMQ consume and DLQ replay | `Explore.Infrastructure.Tests` or runtime lane | `RabbitMqEmailDispatchConsumerMailpitTests` proves a valid pointer drains the durable row through real SMTP to Mailpit and ACKs after the durable outcome; malformed and missing-outbox pointers reject to DLQ without sending mail; `RabbitMqEmailDispatchDeadLetterReplayLiveTests` proves replayable rows reset durable state before republish and unsafe payloads park. |

### Generating TRX Reports

When debugging failures, generate detailed reports:

```bash
dotnet test --project <ProjectPath> --configuration Release -- --report-trx --report-trx-filename results.trx
```

## Persistence Hardening Verification

Use [native runtime qualification](testing/NATIVE_RUNTIME_QUALIFICATION.md) to
distinguish fresh migrations from `EnsureCreated`, interpret setup failures,
and qualify original-operation recovery without repeating broad suites.

### Fresh PostgreSQL settings contract bootstrap

Native privilege checks evaluate `MAINTAIN` and its grant option only on
PostgreSQL 17 and later, where that capability exists. PostgreSQL 16 still checks
every existing privilege without passing the unsupported name to PostgreSQL.
Constraint attestation reads `conenforced` through the existing JSON metadata
fallback when older catalogues lack that field; validation state, constraint
shape and enforcement-trigger checks remain independent. An absent field does
not prove that existing rows were validated. These capability corrections add
no application permission, grant or tenant-policy exception.

The declared-capability controls passed on PostgreSQL 16 and 18, and the three
existing unexpected-MAINTAIN denial controls passed on PostgreSQL 18 in the
integrated candidate. The complete PostgreSQL 16 public migration/idempotency
case ended at the FreshEF process wait with cancellation and did not produce a
whole-case pass. The final supported-engine matrix remains pending. This
HEAD-only capability commit projection has not been compiled independently.

The managed-worker settings attestation composes the complete installed Storage,
OrdinarySettings, EventResource and PolicySourceSet trigger cohorts with each
owner's exact readiness checks. Canonical constraints and row-level security must
exist before strict source-catalogue installers run. Recognition of a trigger
does not replace its owner/body/ACL/stamp/target-shape validation or permit an
unknown trigger. The existing worker's fixed column INSERT permissions remain
distinct from forbidden table-wide writes and runtime/public grants.

Storage-probe source validation accepts only the canonical Global policies with
an absent-or-complete worker catalogue. Traversal readiness reuses the unchanged
complete Runtime parent-read guard for `Tenant.Id`; an extra `Tenant.Slug` read
remains forbidden. Shared read projections also compose the fixed Runtime
reference, Actor ownership and catalogue-backed membership SELECT/UPDATE/DELETE
permissions needed by existing application purposes. Actor/publisher catalogue
proof and publication fanout also compose the exact fixed Global preference
profile, retaining their source shape, row security and native-body checks.
The closed composition also includes the fixed worker/outbox delivery INSERT
profile, Runtime storage reconciliation/quarantine readiness, and the existing
API-key and scanner capability catalogue profiles. The resulting nine complete
Global profiles retain their native owner, body, policy and privilege proofs;
composing their mapped relations does not add a grant. Remaining
settings owners reuse the complete registered purpose-profile proofs; relations
outside those mappings and unsupported grants remain forbidden. A matching
relation name or an empty privilege count cannot replace the complete proof.
Within one Mixed guard evaluation, repeated canonical proofs are factored and
reused by its existing relation checks. This retains the same validation and
does not cache authority across operations or bypass native enrollment checks.

Fresh composition installs `PostgresCategoryReadPermissions` after the fixed
lookup catalogue profile. The declared migration identity provisions schema
access and direct, non-grantable Runtime SELECT on exactly the six mapped
Category columns: `Id`, `ConcurrencyStamp`, `MasterCode`, `FullName`, `ParentId`
and `TenantId`. The profile checks model shape, the tenant-qualified parent
relationship and forced tenant RLS. It adds no table-wide read or write, Global
permission or role membership. Shared event-read guards recognize this exact
direct read purpose only when Category belongs to the owner's fixed source
inventory.

Installation retains the originally captured transaction and savepoint. A
failure while the savepoint remains available restores that savepoint and
preserves earlier caller work. After release or uncertain selective restoration,
cleanup aborts the captured physical transaction; it closes the captured
connection if abort fails. Original denial/cancellation and cleanup failures
remain observable together. Unknown commit outcomes and post-commit cleanup
failures do not prove that committed effects were rolled back.

The native evidence consists of separate cohorts: the original class ran 33
cases with 32 passes and one fresh-reader prerequisite failure; the corrected
fresh-reader case later passed alone; the repaired public Runtime detail control
passed separately; and the private-management API control later passed after
its existing fixture bound setup leases and installed the canonical Local
identity writer profile before host construction. The private control reached
private draft graph, disabled action, session/parent and raw Runtime denial
assertions. These receipts do not form a fresh full current 33-case Green run.
A final coherent full Category class and required provider matrix remain
outstanding, and these results do not establish Global storage readiness or a
full current suite pass.

Fresh bootstrap also binds the existing quarantine capability role to the
configured Global role with inheritance enabled, role switching disabled and
membership administration disabled. The real Global positive must obtain this
binding from the installer; a test-only `GRANT` cannot manufacture eligibility.
Other purpose privileges remain unchanged.

The outer Npgsql migration seeding context clones its existing options and uses
supported EF statement batches of one. The Core mapped context retains its
ordinary batching. This purpose-limited selection preserves the existing Save
transaction, retries, command timeout and native guards; it is not the temporary
120-second diagnostic command setting. Permanent controls must verify preserved
options, all seeded rows after success, and no seeded rows after a later batch
fails. Their actual native execution remains required.

Permanent canaries add an unknown Global policy or grant an extra read, verify
refusal without implicit
cleanup, then explicitly restore the test target. These compositions do not grant
arbitrary application privileges.

These changed native body fingerprints target a **fresh development bootstrap**.
Older installed bodies remain rejected by fail-closed validation; this change
provides no supported in-place transition from them and performs no automatic
reset or data deletion. See the [operator development-bootstrap boundary](../public/documentation/readme/configuration-and-operations/backup-restore-upgrade.md#postgresql-settings-contract-development-bootstrap).

`PostgresMigrationPrerequisiteTests` selects both public migration paths twice in
an owned nondefault PostgreSQL schema. Its negative cases disable canonical
triggers, add an unknown trigger and escalate Global INSERT rights, then verify
refusal without implicit repair before explicit test restoration. Fresh-path
execution and the existing Global reattestation selection remain required
runtime gates; source review or two fresh invocations alone cannot prove an
upgrade from older installed bodies. No user database is modified by this
verification.

Run provider classes separately. Combining long-lived container classes in one
tree filter can bypass the intended TUnit isolation and obscure which engine
failed.

```bash
# SQL Server, MariaDB, and MySQL generated-initial/runtime behavior
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj \
  --configuration Release --no-build -- \
  --treenode-filter "/*/*/*ContainerizedPrimaryDatabaseProviderBehaviorContractTests/*" \
  --minimum-expected-tests 3

# Real row fences and transaction/session named locks
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj \
  --configuration Release --no-build -- \
  --treenode-filter "/*/*/*AdmissionAuthorityRowFenceProviderTests/*" \
  --minimum-expected-tests 6
```

The PostgreSQL performance lane sets
`PERSISTENCE_QUERY_BASELINE_OUTPUT` to a temporary file and executes these
classes one at a time:

- `EmailDispatchOutboxTransitionRepositoryTests`
- `NotificationFanoutOccurrenceRepositoryTests`
- `RegistrationInventoryHoldConcurrencyTests`
- `WebhookPublicationClaimRepositoryTests`
- `PaymentReconciliationPostgreSqlClaimTests`

Each recorded line contains only operation code, command count, maximum
projection/parameter count, duration, elapsed time, and cardinality. SQL,
parameter values, connection strings, and entity identifiers are never
retained.

## Architecture Tests

### Executable Architecture Contracts

Architecture tests enforce rules through compiled assembly/type relationships,
reflection, runtime endpoint and dependency-injection metadata, HTTP/HAL
behavior, or parsed machine-consumed schemas. They must not freeze raw C#,
Razor, CSS, Markdown prose, class-name inventories, line counts, or historical
debt allowlists.

`CleanArchitectureTests.Persistence_DeclaredStorageContracts_ShouldNotExpose_ApplicationDtos`
checks declared Persistence fields, properties, method results/parameters and
constructor parameters, plus Application persistence-port outputs. It traverses
generic arguments and element types and excludes compiler-generated types and
their nested implementation types. This protects the actual storage contract
without treating a compiler's captured original command as a presentation result.
Original immutable request inputs retain their existing custody checks; handlers
map Domain operations or neutral completion facts to public DTOs only after the
original storage owner completes. This test does not replace transaction,
cleanup, authorization or real-provider execution evidence.

Structured manifests are appropriate only when they are shipped
machine-consumed contracts or generator inputs and the test derives the
complete current surface independently. A stale historical exemption is not a
contract. When no executable seam can prove a style preference, use an analyzer
or review guidance instead of a source-text test.

Product tests never consume `AGENTS.md`, `.agents/**`, Markdown under `docs/`,
active plans/tasks/evidence, journals, or skill prose. If automation consumes a
machine-readable artifact, validate it through the consuming parser or an
explicit tool under `eng/`. Documentation generators are invoked directly and
must not masquerade as TUnit tests.

Blazor component tests use generic bUnit rendering and typed parameter builders
for every compile-time-known public component. `DynamicComponent` is reserved
for product behavior that genuinely chooses a component descriptor at runtime;
those tests provide the descriptor with `typeof` and typed parameter names, or
exercise the owning parent behavior. Tests invoke non-public load, toggle, and
save actions through rendered controls instead of reflection.

The repository-owned Roslyn assurance audit is the recurrence guard for changed
test code. It reports category and bounded syntax location only—never source
excerpts or values—and carries no historical file allowlist:

```bash
dotnet run --project eng/tools/Explore.AssuranceAudit/Explore.AssuranceAudit.csproj \
  --configuration Release -- . --changed-from HEAD
```

The audit rejects runtime-selected reflective behavior, reflective construction
that bypasses a compile-time contract, and token assurance over product source
or documentation. Compiled endpoint/type/EF metadata and parsed JSON, YAML,
schema, and project artifacts remain valid assurance seams.

The persistence mode resolves EF and ADO operations from evaluated compilations,
including aliases, provider overrides, delegates and wrapper calls. Export each
owning project with `PersistenceAuditInputs.targets` and the explicit
`ExportPersistenceAuditInputs` target. That target rebuilds the project before
marking its source-generator manifest ready; ordinary incremental builds cannot
certify a missing generator export. Store the resulting JSON outside tracked
source. For example, from the worktree root:

```bash
dotnet msbuild eng/tools/Explore.AssuranceAudit/Explore.AssuranceAudit.csproj \
  -target:ExportPersistenceAuditInputs -property:Configuration=Release \
  -property:EmitCompilerGeneratedFiles=true \
  -property:CompilerGeneratedFilesOutputPath=obj/persistence-audit-generated \
  -property:CustomAfterMicrosoftCommonTargets="$PWD/eng/tools/Explore.AssuranceAudit/PersistenceAuditInputs.targets" \
  -getProperty:MSBuildProjectFullPath,AssemblyName,DefineConstants,LangVersion,AllowUnsafeBlocks,OutputType,EmitCompilerGeneratedFiles,CompilerGeneratedFilesOutputPath,PersistenceAuditExportReady \
  -getItem:Compile,ReferencePath,PersistenceAuditGeneratedCompile -verbosity:quiet -nologo \
  > "$TMPDIR/persistence-audit-inputs.json"
dotnet eng/tools/Explore.AssuranceAudit/bin/Release/net10.0/Explore.AssuranceAudit.dll \
  . --persistence eng/tools/Explore.AssuranceAudit/persistence-capabilities.json \
  "$TMPDIR/persistence-audit-inputs.json"
```

Supply all relevant runtime and native-test compilations together. An allowed
capability names its exact assembly and method, approved API declaration IDs,
provider gap, identifier/parameter handling, and an actual TUnit test owner.
Missing symbols, incomplete exports, stale grants and dynamic dispatch fail the
audit. The initial policy grants no exceptions; this mode exposes inherited SQL
workflows as violations while their replacement proceeds. Passing the tool's own
compilation is an input-path check, not repository-wide persistence qualification.


`Event.Architecture.Tests` enforces project-wide conventions through reflection-based tests. These are not optional — they are CI gates.

### Convention Categories

| Category | What It Enforces |
|----------|-----------------|
| **Layer Dependencies** | Clean Architecture rules: Domain has no upstream references, Application references only Domain |
| **Naming Conventions** | Handler suffixes, validator suffixes, specification naming |
| **Accessibility** | Routable pages contain `<h1>`, MainLayout has skip-link, landmarks, ARIA live regions |
| **CSS Direction** | Scoped CSS avoids physical direction properties (`margin-left` → `margin-inline-start`) — advisory |
| **Authorization Parity** | Every resource kind has a Cerbos policy and fallback case |
| **ABOUTME Headers** | All C# files start with `ABOUTME:` comments |
| **Test Suite Governance** | Disabled tests use explicit skip metadata, never commented-out `[Test]` markers |

### Accessibility Convention Tests

These tests verify structural accessibility requirements:

- `RoutablePages_MustContainH1Heading` — every routable page has an `<h1>` (excludes settings wrapper pages where `<h1>` is in the active tab)
- `MainLayout_MustContainSkipLink` — skip navigation link present
- `MainLayout_MustContain_MainLandmark` — `<main>` element exists
- `MainLayout_MustContain_HeaderLandmark` — `<header>` element exists
- `MainLayout_MustContain_NavigationLandmark` — `<nav>` with `aria-label` exists
- `MainLayout_MustContain_AriaLiveRegions` — polite and assertive live regions present
- `ScopedCss_MustNotUsePhysicalDirectionProperties` — advisory, tracks RTL readiness
- `ScopedCss_MustNotUsePhysicalPositionProperties` — advisory, tracks RTL readiness

### Authorization Parity Tests

`AuthorizationParityTests` checks the compiled resource catalog and parsed
Cerbos policy, schema and derived-role artifacts. Missing artifact roots fail
closed, and YAML comments cannot substitute for policy identifiers. These
artifact checks do not establish runtime authorization behavior.

Infrastructure tests exercise the real Local evaluator's allow/deny corpus,
dedicated event-resource ceilings, ticket and paid-commerce boundaries, and
persisted principal enrichment. Captured Cerbos SDK projections verify typed
request facts; the native Cerbos CLI policy tests separately execute policy
outcomes. Neither the captured SDK seam nor artifact parsing proves a live PDP
request. API permission-action and missing-action controls exercise the actual
HAL adapter and link assembly without claiming an HTTP round trip.

Keep these evidence seams distinct. Source-token or method-presence checks are
not runtime authorization proof; final affected-project and provider gates
remain separate requirements.

## TDD Workflow

TDD is the default unless explicitly allowed to skip.

1. **Write a failing test** — define expected behavior
2. **Run to confirm failure** — test must fail for the right reason
3. **Write minimal code** — just enough to pass
4. **Run tests** — all must pass
5. **Refactor** — improve code with tests green

## Test Conventions

### Do

- Test one behavior per test method
- Use descriptive test names: `MethodName_Condition_ExpectedResult`
- Use real data and APIs in integration tests — avoid mocks in end-to-end flows
- Run all required project-level test projects before submitting a PR; never use solution-level `dotnet test`
- Keep test output pristine — no unexpected warnings or stack traces
- Prefer deleting unnecessary or backward-compatibility-only tests over preserving obsolete behavior

### Do Not

- Delete failing tests to make the suite pass
- Commit with broken tests
- Use mocks when the test targets an in-process integration seam; use explicit runtime tests for provider behavior
- Create ad-hoc test scripts — use the test projects
- Skip architecture tests — they are CI gates
- Comment out `[Test]` attributes to hide failing tests
- Add backward-compatibility tests for obsolete behavior while the project is in development mode

## Test Data And Fixtures

The registration finalization/consent, PostgreSQL model-constraint, and location
privacy/token-visibility fixtures bind container bootstrap passwords through
`PostgresTestRoleBootstrap.ReadBootstrapPassword`. Inject the documented
`DATABASE_MIGRATOR_PASSWORD` authority before running these native cases; missing
or blank input fails before container creation. There is no default password or
sibling-role fallback. Purpose-specific runtime logins remain separate from this
bootstrap authority, and their ephemeral credentials must never appear in logs.

`TypedPersistenceFixtureTests` exercises finalization arrangements with relational
constraints enabled: missing submission evidence and cross-tenant lineage must
fail, while complete participant/applicability graphs and both callback arrival
orders persist correctly. These SQLite cases reuse the native test scenarios;
they do not qualify PostgreSQL role admission, lease contention or lock behavior.

- **Domain unit tests**: construct entities directly with valid state
- **Application unit tests**: use in-memory fakes or builder patterns for repositories
- **Integration tests**: use the real database with test containers or Docker infrastructure
- **API integration tests**: use `WebApplicationFactory` with the full middleware pipeline

## CI Pipeline Integration

The standard CI pipeline runs the fast test projects on every PR; integration-enabled callers run PostgreSQL-backed suites separately. GitHub Actions restore steps use `dotnet restore --locked-mode`, so package input changes must include matching `packages.lock.json` updates. The pipeline:

1. Restores dependencies
2. Builds in Release configuration
3. Runs each fast test project sequentially (not solution-level). `Explore.Infrastructure.Tests` uses `Category!=Runtime` in the fast lane so Docker-backed provider tests do not become an implicit required gate.
4. Publishes TRX evidence for CI troubleshooting
5. Fails the PR if any test project reports failures
6. Selected Architecture tests run immediately after the build and coverage-directory preparation, before the retained SetupLive security gate and unit suites (no infrastructure needed). Early structural failure blocks the job; skipped runtime suites are not passing evidence, and a successful Architecture run does not replace any later selected gate.

Integration-enabled callers additionally run focused infrastructure runtime categories as evidence. The `Email` lane starts Mailpit through Testcontainers and publishes `Explore.Infrastructure.Tests.Email.trx`; the `RabbitMQ` lane starts the RabbitMQ management image, may also start Mailpit for consumer delivery assertions, and should publish `Explore.Infrastructure.Tests.RabbitMQ.trx` with container diagnostics.

Nightly/manual runtime lanes are intentionally advisory until reliability data proves they can be merge-blocking:

- `.github/workflows/security-tests.yml` and `.github/workflows/cerbos-policy-check.yml` also run on schedule so auth, Keycloak, Cerbos, and policy contracts are exercised even when no matching path changes occur.
- Runtime-lane failures retain artifacts for debugging rather than forcing an immediate local rerun.

Required vs advisory gate policy, branch-protection guidance, and artifact retention expectations are maintained in [CI_CD_GOVERNANCE.md](CI_CD_GOVERNANCE.md).

The supplementary `Focused Grant Settlement` workflow executes the 22 grant
settlement regressions even when an unrelated Architecture failure prevents the
main lane from reaching persistence tests. It selects `ReadGrantSettlement*`
in `ModerationCaseNativeProofTests` (minimum 8) and
`Adjudicated_grant_settlement*` in `ModerationNoticeReadTests` (minimum 14),
retaining separate TRX files. This SQLite evidence does not replace any required
check, execute the full provider matrix, or make skipped suites passing evidence.

Rate limiting is automatically disabled in the `Testing` environment — all rate limit policies are replaced with `NoLimiter`.

## Related

- [GETTING_STARTED.md](GETTING_STARTED.md) — setup and first run
- [ARCHITECTURE.md](ARCHITECTURE.md) — layer rules enforced by architecture tests
- [ACCESSIBILITY.md](ACCESSIBILITY.md) — WCAG requirements tested by convention tests
- [CONTRIBUTING.md](CONTRIBUTING.md) — PR validation checklist
- [QUICK_REFERENCE.md](QUICK_REFERENCE.md) — constraints tested by architecture tests
- [DOCUMENTATION_ARCHITECTURE.md](DOCUMENTATION_ARCHITECTURE.md) — documentation metadata, source anchors, and quality gates

## API Integration Test Host Profiles

The API integration tests use a **three-host-profile model** to balance speed, fidelity, and isolation.

| Profile | Database | Rate Limiting | Purpose |
|---|---|---|---|
| **Contract** | EF InMemory | Disabled | Fast API surface validation: serialization, HAL structure, ProblemDetails, content-type, Prefer headers |
| **RealRuntime** | PostgreSQL (Testcontainers) | Disabled | Production-faithful behavior: persistence, tenant isolation, auth families, migrations |
| **Stress** | PostgreSQL (Testcontainers) | Enabled (low thresholds) | Timing-sensitive: rate limiting enforcement, 429 response format |

These profiles are correctness tests, not performance benchmarks. Runtime benchmark runs live in [BENCHMARKS.md](BENCHMARKS.md) and use BenchmarkDotNet so contributors can compare relative endpoint cost, allocations, and diagnoser output under controlled runs.

### Fixture Architecture

API and BFF integration tests generate runtime-only credentials;
never supply fixed passwords, client secrets, signing keys, or usable API keys.
The checked-in Keycloak test realm contains identity, role, and verification
facts only. Each Keycloak fixture injects its own generated credentials into an
in-memory `JsonNode` copy and maps serialized bytes into the container. Token
clients and browser-login tests consume that same fixture's credentials; rotation
tests restore the originating fixture's secret, not a repository constant.
The external-API mock JWT authority shares one generated key between signing and
validation. PostgreSQL fixtures pass runtime container connection material through
`TestDatabaseConfiguration`; in-memory hosts do not need DB or S3 credential defaults.
Fixtures that need a shared generated setup value retain it only for their
class/replica scenario. Any test that mutates process environment must serialize
globally and restore prior values in lifecycle hooks, including failures.

Onboarding HTTP tests use `OnboardingWebApplicationFactory` with a unique SQLite
file under the test process's temporary directory. It reuses production provider
composition, including transaction-completion interceptors that release named
locks, and deletes its own file after disposing its unpooled connection. An
in-memory replacement cannot prove this transaction lifecycle. Fixtures seed
UUIDv7 user identities and issuer-bound external-login keys; a session ID or
unlinked internal-user claim is not account authority.

Inject disposable `SETUP_SECRET` for the onboarding HTTP factory through the
environment key documented in `.env.example`; that factory does not mutate
process-wide secret values. Container-owned Keycloak rotation tests use their
fixture's generated client secret consistently and verify successful restoration.
CI-generated secret values must be masked. Keep real operator credentials out
of test runs and logs; no repository or operator secret access is required.

```
Event.API.IntegrationTests/
├── Builders/           # Fluent entity builders (TenantBuilder, UserBuilder, ActorBuilder, EventBuilder)
├── Fixtures/           # WebApplicationFactory + TUnit fixtures
│   ├── ContractApiFixture.cs             (PostgreSQL by default, migrated SQLite for OpenApiContractFixture)
│   ├── RealRuntimeApiFixture.cs          (PostgreSQL, production-faithful)
│   ├── StressApiFixture.cs               (PostgreSQL, rate limiting enabled)
│   ├── PostgreSqlApiFixtureBase.cs       (abstract base for PG fixtures)
│   ├── PostgreSqlApiWebApplicationFactory.cs
│   └── TestHostProfile.cs               (profile constants)
├── Features/           # Test classes organized by feature
│   ├── Hateoas/        # HAL contract + scenario tests
│   └── ...
├── Helpers/            # Assertion helpers (ProblemDetailsAssertions)
└── Seeds/              # Business-readable scenario seeds
```

### Database Lifecycle (PostgreSQL Fixtures)

```
Container start → provision (migrations, provider contracts, lookup seed) → capture rows and sequences

Per test: restore them in one transaction → seed scenario data → execute test
```

This is the lifecycle of the API fixtures. `PostgreSqlContainerFixture` in `Event.Persistence.IntegrationTests` still
resets by deleting rows (`PostgreSqlDatabaseReset`).

`PostgreSqlDatabaseSnapshot` (`tests/Event.Testing.Persistence`) keeps the rows (binary `COPY`) and sequence values
of the provisioned database. A restore switches off the `ENABLE ALWAYS` guard triggers, truncates every table,
copies the rows back and switches the triggers on again, all in one transaction, so no other session sees them
disabled and every test still runs fully guarded. A reset that deletes and seeds again pays every catalogue guard on
every test: for the Setup Live gate that was about 95 of every 99 seconds of per-test setup on the CI runner (run
`48268020561`).

Do not replace this with a `CREATE DATABASE … TEMPLATE` clone. The catalogue guards treat a function owned by their
roles in any other database of the cluster as authority drift, so a second provisioned copy, template included,
makes every guarded write fail with `mixed_settings_authority_drift`. The same rule means one PostgreSQL cluster
holds one provisioned Event database. A restore covers rows and sequences only; schema changes a test makes remain.
Tests that share one fixture database stay `[NotInParallel]`.

The bare `RecipientDeliveryMigrationContainerFixture` leaves migrations and
scenario setup to its caller. Its ordinary default remains PostgreSQL 18. The
existing test selector `EVENT_PERSISTENCE_TEST_POSTGRES_PROFILE=PostgreSql16`
chooses the fixture's checked-in PostgreSQL 16.14 image digest; arbitrary image
selection is not supported. The PostgreSQL 16 profile requires the existing
validated Linux assurance ownership context. Before constructing a container,
the fixture durably records its intended name and labels, then uses the validated endpoint
and cached image without pulling. Instrumented PostgreSQL 18 follows the same
protocol; an ordinary PostgreSQL 18 run with both ownership inputs absent keeps
its existing behavior without ownership records.
Disposal joins active initialization and attempts stop and disposal independently;
a stage record alone proves neither successful creation nor complete cleanup.

The declared-capability guard control has passed on actual PostgreSQL 16 and 18
in the integrated candidate. It proves an ordinary callable baseline before
checking an unavailable capability on PostgreSQL 16 or a retained grant option
on PostgreSQL 18. The complete public migration/idempotency case on PostgreSQL 16
and three unexpected-MAINTAIN denial controls remain separate, pending verification.

### Testcontainers Benchmarks Versus Tests

The PostgreSQL migration worker submits missing fixed system settings in
parameterized groups of up to six. The settings and provisioning policy revisions share
the original savepoint. `PostgreSqlSettingSeedTests` removes two defaults
inside a transaction, edits a third value and runs reconciliation twice.
It checks the restored IDs, one revision advance per missing source, preservation
of the operator edit and rollback. Use the native benchmark's `SeedLookups`
checkpoints to compare setup durations. A completed migration alone does not
count as a completed benchmark.

`Event.Benchmarks` has a PostgreSQL/Testcontainers API benchmark lane that intentionally borrows the integration-test infrastructure shape without becoming a test project:

| Concern | API Integration Tests | PostgreSQL API Benchmarks |
|---|---|---|
| Goal | Prove correctness: status codes, HAL contracts, auth behavior, tenant isolation, migrations, and persistence rules. | Compare endpoint cost through ASP.NET Core `TestServer`, EF Core, Npgsql, and PostgreSQL for performance work. |
| Runner | TUnit via `dotnet test --project ...`; never solution-level `dotnet test`. | BenchmarkDotNet via `dotnet run --configuration Release --project tests/Event.Benchmarks/Event.Benchmarks.csproj -- --filter "*ApiEndpointPostgreSqlBenchmarks*"`. |
| Database setup | PostgreSQL Testcontainer, `MigrateAsync()`, lookup seeding, snapshot restore per test. | PostgreSQL Testcontainer in BenchmarkDotNet `GlobalSetup`, production migration and lookup seeding, then benchmark-owned event data. |
| Measured body | Assertions and scenario behavior; setup and assertions are part of the test. | Timed method only sends the HTTP request and reads the response; container start, schema creation, and seeding are outside measured iterations. |
| Caching/auth | Uses profile-specific auth, Cerbos, rate-limit, and reset conventions according to the test purpose. | Uses benchmark auth and allow-all authorization; PostgreSQL suite disables output-cache replay with a no-op store so controller/handler/EF/Npgsql/PostgreSQL work remains visible. |

Use integration tests when behavior must be proven. Use the PostgreSQL API benchmark when the question is whether an implementation change makes representative read endpoints faster, slower, or more allocation-heavy. Benchmark numbers are relative evidence from one controlled run, not production SLOs or load-test proof.

### Builders vs Seeds

| Concept | Purpose | Location |
|---|---|---|
| **Builders** | Low-level entity construction with fluent API and sensible defaults | `Builders/` |
| **Seeds** | Business-readable named scenarios that compose builders and persist to DB | `Seeds/` |

Tests call seeds (not builders directly) for readability. Seeds handle circular dependency resolution (e.g., User → Actor → User.ActorId).

### Writing New API Integration Tests

```csharp
[ClassDataSource<RealRuntimeApiFixture>(Shared = SharedType.PerAssembly)]
[NotInParallel("RealRuntimeDb")]
public class MyFeatureTests(RealRuntimeApiFixture fixture)
{
    [Test]
    public async Task MyScenario()
    {
        await fixture.ResetDatabaseAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExploreDbContext>();
        var tenant = await TenantScenarioSeed.SeedActiveTenantWithUserAsync(db);

        var response = await fixture.Client.GetAsync("/api/event");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }
}
```

Key conventions:
- **`[NotInParallel]`** — Required for PostgreSQL tests. Use `"RealRuntimeDb"` or `"StressDb"`.
- **Primary constructors** — Prefer `public class MyTests(FixtureType fixture)`.
- **Reset before seed** — Every test calls `ResetDatabaseAsync()` then seeds its own data.
- **Auth helpers** — `CreateAuthenticatedRequest()`, `CreateInstanceAdminRequest()`, `CreateTenantAdminRequest()` on all fixtures.

### Anti-Patterns

- Do not share data across tests — each test resets and seeds its own.
- Do not assert `IsNotEqualTo(InternalServerError)` — assert the exact expected status code.
- Do not guard assertions with `if (items.Length > 0)` — seed data to guarantee items exist.
- Do not use `EnsureCreated()` for PostgreSQL test fixtures. The API benchmark also provisions its schema through the production migrator before measuring requests.
- Do not test non-existent endpoints.
- Do not test auth gates in isolation when covered by auth-family matrix tests.

### API Contract Snapshot Tests

Contract snapshots live in the **Contract** host profile and use `Verify.TUnit` against the EF InMemory API surface. They are for stable HTTP response contracts such as HAL links, collection envelopes, and RFC 7807 ProblemDetails shapes.

Snapshot rules:

- Commit `.verified.*` files under the feature snapshot directory; these are the reviewed API contract baselines.
- Never commit `.received.*` files. Treat them as review artifacts generated when a response contract changes.
- Scrub volatile fields before verification (`traceId`, `timestamp`, `correlationId`, generated cache-busters, and similar request-specific values).
- Update snapshots only when the API contract change is intentional and reviewed alongside the endpoint implementation.
- Keep Docker/PostgreSQL-dependent snapshots separate from Contract-profile snapshots; real-runtime snapshot coverage is optional and should be added only when the environment can run the required infrastructure.

Run focused snapshot tests with TUnit tree filters. Example:

```bash
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/*/EventList_AnonymousContract_MatchesSnapshot" \
  --minimum-expected-tests 1
```

## Blazor Client Tests (Explore.Blazor.Client.Tests)

Tests Blazor component rendering, service behavior, accessibility compliance, and UI interaction patterns using [bUnit](https://bunit.dev/).

### Test Harness Architecture

The shared `BlazorTestContext` extends `Bunit.TestContext` with:

| Feature | Description |
|---------|-------------|
| **Strict JSInterop** | bUnit default — throws on unconfigured JS invocations. Only approved MudBlazor and app-specific handlers are pre-configured. |
| **MudBlazor service mocks** | Concrete mock classes (`MudBlazorTestMocks.cs`) registered BEFORE `AddMudServices()` so `TryAdd*` skips JS-dependent services. |
| **Opt-in service groups** | `AddShellStateMocks()`, `AddGroupServiceMock()`, `AddAllDefaultMocks()` — test files opt in to services they need. |
| **Auth builders** | `AuthenticationTestBuilder` (fluent), `AuthenticationScenarios` (factory), `AuthenticationTestConstants` (IDs/roles). |
| **Settings builder** | `PublicExperienceSettingsBuilder` for feature flags, branding, analytics, and module configuration. |

### Choosing the Right Test Layer

| Question | If Yes → | If No → |
|----------|----------|---------|
| Does the behavior require a real browser (JS execution, cookies, redirects)? | Perform focused manual browser QA and cover the server/component seams below | ↓ |
| Does the test need the full BFF middleware pipeline (auth, tenant routing)? | `Explore.Blazor.IntegrationTests` | ↓ |
| Does the test exercise component rendering, service behavior, or accessibility? | `Explore.Blazor.Client.Tests` | ↓ |
| Does the test verify domain logic or handler behavior? | `Event.Application.UnitTests` or `Event.Domain.UnitTests` | Reconsider if a test is needed |

### Writing New Blazor Component Tests

```csharp
public class MyComponentTests : IDisposable
{
    private readonly BlazorTestContext _ctx;

    public MyComponentTests()
    {
        _ctx = new BlazorTestContext();
        _ctx.AddShellStateMocks();  // opt in to what you need
    }

    public void Dispose() => _ctx.Dispose();

    [Test]
    public async Task Render_WhenAuthenticated_ShowsUserName()
    {
        _ctx.SetAuthenticatedUser(Guid.NewGuid(), "Jane Doe");
        var cut = _ctx.RenderMudComponent<MyComponent>();

        await Assert.That(cut.Markup).Contains("Jane Doe");
    }
}
```

### Approved Patterns

- **Interaction-driven tests** — click buttons, fill inputs, trigger callbacks via rendered elements
- **Public API verification** — assert via `cut.Instance.PublicMethod()` or rendered markup
- **Behavioral assertions** — test what the user sees, not implementation details
- **`WaitForAssertion`** — for async lifecycle (service calls in `OnAfterRenderAsync`)
- **`SetParametersAndRender`** — re-render with new parameter values to test reactivity
- **Fluent auth builders** — `AuthenticationScenarios.Admin().Build(ctx)` for auth setup
- **Settings builder** — `new PublicExperienceSettingsBuilder().WithBranding("My Brand").WithIslamicModule(true)`
- **`NavMenuTestServices.Register(ctx)`** — for tests rendering components that depend on NavMenu services

### Anti-Patterns (Disallowed)

| Pattern | Why It's Disallowed | What To Do Instead |
|---------|--------------------|--------------------|
| `JSInterop.Mode = JSRuntimeMode.Loose` | Masks missing JS call handlers; failures appear only at runtime | Keep strict mode; add explicit `SetupVoid` / `Setup<T>` handlers |
| `GetMethod("Private", BindingFlags.NonPublic)` | Couples tests to implementation; breaks on refactoring | Test through UI interaction or public API |
| `GetField("_privateField", BindingFlags.NonPublic)` | Same as above | Verify via rendered markup or public state |
| Ambient service registration in constructor | Hides dependencies; tests pass for wrong reasons | Use opt-in helpers (`AddShellStateMocks()`) |
| `if (condition) throw` assertions | Not TUnit-native; no structured failure reporting | Use `await Assert.That(x).Contains(y)` |
| Snapshot-style markup equality | Brittle; breaks on any MudBlazor version update | Assert specific elements, classes, or text content |

## BFF Integration Tests (Explore.Blazor.IntegrationTests)

Tests the Blazor Server BFF layer: middleware pipeline, auth endpoints, and delegating handler chain.

### Architecture

```
Explore.Blazor.IntegrationTests/
├── Fixtures/           # WebApplicationFactory + test auth handler
│   ├── BlazorBffWebApplicationFactory.cs  (InMemory DB, mock auth, mock resolver)
│   ├── TestAuthHandler.cs                 (X-Test-Auth header → ClaimsPrincipal)
│   └── TenantTestController.cs            (test-only controller for middleware assertions)
├── Endpoints/          # BFF auth endpoint tests
│   └── BffAuthStatusTests.cs
├── Handlers/           # DelegatingHandler unit-style tests
│   ├── AccessTokenForwardingHandlerTests.cs
│   ├── CorrelationIdDelegatingHandlerTests.cs
│   ├── SetupSecretForwardingHandlerTests.cs
│   ├── TenantHeaderForwardingHandlerTests.cs
│   └── CapturingHandler.cs               (shared test double)
└── Middleware/          # Middleware pipeline tests
    └── PathTenantResolverMiddlewareTests.cs
```

### Test Host

`BlazorBffWebApplicationFactory` uses `WebApplicationFactory<Program>` with:

- **Environment**: `Testing` (disables rate limiting)
- **Auth**: Cookie + OIDC replaced with `TestAuthHandler` (header-based claims)
- **Database**: EF InMemory replacing Npgsql
- **Cache**: `DistributedMemoryCache` replacing Redis
- **Auth schemes**: Mock `IDynamicAuthSchemeManager` (empty provider list)
- **Tenant resolver**: Mock `IResolverConfigService` (PathEnabled=true, PathPrefix="/t")

### Handler Tests

Handler tests use `CapturingHandler` — a test double that captures outgoing requests and returns `200 OK`. Each handler is tested in isolation with `HttpMessageInvoker`:

```csharp
var handler = new TenantHeaderForwardingHandler(mockAccessor, mockHttpContextAccessor)
{
    InnerHandler = new CapturingHandler()
};
var invoker = new HttpMessageInvoker(handler);
var response = await invoker.SendAsync(request, CancellationToken.None);
// Assert captured request headers
```

### Writing New BFF Integration Tests

```csharp
public class MyBffTests
{
    private readonly BlazorBffWebApplicationFactory _factory = new();

    [Test]
    public async Task MyEndpoint_WhenAuthenticated_ReturnsExpected()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Auth",
            TestAuthHandler.CreateAuthHeaderValue(Guid.NewGuid(), "Test User"));

        var response = await client.GetAsync("/auth/status");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }
}
```

### Ticket Purchase Public-Surface Slices

```bash
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*TicketPurchaseGovernanceApiTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1

dotnet test --project tests/Explore.GeneratedContracts.Tests/Explore.GeneratedContracts.Tests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*TicketPurchaseGeneratedContractTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1

dotnet test --project tests/Explore.Blazor.IntegrationTests/Explore.Blazor.IntegrationTests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*TicketPurchaseGovernanceBffTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1

dotnet test --project tests/Explore.Blazor.Client.Tests/Explore.Blazor.Client.Tests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*TicketPurchaseGovernanceComponentTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1
```

These slices jointly verify server-owned public input, HAL/OpenAPI shape, generated-client headers and mutability, antiforgery/cookie/capability behavior, tenant-spoof exclusion, private caching, accessible scope selection, and HAL-only UI affordances.

### Participant Readiness Public-Surface Slices

```bash
dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*ParticipantReadinessApiTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1

dotnet test --project tests/Explore.GeneratedContracts.Tests/Explore.GeneratedContracts.Tests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*ParticipantReadinessGeneratedContractTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1

dotnet test --project tests/Explore.Blazor.IntegrationTests/Explore.Blazor.IntegrationTests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*ParticipantReadinessBffTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1

dotnet test --project tests/Explore.Blazor.Client.Tests/Explore.Blazor.Client.Tests.csproj \
  --configuration Release --verbosity quiet -- \
  --treenode-filter "/*/*/*ParticipantReadinessComponentTests/*" \
  --minimum-expected-tests 1 --no-progress --maximum-parallel-tests 1
```

These slices jointly prove exact-resource access, generic capability failure, PII-minimal OpenAPI/generated shapes, private caching, antiforgery and cookie authority, generated-client-only BFF forwarding, HAL-only actions, deterministic pending disabling, accessible error focus, and logical RTL-safe styling.
