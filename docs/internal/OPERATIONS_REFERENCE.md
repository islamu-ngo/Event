---
doc_type: reference
owner: maintainers
source_of_truth: AGENTS.md, .agents/contract/invariants.json, PROJECTS.md, Directory.Build.props, .github/workflows/_build-test.yml
last_verified: 2026-12-04
---

# Operations Reference

How to verify, operate and look things up. Rules live in [INVARIANTS.md](INVARIANTS.md) and are cited here by id;
known deviations live in [DEBT_REGISTER.md](DEBT_REGISTER.md). Nothing in this file adds a rule of its own.

## 1. Verification

### Three-ring model (`INV-VERIFY-001`, `INV-VERIFY-002`)

| Ring | When | Scope | Budget |
|---|---|---|---|
| 1 — inner loop | Each subtask | One TUnit class, in memory: `--treenode-filter "/*/*/*<TestClass>/*"` in `Event.Domain.UnitTests` or `Event.Application.UnitTests`; no containers, no network | < 2 s |
| 2 — phase exit | Each phase | One Release build and at most one test project against one provider | < 15 s |
| 3 — PR acceptance | Before merge | The affected-provider matrix, migrations, architecture and other checks the changed scope requires; final programme acceptance covers cross-capability promises once their prerequisites exist | per PR |

- Tier 4 work (documentation, agent context, comments) runs metadata, link, schema and diff checks only; no .NET
  build or test.
- Never run test suites of unrelated layers. Target the affected projects with the commands in
  [`PROJECTS.md`](../../PROJECTS.md).
- **Quarantine, do not repair, unrelated rot.** Reproduce a failure outside the task path on an untouched base, log
  it in the task `*-context.md` or `dev/backlog/`, and continue.
- Every completion report, milestone report and PR description records the exact commands and outcomes, plus every
  check not run and why.
- Preserve explicit user verification overrides with their scope and unrun-check limits.

### Commands (`INV-BUILD-002`)

Build and test one project at a time; never run parallel builds or a bare solution-wide `dotnet test`.

```bash
dotnet build <Project.csproj> --configuration Release -m:1 -nr:false --verbosity quiet
dotnet test --project <TestProject.csproj> --configuration Release --no-build --verbosity quiet
dotnet test --project <TestProject.csproj> --configuration Release --no-build -- --treenode-filter "/*/*/*<TestClass>/*"
dotnet format whitespace --verify-no-changes --verbosity minimal
```

Governance commands. Checks are architecture tests; the census is a CLI (exit `0` clean, `1` findings, `2` input
error) because it reads allowlists at the merge base through git; one script regenerates every view:

```bash
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release \
  -- --treenode-filter "/*/*/*/*[Category=Governance]"                                     # all governance checks
dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census check eng/enforcement/census-baseline.json
dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census update                # after fixing debt: shrinks allowlists
dotnet run eng/tools/render-governance.cs                                                 # regenerate INVARIANTS, DEBT_REGISTER, DRIFT_TREND
```

### Execution profiles

On Linux, use `eng/verify scope event-creation` or `eng/verify scope api-key-issuance` from the checkout.
Scope and resume require util-linux `rename.ul` or `rename` with `--last` for atomic publication.
If neither is available, the launcher exits 3 before creating a request. Read-only inspection still works.
Append `--plan` to bootstrap the audit tool and preview the ordered pure selections without running tests.
The launcher uses the private scratch directory below and tries `event-restoration-verification.lock` once.
Exit 75 means busy: consult the owner rather than queueing another build. Exit 2 rejects a selection;
3 indicates a prerequisite failure. A completed process is not proof of the selected cases (exit 4).
These checks omit infrastructure, live authority and required CI.

Use the login user's canonical `$HOME/.cache/agent-tmp` (0700), not a per-checkout alias.
Allow at least 4 GiB available memory after cgroup limits and 2 GiB free in scratch and the checkout.
The launcher checks cgroup v2 up to and including the visible root. A v1 memory controller
on a hybrid host blocks admission because the v2 hierarchy cannot show its memory budget.
These are admission minima, not guaranteed peak bounds. A private `.owner` pointer beside the existing
slot records the boot, session, start ticks, request and nonce. A surviving session blocks another
bootstrap even if its parent exited. Resolve an unknown owner before proceeding; never remove a lock
or kill a process based on a reused PID. This coordinates cooperating launchers, not manual builds.
Neither pure selection requests a VM or probes a container daemon. Engine capacity and identity
are separate prerequisites for future container selections; those selections are not available here.

`ISLAMU_EXECUTION_PROFILE` selects `constrained`, `balanced` (default) or `performance`. All TUnit assemblies inherit
memory-aware concurrency through `BoundedTestDiscoveryHook` and `TestExecutionProfile`; Testcontainers builders bind
RAM and JVM ceilings through `ContainerResourceBounds`. On low-RAM or multi-tasking machines and in agent sessions:

```bash
mkdir -m 700 -p "$HOME/.cache/agent-tmp"
export TMPDIR="$HOME/.cache/agent-tmp" ISLAMU_EXECUTION_PROFILE=constrained \
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5
```

`constrained` makes `Directory.Build.props` disable `UseSharedCompilation` and `BuildInParallel`, scopes
`.agents/hooks/BuildCheck.cs` to changed Release projects and keeps Linux `/tmp` tmpfs from filling. High-RAM hosts
may use `balanced` or `performance`, `--maximum-parallel-tests`, `TUNIT_MAX_PARALLEL_TESTS` or
`ISLAMU_CONTAINER_MEMORY_MB`. Static `[assembly: ParallelLimiter<T>]` attributes stay retired.

### CI enforcement map

The required `Build & Test` workflow (`.github/workflows/test.yml` → `_build-test.yml`) runs every governance gate.
`eng/enforcement/ci-gates.json` lists them; `EnforcementParityTests` proves each runs unconditionally, fails closed,
and that analyzers execute (`INV-BUILD-003`, `INV-GOV-003`). Measured cost of analyzers on a clean Release solution
build (serial `-m:1`, constrained workstation, 2026-12-04): 4:37 and 3.3 GB peak RSS without analyzers, 9:19 and
5.65 GB with the `package` and `sdk` families.

## 2. Cold start and change classification

1. Classify the change in [`.agents/contract/intents.yaml`](../../.agents/contract/intents.yaml); resolve only that
   intent and its `criticality` block (`tier`, `intake_clarification_mode`, `exploration_protocol`,
   `testing_strategy`, `review_protocol`) and its `surface_class`.
2. Tiers 0–2 (sovereign, security, privacy): align on edge cases, threat models and failure recovery before editing;
   explore the blast radius; author failing invariant-breaker tests first. Tier 3 (domain state): bounded
   caller/callee tracing. Tier 4 (UI, docs): proceed with economical context. `wire`, `seam` and `build` surface
   classes get adversarial invariant review regardless of tier.
3. Load the intent's `must_read_docs`, the matching rules and skills — the smallest heading or symbol, once. Follow
   [`.agents/CONTEXT_ENGINEERING.md`](../../.agents/CONTEXT_ENGINEERING.md).
4. Edit within `paths_in_scope`, Domain → Application → Infrastructure → API.
5. Verify, review, report (see `implement-tasks` § Reporting), and escalate any rule conflict to the user.

Agent operational baseline:

- **Tooling** (`INV-TOOL-001`): native edit tools and POSIX Bash; persistent engineering tools in `eng/` (C#
  file-based apps or Bash); `.ci/scripts/` stays dedicated to CI/CD pipelines.
- **Subagents**: use the lowest-cost capable model; broad read-only discovery goes to economical scouts with the
  bounded output contract in [`.agents/CONTEXT_ENGINEERING.md`](../../.agents/CONTEXT_ENGINEERING.md); the main agent
  keeps decisions and synthesis; do not delegate atomic lookups. Index: [`.agents/agents/README.md`](../../.agents/agents/README.md).
- **Memory**: resume substantial work from its task-owned `*-context.md` without loading plan, context and tasks
  together; durable findings live in `dev/_journal/`.
- **Todos**: create them immediately for multi-step tasks. Duplicate unchanged context is a defect.

For multi-layer or high-criticality work, run the code-review-graph impact tools first (`get_impact_radius_tool`,
`get_affected_flows_tool`) to inject callers, callees, flows and tests before reading files. Prefer graph, outline,
symbol and heading retrieval over full-file reads; reuse an in-session `path + heading/symbol + revision` ledger.
Before external functional research or dependency selection, load the relevant sections of the `ip-clean-room`
skill and [`legal/IP_GOVERNANCE.md`](legal/IP_GOVERNANCE.md) (`INV-IP-001`, `INV-IP-002`).

## 3. Programmes and pull-request execution

The hierarchy is programme → PR scope → phase → task. A plan has 1–2 PR scopes: one multi-phase PR with atomic
phase commits by default, two at one real boundary. Three or more are fine when every boundary names a forcing
reason (external blocker, separate approval gate, deploy or soak, rollback, real multi-week drift, already
published, live defect); standalone value, review convenience, size and "cross-surface" are not reasons. Keep the canonical `dev/active/<programme>/` triad in the main checkout
across all PRs; one delegated PR has one live ledger. Resume existing ownership before selecting a Planned
candidate; mark it Ready only when prerequisites are merged and reconciled. Reconcile delivery against intent before
review and after verified merge; approval is not merge. Cleanup needs current user authorization and preservation of
local and ignored work. Details: the
[scope contract](../../.agents/skills/implementation-plan/resources/pr-scope-contract.md) and the
[execution lifecycle](../../.agents/skills/implement-tasks/resources/pr-execution-lifecycle.md).

Baseline before the first product edit: in a clean root workspace on `develop`,
`git fetch origin develop && git pull --ff-only origin develop`. Never pull into a dirty shared checkout or switch its
branch. Fresh feature execution defaults to `.worktrees/<programme>--<scope>`; an explicit in-tree request keeps the
current branch. Isolated worktrees link `event/` with `ln -s ../../event event` and copy `AGENTS.local.md`.

Plane tracking (`INV-TRACK-001`): one tracked item per separately merged PR; ids are minted by
`plane push --work-only`, never through MCP. See [`.agents/rules/plane-tracking.md`](../../.agents/rules/plane-tracking.md)
and the `plane-compose` skill.

### Commits

Confirm `git config --get core.hooksPath` reports `.githooks` (activate with `git config core.hooksPath .githooks`
only when unset). The `commit-msg` hook runs `preflight-commit`; CI keeps `preflight-range`. Never bypass hooks.
Stage only owned literal paths. Keep skip declarations in one message argument:

```bash
git commit \
  -m "test(access): isolate committed cancellation observation" \
  -m "Observe only keys created by this invocation." \
  -m $'Changelog: skip\nChangelog-Reason: Internal test isolation correction.'
```

See the [commit workflow](../../.agents/skills/conventional-commit/SKILL.md#cli-recipe).

## 4. Multi-tenancy (`INV-TENANT-001`)

Browser tenant routing defaults to `/{slug}`. The BFF extracts the first path segment, rewrites the request under
that tenant base path and sends the resolved slug as trusted `X-Tenant-Slug`. An empty configured prefix means root
matching; a nonempty prefix (for example `/communities/{slug}`) is supported configuration. Reserved system,
framework, authentication, static-asset and brand-sensitive root segments are never tenant slugs. The BFF strips any
browser-supplied tenant header and creates the internal one from resolved route context.

API tenant resolution order:

1. trusted `X-Tenant-Slug` header from the BFF
2. custom domain
3. subdomain
4. an unresolved multi-tenant request fails closed (`404`)

Single-tenant fallback tenant id: `018e4e5c-7f00-7000-8000-000000000001`. Governance settings resolve through a
five-tier cascade (User → Group → Organization → Tenant → Instance); instance locks prevent higher-tier overrides
unless in single-tenant mode.

PostgreSQL defense in depth:

- Row-Level Security on every tenant-scoped table (`ENABLE` + `FORCE ROW LEVEL SECURITY`).
- `PostgresTenantSessionInterceptor` sets `app.current_tenant_id` on every connection open; policies fail closed
  (zero rows, cross-tenant inserts rejected with 42501) when it is missing.
- Runtime roles have `NOBYPASSRLS` and no `SUPERUSER`. Runtime registration binds an immutable tenant lease and
  performs read-only role/policy admission before application SQL. Migration authority installs policies; Runtime
  never repairs them.
- Explicit Global credentials own a separate pool. An EF tenant-filter bypass is neither database permission nor
  application authorization (`INV-PERSIST-002`).

Auditable entities use `CreatedAt/By` and `UpdatedAt/By`; soft-deletable entities use `IsDeleted` (often
`DeletedAt/By`) with the named query filter `SoftDelete`.

## 5. API reference tables

### Rate limiting (`INV-LIMIT-001`)

| Policy | Key | Limit | Window |
|---|---|---|---|
| `global` | IP | 200 tokens | Refill 40/10s |
| `authenticated` | User ID | 200 requests | 60s sliding |
| `write` | User ID | 30 requests | 60s fixed |
| `setup_secret` | IP + route for GET; shared IP for mutations | 5 requests per partition | 60s fixed |
| `public_transactional` | Effective remote IP | 10 requests | 60s fixed, queue 0 |

All policies are replaced with `NoLimiter` in the `Testing` environment.

### Caching (`INV-CACHE-001`, `INV-CONC-001`)

| Layer | Scope | Duration | Applied at |
|---|---|---|---|
| Output Cache `LookupData` | HTTP response | 1 hour | Controller `[OutputCache]` |
| Output Cache `ListData` | HTTP response | 30 seconds | Controller `[OutputCache]` |
| Output Cache `DetailData` | HTTP response | 60 seconds | Controller `[OutputCache]` |
| HybridCache | Domain entity/DTO | 30 min (5 min local) | Native CQS handler |
| ETag | Conditional request | N/A (304 check) | Middleware |

### Request timeouts

| Policy | Duration |
|---|---|
| `Default` | 30 seconds |
| `Lookup` | 10 seconds |
| `Complex` | 60 seconds |

### Controller-authoring checklist

| Item | Invariant |
|---|---|
| Explicit route template and `Name = RouteNames.*` on every `[Http*]` attribute | `INV-ROUTE-001`, `INV-ROUTE-002` |
| Explicit endpoint class (`Public`, `Authenticated`, `Admin`, `PublicTransactional`) | `INV-AUTH-001` |
| `[ProducesResponseType<T>]` for success and error responses; one action per verb + template | `INV-WIRE-003` |
| No `HttpContext.RequestServices`; constructor dependencies | `INV-API-001` |
| Failures through a declared `CommandFailurePolicy` or `MapCommandResponse` | `INV-FAILURE-001`, `INV-ERROR-001` |
| Identity from `EventControllerBase` (`CurrentUserId` / `RequiredUserId`) or the identity query for provider-linked accounts | `INV-AUTH-002` |
| No generic CRUD or lookup base controller; domain-family bases or composition instead | `INV-API-002` |

### Correct versus wrong

| Concern | Correct | Wrong | Invariant |
|---|---|---|---|
| Repository return type | `Task<Event?> GetByIdAsync(Guid id)` | `Task<EventDto?> GetByIdAsync(Guid id)` | `INV-LAYER-001` |
| Validator lifetime | `new CreateEventValidator().ValidateAsync(cmd, ct)` | Injected `IValidator<T>` | `INV-LAYER-002` |
| Identifier types | `int CountryId`, `Guid Id`, `long Size` | `long CountryId` for a lookup | `INV-LAYER-003` |
| User id | `User.GetPlatformUserId()` | `User.FindFirst(ClaimTypes.NameIdentifier)` | `INV-AUTH-002` |
| UI gating | `@if (dto.HasHalLink("edit"))` | `@if (authState.User.IsInRole("Admin"))` | `INV-HAL-001` |
| Tenant filter | `IgnoreQueryFilters([QueryFilterNames.SoftDelete])` | `IgnoreQueryFilters()` | `INV-TENANT-001` |
| Specification | `new EventQuerySpecification().WithTitle(x)` | `spec.Title = x` | `INV-QUERY-001` |
| Failure body | `return TicketingFailures.Map(this, response);` | `return BadRequest(response);` | `INV-ERROR-001` |
| HAL link policy | `yield return new LinkDefinition(...)` | `links.Add(...)` | `INV-HAL-003` |
| HAL registration | `services.AddHalResource<...>()` | Forwarding assembler subclass | `INV-HAL-003` |
| Periodic work | Quartz `IJob` via `AddSweepJob<TJob>` | `BackgroundService` delay loop | `INV-SEAM-002` |
| Controller shape | Concrete controller on `EventControllerBase` | `CrudControllerBase<...>` | `INV-API-002` |

## 6. Common failure patterns

| Symptom | Cause | Invariant or gate |
|---|---|---|
| Client compile or contract-test drift | DTO changed without regenerating the NSwag client | `INV-OAS-001` |
| Wrong rows while debugging list queries | Wrong tenant context | `INV-TENANT-001` |
| Application concerns in persistence | Repository returns DTOs | `INV-LAYER-001` |
| Mismatched error bodies across features | Local command-response conventions assumed global | `INV-FAILURE-001` |
| Rate limiting evaluated before authentication | Middleware order changed without flow evidence | `INV-SEAM-001` |
| Lookup without stable id or code | Table added without `LookupTableSeeder` ids and DTO projection | `INV-WIRE-002` |

## 7. Protected paths

Require explicit maintainer authorization (see [`PROJECTS.md`](../../PROJECTS.md)):

- `src/Explore.Persistence.Migrations.*/**` — generated migrations (`INV-PERSIST-001`).
- `src/Explore.Blazor.Client/Clients/*.g.cs` — generated clients (`INV-OAS-001`).
- `.ci/**`, `.github/workflows/**`, `eng/release/**` — pipelines and release engineering (`INV-GOV-003`).
- `legal/**`, `docs/internal/legal/**` — licensing and CLA governance (`INV-IP-002`).

Blazor component conventions (auto-property parameters, no `@ref` mutation, `ParameterState<T>`, `CssBuilder` and
scoped CSS, accessibility) are in [`.agents/rules/blazor-client.md`](../../.agents/rules/blazor-client.md).

## 8. Tool entry points and rule twins

`AGENTS.md` is the single agent contract. Harness files are pointers:

| Harness | Entry file | Path-scoped rules |
|---|---|---|
| OmO (OpenCode, Senpi, Codex LazyCodex) | `AGENTS.md` | `.omo/rules/*.md` via the `rules-injector` hook |
| Claude Code | `CLAUDE.md` → `AGENTS.md` | session ingestion |
| Cursor, Windsurf | `.cursorrules` → `AGENTS.md` | session ingestion |
| GitHub Copilot | `.github/copilot-instructions.md` → `AGENTS.md` | `.github/instructions/` (`applyTo`) |
| Gemini, Antigravity | `AGENTS.md` | session injection |

`.agents/rules/*.md` is authoritative; `.omo/rules/*.md` twins are generated (`INV-GOV-006`). An `AGENTS.local.md` in
the repository root carries machine-specific overrides; `implement-tasks` copies it into isolated worktrees.

### code-review-graph

The repository has a code knowledge graph (MCP `code-review-graph`). Use it before Grep, Glob or Read:
`semantic_search_nodes_tool` or `query_graph_tool` to explore, `get_impact_radius_tool` and
`get_affected_flows_tool` for blast radius, `detect_changes_tool` and `get_review_context_tool` for review,
`query_graph_tool` with `tests_for` for coverage, and `get_architecture_overview_tool` with `list_communities_tool`
for structure. The graph updates on file changes through hooks.
