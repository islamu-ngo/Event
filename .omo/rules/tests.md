---
name: tests
description: Apply when editing unit, integration, architecture, or end-to-end test source files.
paths:
  - "**/*Tests/*.cs"
  - "**/*UnitTests/*.cs"
  - "**/*IntegrationTests/*.cs"
  - "**/*.Tests/*.cs"
related_skills:
  - criticality-guardrail
  - implementation-plan
  - senior-cto-feedback
related_docs: [docs/internal/TESTING.md, AGENTS.md, docs/internal/INVARIANTS.md]
minimum_tests: [Event.Architecture.Tests]
related_intents: [add-get-endpoint, add-write-endpoint, add-cqrs-handler, add-ef-migration, update-repository-query, blazor-component-affordance, bff-auth-bug, openapi-contract-change]
doc_type: procedure
owner: maintainers
last_verified: 2026-12-07
gates: [TestExecutionGovernanceArchitectureTests, EnforcementParityTests, census-check]
invariant_ids: [INV-BUILD-002, INV-GOV-003, INV-GOV-005, INV-TEST-001, INV-TEST-002, INV-TEST-003, INV-TEST-004, INV-VERIFY-001, INV-VERIFY-002]
---

<!-- GENERATED from .agents/rules/tests.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Test Rules

## Applies To
- All test projects and source files (`**/*Tests/*.cs`).

## Path-Specific Constraints
- **Three-Ring Verification** (`INV-VERIFY-001`): Ring 1 in-memory class slices (< 2 s), Ring 2 one project and one provider per phase (< 15 s), Ring 3 the affected matrix per PR; details in [`OPERATIONS_REFERENCE.md` § 1](../../docs/internal/OPERATIONS_REFERENCE.md#1-verification). 90 %+ of algorithmic and state-machine checks belong in `Event.Domain.UnitTests`.
- **Gate Parity** (`INV-GOV-003`): a test that guards an invariant must run in the required workflow, unconditionally and fail-closed; declare new CI gates in `eng/enforcement/ci-gates.json` so `EnforcementParityTests` proves the wiring. Every gate ships with a negative fixture that mutates its input and asserts the specific failure.
- **Ratchet Hygiene** (`INV-GOV-005`): fixing ratcheted debt means running `dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census update` and `dotnet run eng/tools/render-governance.cs` in the same change; never raise an allowlist next to new code.
- **Production-Provisioned Databases** (`INV-TEST-002`): persistence-backed tests take a clone from `Event.Testing.Persistence` (`[ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]`, then `CloneAsync()`), get contexts only from `TestDatabase.CreateTenantContextAsync` / `CreateGlobalContextAsync`, and create rows with the `TestData` builders. Never hand-build `ExploreDbContext`, call `BindTenantLease()`, assign `TenantContext` on a factory context, call `EnsureCreated`, or implement a context factory in test code; only `tests/Event.Persistence.IntegrationTests/ContextFactories/` may construct contexts, to verify the factories themselves.
- **Controlled Time, No Skips** (`INV-TEST-003`, `INV-TEST-004`): read time from the clone's `FakeTimeProvider` (`TestDatabase.Time`) or an injected `FakeTimeProvider`, never `DateTime.UtcNow`, `TimeProvider.System`, `Task.Delay` or `Thread.Sleep`, and never subclass `TimeProvider`. Never add `[Skip]` or `[Retry]`; a test that cannot pass is fixed, deleted with a recorded disposition, or quarantined in `eng/enforcement/temporaries.json`.
- **The Yak-Shaving Quarantine Rule**: Agents are strictly forbidden from absorbing, debugging, or fixing pre-existing test suite rot or broken fixtures outside the phase-owned scope. If an existing test fails outside the task path, verify if it reproduces on clean base branch, log in `*-context.md` (`Validation Baseline / Pre-Existing Technical Debt`), quarantine it, and proceed with the assigned deliverable. Quarantine means `[Category("Quarantine")]` on the failing test plus a `quarantined_test` entry (`TMP-TEST-NNN`, owner, reason, removal condition, `invariant: INV-TEST-004`, expiry) in `eng/enforcement/temporaries.json`; gating lanes then exclude it and the reporting-only `quarantined-tests` job still runs it. Never quarantine tests under `TenantIsolation/`, `Authorization/`, `Security/` or `Privacy/` ([`TESTING.md` § Quarantine](../../docs/internal/TESTING.md#quarantine)).
- **Test-First Invariant Specification**: Author failing contract/invariant tests *before* implementing production code (Red Phase). Never write code first and generate post-hoc tests that merely mirror implementation assumptions ("The Ugly Mirror").
- **High-Leverage Behavioral Assertions**: Assert against public contracts (native CQS requests, HTTP routes, ProblemDetails RFC 7807, database state invariants) rather than private implementation details. Prioritize concurrency races, state transitions, and real DB integration tests over shallow getter/setter mocks.
- **Pre-Agreed Public Seams**: Tests verify behavior through public interfaces (native CQS commands/queries, API endpoints, aggregate root methods), never by reaching into private internals or mocking internal collaborators.
- **No Tautological Assertions**: Assertions must never recompute expected values the same way the production code does (e.g. `Assert.Equal(items.Sum(x => x.Price), result.Total)`). Expected values must come from an independent, known-good source of truth (a literal constant, worked domain scenario, or specification).
- **No Interface Bypassing**: Tests must verify operations through the public contract. Prohibit verifying a command's success by querying the raw database table directly if the aggregate or query handler exposes that state.
- **Mock Boundary Rule**: Mock ONLY external systems (third-party payment, email delivery, system clock, randomness). Never mock internal entities, repositories, or application handlers when test database fixtures or real handlers can be executed.
- **Suite Integrity**: Failing tests must be fixed or investigated; never deleted to bypass failures.
- **No Warning Suppressions**: Never suppress compiler warnings or analyzer diagnostics via `#pragma warning disable` or `[SuppressMessage]` to force a test or build through. Fix the root cause.
- **Targeted Verification Default & Verification Evidence**: Always target verification against the specific affected test project by default using [`PROJECTS.md`](../../PROJECTS.md). Task completion reports must record exact commands executed, test counts (passed, failed, skipped), and omitted checks with technical justifications.
- **Test Naming Conventions**: Do not end test names with `Test` or `Async`; do not include `Test_` prefixes or trailing underscores (`_`). Test names must clearly describe the scenario and expected behavior.
- **Regression Testing Protocol**: For every bug fix, author a failing test first that captures the defect scenario, preserving at least one targeted assertion tied to the historical symptom.
- **bUnit Best Practices**: In Blazor component tests, always re-query DOM elements after interactions (rendering replaces DOM nodes); prefer async helpers (`ClickAsync`, `InputAsync`, `ChangeAsync`); wrap parameter mutations in `InvokeAsync()`; and use `TimeProvider`/`FakeTimeProvider` instead of fragile `Task.Delay`.
- **Pristine Output**: Test runs must have zero stray warnings, stack traces, or noisy logs.
- **Runtime Realism**: Keep in-process integration tests deterministic; use explicit runtime lanes when real provider infrastructure is the behavior under test.
- **Project Role Balance**: Assertions must live in the project matching the host profile (e.g., Domain logic in `Domain.UnitTests`, not API tests).
- **Invariant Disposition Before Deletion**: Every removed test or baseline cohort must map to a stronger retained public-seam test, a passing semantic replacement, or intentionally removed product behavior. Counts, runtime, coverage, and mutation score are never sufficient deletion evidence.
- **Executable Contracts, Not Source Inventories**: Reflection, runtime endpoint metadata, HTTP/HAL behavior, rendered semantics, and structured machine-consumed schemas are valid assurance seams. Raw C#, Razor, CSS, Markdown prose, class-name inventories, and historical allowlists are not product assurance.
- **No Governance Documents As Test Inputs**: Product tests must not read `AGENTS.md`, `.agents/**`, `docs/internal/**/*.md`, `dev/active/**`, plans, tasks, evidence, journals, or skill prose. Validate genuinely machine-consumed metadata through its production parser or an explicit `eng/` command; generators are tools, never `[Test]` methods.
- **Substitute the Principal, Not the Identity Service**: controller tests must set real claims on `ControllerContext.HttpContext.User` rather than mocking `IUserContext` through the container. Mocking the service means the test never exercises the claim chain it claims to cover.
- **Assert Across a Split Family**: after a controller is partitioned, contract tests that look actions up by name must search the whole family (see `EventFamilyAction`, `WebhookFamilyAction`) rather than one hardcoded class — that is what the assertion always meant.
- **Container Runtime**: Testcontainers-backed tests need a Docker-compatible endpoint. Under Podman, export `DOCKER_HOST=unix:///run/user/$(id -u)/podman/podman.sock`, `TESTCONTAINERS_RYUK_DISABLED=true`, and `TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE`. Without them the suite reports hundreds of `DockerUnavailableException` failures that look like a mass regression — check the endpoint before the code.
- **Zero Hard-Coded Test Secrets**: Tests must never define hard-coded passwords, tokens, API keys, or connection strings in test files or fixtures. Bind secrets via environment variables or mock secret providers (`ISecretResolver`) using keys documented in `.env.example`.
- **Execution Profiles & Bounded Concurrency**: All TUnit assemblies opt into adaptive memory-aware concurrency via `tests/Shared/Execution/BoundedTestDiscoveryHook.cs` and `TestExecutionProfile` (`constrained`, `balanced`, `performance` via `ISLAMU_EXECUTION_PROFILE`). Never add static `[assembly: ParallelLimiter<T>]` attributes — `TestExecutionGovernanceArchitectureTests` in `Event.Architecture.Tests` fails closed if a project lacks `BoundedTestDiscoveryHook` or reintroduces static parallel limiters. Respect explicit `--maximum-parallel-tests`, `TUNIT_MAX_PARALLEL_TESTS`, and `ISLAMU_TEST_PARALLEL_LIMIT` overrides.
- **Sequential Execution & Separate Build/Test**: Execute test projects one at a time sequentially (`dotnet build <Project.csproj> --configuration Release -m:1 -nr:false --verbosity quiet` once, then `dotnet test --project <TestProject.csproj> --configuration Release --no-build --verbosity quiet`). Under `ISLAMU_EXECUTION_PROFILE=constrained`, export `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_GCConserveMemory=5`, and a `0700` disk-backed `TMPDIR` (never `/tmp` `tmpfs` for container builds/dumps).
- **Testcontainers Memory Bounds & Fixture Reuse Safety**: Every Testcontainers builder MUST call `.ApplyBoundedResourcePolicy(...)` from `tests/Shared/Containers/TestcontainersBuilderExtensions.cs` + `ContainerResourceBounds` (`HostConfig.Memory`, Keycloak `JAVA_OPTS_APPEND` heap cap, `ISLAMU_CONTAINER_MEMORY_MB` / `ISLAMU_KEYCLOAK_HEAP_MB`). Opt-in `ISLAMU_TEST_CONTAINER_REUSE` is automatically suppressed (`disableReuse` / `hasAssuranceOwner` / explicit container name) whenever `AssuranceOwnershipContext` ownership or custom names are active. Use `PostgreSqlContainerFixture.CreateIsolatedDatabaseAsync()` for isolated DDL/migration schemas, `SemaphoreSlim(1, 1)` + `CreateOptionsAsync(...)` for multi-provider fixtures, and `SharedType.PerAssembly` over `PerClass` unless role/global state mutations require per-class isolation.
- **Record Contract Specifications**: Follow the [primary record-selection policy](../../docs/internal/GOVERNANCE.md#primary-record-selection-policy). Start Red with consumed equality, one-fact `with` variants, caller-mutation isolation, JSON construction, PATCH omitted/clear/replacement behavior, and trust-boundary attacks. Structured manifests may classify a complete machine-consumed contract surface; they must not pin source text, prose, or a historical debt inventory.

## Must Read
- [Verification reference](../../docs/internal/OPERATIONS_REFERENCE.md#1-verification)
- [docs/internal/TESTING.md](../../docs/internal/TESTING.md)

## Verification
- Build: `dotnet build <TargetProject.csproj> --configuration Release -m:1 -nr:false --verbosity quiet`
- Tests: Run one test project at a time sequentially with `--project <TestProject.csproj> --configuration Release --no-build --verbosity quiet` (never solution-wide `dotnet test`).

## Related
- Intents: `add-get-endpoint`, `add-write-endpoint`, `add-cqrs-handler`, `add-ef-migration`, `update-repository-query`, `blazor-component-affordance`, `bff-auth-bug`, `openapi-contract-change`
- Agents: `quality-verifier-agent.md`
- Rules: `application-layer.md`, `api-controllers.md`, `blazor-client.md`
