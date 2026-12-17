# PROJECTS.md — Project Boundaries & Verification Map

> **Audience:** Contributors | Developers | AI Agents  
> **Status:** Authoritative  
> **Primary Solution:** [`Explore.slnx`](Explore.slnx)  
> **Source Anchors:** [`AGENTS.md`](AGENTS.md), [`AI_REVIEW.md`](AI_REVIEW.md), [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md), [`docs/internal/OPERATIONS.md`](docs/internal/OPERATIONS.md)

---

**Trace a write:** [Event draft → publish](docs/internal/DEVELOPER_GUIDE.md#create-or-publish-an-event) · [API key issuance → recovery](docs/internal/DEVELOPER_GUIDE.md#issue-or-recover-an-api-key) · [Checks](docs/internal/DEVELOPER_GUIDE.md#focused-pilot-checks) · [Decisions](docs/internal/DEVELOPER_GUIDE.md#pilot-decisions)

## 1. First-Use Project Map Workflow

`PROJECTS.md` is the authoritative map of verified solution structure, project responsibilities, protected paths, and targeted verification commands.

1. **Targeted Verification Default**: AI agents and developers must target verification against the specific affected project(s) by default. Broader solution-level builds or multi-provider test sweeps are justified only by shared build settings, cross-project dependencies, solution wiring changes, or workstream Plan Exit gates (Ring 3).
2. **Never Invent Placeholders**: Every entry below corresponds to an actual `.csproj` in `Explore.slnx`. Never create or modify projects merely to satisfy a placeholder.
3. **No Secrets or Credentials**: Never record passwords, tokens, API keys, or real connection strings in this document or any commit. Secrets originate strictly from **Infisical** or `.env`.

---

## 2. Solution Structure & Project Roles

### Core Domain & Application Layers
| Project Path | Role & Responsibilities | Key Dependencies |
|---|---|---|
| `src/Explore.Domain/Explore.Domain.csproj` | Pure domain entities, aggregate roots, domain events, value objects, enumeration types, and business invariants. Entities double as EF Core entities. Zero outward dependencies. | None |
| `src/Explore.Application/Explore.Application.csproj` | CQRS commands and queries, native CQS handlers, FluentValidation validators (manually instantiated), specification builders (`EventQuerySpecification`), and mapping logic. | `Explore.Domain` |
| `src/Event.Wire.Contracts/Event.Wire.Contracts.csproj` | Public DTO contracts, serialization wire models, and shared wire primitives. | None |

### Presentation & API Layers
| Project Path | Role & Responsibilities | Key Dependencies |
|---|---|---|
| `src/Explore.API/Explore.API.csproj` | HTTP controllers (`EventControllerBase`), HAL link policies, RFC 7807 problem details error mapping, rate limiting, and output caching. Thin controllers invoking native CQS handlers. | `Explore.Application`, `Explore.Persistence`, `Explore.Infrastructure` |
| `src/Event.Web.BffHosting/Event.Web.BffHosting.csproj` | Backend-for-Frontend (BFF) server hosting, YARP reverse proxy, cookie session management, and tenant route rewriting (`/{slug}`). | `Explore.Diagnostic` |
| `src/Event.Standalone/Event.Standalone.csproj` | Standalone single-container hosting entrypoint. | `Explore.API`, `Explore.Blazor`, existing startup migration artifacts for primary data, Data Protection, and embedded privacy authority |
| `src/Event.MigrationService/Event.MigrationService.csproj` | Database migration runner and initial seed orchestrator (Aspire resource). | `Explore.Persistence` |
| `src/Explore.AppHost/Explore.AppHost.csproj` | .NET Aspire orchestration host (Development/Testing only). | Aspire hosting packages |

### User Interface (Blazor)
| Project Path | Role & Responsibilities | Key Dependencies |
|---|---|---|
| `src/Explore.Blazor/Explore.Blazor.csproj` | Blazor server-side host project, SSR components, and static asset serving. | `Explore.Blazor.Client`, `Event.Web.BffHosting` |
| `src/Explore.Blazor.Client/Explore.Blazor.Client.csproj` | Interactive WebAssembly UI components, MudBlazor v9 views, scoped CSS (`.razor.css`), and generated API client consumption. **Strictly isolated**: forbidden from referencing Domain, Application, or Persistence. | `Event.Wire.Contracts`, Generated API Clients |

### Infrastructure & Persistence Layers
| Project Path | Role & Responsibilities | Key Dependencies |
|---|---|---|
| `src/Explore.Persistence/Explore.Persistence.csproj` | EF Core `ExploreDbContext`, tenant global query filters, repositories, database bootstrap/role configuration, native migration acquisition, and PostgreSQL session isolation. | `Explore.Domain`, `Explore.Application`, `Explore.ServiceDefaults` |
| `src/Explore.Infrastructure/Explore.Infrastructure.csproj` | Quartz.NET jobs, outbox dispatch, external adapters, Redis caching, selected-owner secret resolution, shared invalidation and native secret writes. Secret ports remain in Application. | `Explore.Application`, `Explore.ServiceDefaults`, `SecretKit.Core`, `SecretKit.Infisical` |
| `src/Explore.ServiceDefaults/Explore.ServiceDefaults.csproj` | Shared host defaults, explicit selected SecretKit authority acquisition/lifetime and asynchronous external Data Protection admission. No Domain or Application dependency. | `SecretKit.Core`, `SecretKit.Infisical` |
| `src/Explore.Diagnostic/Explore.Diagnostic.csproj` | OpenTelemetry tracing, Prometheus metrics, and structured logging. | `Explore.ServiceDefaults` |
| `src/Explore.Atproto.Transport/Explore.Atproto.Transport.csproj` | ATProtocol / CarpaNet transport and lexicon models. | None |

### EF Core Migration Assemblies
| Project Path | Target Database Provider |
|---|---|
| `src/Explore.Persistence.Migrations.Sqlite/Explore.Persistence.Migrations.Sqlite.csproj` | SQLite provider migrations |
| `src/Explore.Persistence.Migrations.MySql/Explore.Persistence.Migrations.MySql.csproj` | MySQL / MariaDB provider migrations |
| `src/Explore.Persistence.Migrations.SqlServer/Explore.Persistence.Migrations.SqlServer.csproj` | SQL Server provider migrations |
| `src/Explore.Persistence.DataProtection.Migrations.*/...` | Data Protection key repository provider migrations |
| `src/Explore.Persistence.PrivacyErasureAuthority.Migrations.Sqlite/...` | Privacy erasure authority audit store migrations |

### External Configurator boundary

Offline CLI, browser, desktop, terminal, presentation and protected-save
implementation belong to [ISLAMU Configurator](https://github.com/ISLAMU/Configurator).
Install it separately and supply Event's local definition. The bundled offline
projects and their focused test/release owners are removed from this solution.

| Retained Event owner | Responsibility |
|---|---|
| `configurator/definitions/islamu-event/` | Maintainer-authored data-only YAML, canonical definition and historical release receipt; use the portable `configurator-integrate` skill and standalone Configurator CLI |
| `tests/Event.Wire.Contracts.UnitTests/Fixtures/Configurator/islamu-event/` | Synthetic interoperability vectors checked through Event's native contracts |
| `src/Explore.Blazor.Client/Services/SetupLive/` | Generated API transport and server-issued capability handling |
| `tests/Explore.Blazor.Client.Tests/SetupLive/` | Relocated adapter security and apply tests |
| `tests/Event.API.IntegrationTests/Features/SetupLiveAuthoritySecurityTests.cs` | Retained serial 35-case backend authority lane, TRX and optional coverage |

---

## 3. Test Projects & Coverage Targets

| Test Project Path | Layer Under Test | Typical Latency | Verification Ring |
|---|---|---|---|
| `tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj` | Pure domain invariants, entities, value objects, domain events | < 50ms | **Ring 1** (Inner Loop) |
| `tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj` | CQRS handlers, command responses, validator rules, mapping | < 2s | **Ring 1** (Inner Loop) |
| `tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj` | Clean Architecture layer directions, naming rules, HAL policies | < 2s | **Ring 2** (Phase Exit) |
| `tests/Explore.Blazor.Client.Tests/Explore.Blazor.Client.Tests.csproj` | bUnit component render, parameter updates, HAL affordance gating | < 5s | **Ring 2** (Phase Exit) |
| `tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj` | HTTP controllers, route naming, RFC 7807 error responses, auth | < 10s | **Ring 2** (Phase Exit) |
| `tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj` | EF Core multi-provider queries, tenant RLS, concurrency, outbox | < 30s | **Ring 3** (Plan Exit) |
| `tests/Event.Distributed.IntegrationTests/Event.Distributed.IntegrationTests.csproj` | Owned Aspire topology/lifecycle, browser journeys and bounded load orchestration | Host-free `Harness`; minutes for actual graph/browser/load | Harness on change; real profiles **Ring 3** |
| `tests/Event.Benchmarks/Event.Benchmarks.csproj` | BenchmarkDotNet microbenchmarks | Manual | On demand |
| `tests/Event.Setup.*.Tests/...` | Setup Assistant unit and integration tests | < 5s | On change |
| `eng/release/tests/ISLAMU.ReleaseEngineering.Tests/ISLAMU.ReleaseEngineering.Tests.csproj` | Release CLI, toolchain verification, SSH tag verification, commit/input/context policy, security routing, release impact, contract diffing, and `git-cliff` integration | < 3s unit / < 15s full | **Ring 1 / Ring 2** (required in `_build-test.yml` & `workflow-security.yml`) |

### Test-support libraries (referenced, not run)

| Library Path | Responsibility | Verified By |
|---|---|---|
| `tests/Event.Testing.Persistence/Event.Testing.Persistence.csproj` | The canonical test persistence seam: a per-session SQLite template provisioned by the production `ExploreDatabaseMigrator`, one backup-API clone per test, contexts only from the production tenant and global factories, a `FakeTimeProvider` clock and UUIDv7 test-data builders. No `InternalsVisibleTo` grant. | `TestDatabaseContractTests` in `tests/Explore.Infrastructure.Tests` |

---

## 4. Protected Paths (Explicit Approval Required)

The following paths represent sensitive boundaries or generated artifacts. **Agents must never modify these files without explicit developer direction:**

| Protected Path | Nature of Protection | Authorized Procedure |
|---|---|---|
| `src/Explore.Persistence.Migrations.*/**` | EF Core migrations & model snapshots | Generated artifacts. Fix entity/configuration or generator, then delete unapplied migration and rerun `dotnet ef migrations add`. Never hand-edit. |
| `src/Explore.Blazor.Client/Clients/EventApiTagClients.g.cs` | Generated per-tag NSwag API clients (`nswag.pertag.json`) | Generated artifact. Update API controller/DTO and regenerate via the NSwag Roslyn build target. Never hand-edit. |
| `.ci/**` | CI/CD pipeline workflows & scripts | Infrastructure automation. Only modify when explicitly assigned CI/CD or release engineering tasks. |
| `eng/release/**` | Release engineering & packaging | Protected release automation. Changes require explicit release engineering intent. |
| `legal/**`, `docs/legal/**` | Outbound licensing, CLA, IP governance | Project Steward authority only. Changes require formal legal/governance review. |

---

## 5. Targeted Verification Commands

All commands run from the repository root (`/home/amir/ISLAMU/Github/Event`) unless specified otherwise.

### Inner Loop — Fast Subtask Slicing (Ring 1, < 2s)
```bash
# Sliced Domain Unit Test (fastest inner loop):
dotnet run --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/<TestClassName>/*" --minimum-expected-tests 1

# Sliced Application Unit Test:
dotnet run --project tests/Event.Application.UnitTests/Event.Application.UnitTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/<TestClassName>/*" --minimum-expected-tests 1
```

### Phase Exit — Target Project Build & Test (Ring 2, < 15s)
```bash
# 1. Clean sequential build of affected project only (add -m:1 -nr:false under constrained RAM):
dotnet build <TargetProject.csproj> --configuration Release -m:1 -nr:false --verbosity quiet --nologo

# 2. Run affected test project one project at a time with Release configuration:
dotnet test --project <TestProject.csproj> --configuration Release --verbosity quiet --no-build -- --minimum-expected-tests 1

# 3. Targeted test execution by method/class filter:
dotnet test --project <TestProject.csproj> --configuration Release --verbosity quiet --no-build -- --treenode-filter "/*/*/<TestClassName>/*" --minimum-expected-tests 1

# 4. Architecture guardrail check:
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release --verbosity quiet --no-build -- --minimum-expected-tests 1
```

All TUnit assemblies apply adaptive memory-aware concurrency via `BoundedTestDiscoveryHook` (`ISLAMU_EXECUTION_PROFILE=constrained|balanced|performance`), and Testcontainers fixtures bound RAM/JVM ceilings via `ContainerResourceBounds`. On low-RAM laptops or concurrent sessions, set `ISLAMU_EXECUTION_PROFILE=constrained`, `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_GCConserveMemory=5`, and disk-backed `TMPDIR`.

`EventAddOnLifecycleTests` and `TicketingRecoveryInvariantTests` belong to
`Event.Domain.UnitTests/Entities/` and execute in its existing normal CI lane.
Their catalog, inventory/refund and recovery state assertions need no containers.
The [scoped disposition](docs/internal/testing/TEST_COHORT_DISPOSITIONS.md)
records exact retained cases and the limits of their evidence. Build the selected
project after changing source before using `--no-build`; reconcile required named
results and unexpected skips as well as the minimum-count floor.

### Plan Exit & PR Readiness (Ring 3 Gate)

The [owned distributed guide](docs/internal/testing/DISTRIBUTED_ASSURANCE.md)
separates container-free ownership/projection tests from actual `Assurance`
environment startup. Build this project before using the commands below:

```bash
dotnet run --project tests/Event.Distributed.IntegrationTests/Event.Distributed.IntegrationTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/AppHostOwnershipTests/*" --minimum-expected-tests 58
dotnet run --project tests/Event.Distributed.IntegrationTests/Event.Distributed.IntegrationTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/AppHostRuntimeTests/*" --minimum-expected-tests 7 --maximum-parallel-tests 1
```

Ownership checks passing does not establish live graph readiness. Retain the
exact selected method, topology and failure outcome; the guide records current
startup/lifecycle limitations. The fixture supplies its own marked roots and
ephemeral Environment authority, never an interactive `.env` profile.

The [browser guide](docs/internal/testing/BROWSER_ASSURANCE.md) and
[load guide](docs/internal/testing/LOAD_ASSURANCE.md) describe separate profiles
in the same executable. Isolated script/process controls do not establish a
successful real-host journey, workload, recovery or calibrated capacity result.

```bash
# 1. Bounded solution build (or build individual touched projects sequentially):
dotnet build Explore.slnx --configuration Release -m:1 -nr:false --verbosity quiet

# 2. Code formatting verification on changed files:
dotnet format Explore.slnx --verify-no-changes --verbosity quiet

# 3. Full multi-provider persistence tests (Testcontainers required; runs sequentially with --no-build):
dotnet test --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release --no-build --verbosity quiet
```

---

## 6. Verification Evidence Report Contract

Every task completion, milestone report, or PR description MUST provide a concrete **Verification Evidence Report**:

1. **Commands Executed & Exact Results**: State each command run, exit code (`0` / non-zero), test counts (passed, failed, skipped), and execution duration.
2. **Checks Not Executed & Technical Justification**: Explicitly list relevant checks that were omitted and why (e.g., *"Ring 3 multi-database matrix skipped because changes were strictly confined to Blazor Client CSS; verified via Explore.Blazor.Client.Tests"*).
3. **Zero Fictitious Evidence**: Never state, imply, or suggest that a build or test suite passed if the command was not actually executed in this session.
