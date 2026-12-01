# AGENTS.md — Agent Contribution Contract

> **This is the required entrypoint for every AI tool contributing to this repository.**
> Last Updated: 2026-11-24

---

## 1. The Contribution Contract (Read First)

Every change must answer these eight questions **before editing any file**:

| # | Question | Source of Truth |
|---|---|---|
| 1 | What kind of change is this? (the *intent*) | [`.agents/contract/intents.yaml`](.agents/contract/intents.yaml) |
| 2 | Which rules are authoritative? | [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md) + [`.agents/rules/*.md`](.agents/rules/) |
| 3 | Which files must be read first? | The intent's `must_read_docs` field |
| 4 | Which files may be changed? | The intent's `paths_in_scope` field |
| 5 | Which tests must run at minimum? | The intent's `minimum_tests` field |
| 6 | Which docs must be updated? | The intent's `docs_to_update` field |
| 7 | Which PR checklist applies? | The intent's `pr_checklist` field |
| 8 | What is forbidden? | The intent's `forbidden_without_approval` + `docs/internal/QUICK_REFERENCE.md` |

---

## 2. Authoritative Artifacts (Single Source of Truth)

| Concern | Authoritative File | Purpose |
|---|---|---|
| AI agent contract | `AGENTS.md` (this) | Every agent starts here |
| Project map & bounds | `PROJECTS.md` | Solution project roles, protected paths, and targeted verification commands |
| Pre-submission review | `AI_REVIEW.md` | Fast 30-second self-review checklist before PR submission |
| Invariant reference | `docs/internal/QUICK_REFERENCE.md` | Global hard constraints |
| Governance | `docs/internal/GOVERNANCE.md` | Conventions, design patterns |
| Intent registry | `.agents/contract/intents.yaml` | Machine-readable task mapping |
| Operations | `docs/internal/OPERATIONS.md` | Build/Test details, AI operational rules |
| Durable findings | `dev/_journal/journal.md` | Decisions, non-obvious patterns |
| Project tracking as code | `event/plane.yaml` | Plane Compose project configuration, schemas, and work items |

---

## 3. Cold-Start Flow (Zero-Knowledge Agent)

> **Development Mode Notice**: This repository is in active **pre-release greenfield development** (0 users, 0 external adopters, no production releases). **Backward compatibility is explicitly rejected** in favor of the cleanest, purest architecture. Breaking changes are first-class, encouraged, and preferred over legacy shims, compatibility adapters, or obsolete ratchets. When the platform transitions to a public release/adoption phase, context engineering and governance will be comprehensively refactored.

1. **CLASSIFY**: Find matching intent in [`.agents/contract/intents.yaml`](.agents/contract/intents.yaml) and resolve its `criticality` block (`tier`, `intake_clarification_mode`, `exploration_protocol`, `testing_strategy`, `review_protocol`).
2. **DYNAMIC ALIGNMENT & INTAKE**:
   - **Tiers 0, 1, 2 (Sovereign / Security / Privacy)**: Mandate proactive `/grill-me` alignment on edge cases, threat models, and failure recovery before editing. Conduct exhaustive knowledge-graph blast-radius exploration. Author failing *Invariant-Breaker* tests first (concurrency races, state machines, tenant isolation).
   - **Tier 3 (Domain State)**: Perform bounded caller/callee tracing and standard clarification if requirements are ambiguous.
   - **Tier 4 (Standard UI / Docs)**: Proceed autonomously with economical context budgets, applying established conventions with minimal friction.
3. **LOAD**: Read `must_read_docs` and matching [`.agents/rules/*.md`](.agents/rules/).
4. **EDIT**: Work within `paths_in_scope`. Follow Clean Architecture: Domain → App → Infra → API. Embrace breaking changes to eliminate legacy debt.
5. **VERIFY & REVIEW**: Run minimum tests. For Tiers 0–2, verify real concurrency/multi-provider engine behavior, tenant boundaries, and conduct Epistemic Multi-Agent Debate (MAD) review. (Stryker mutation gating is disabled during greenfield dev).
6. **TEACH**: Provide a comprehensive technical teaching summary explaining architectural patterns, state transitions, and rollback mechanisms.
7. **ESCALATE**: If any rule conflicts with the request, stop and ask the user.

---

## 4. Rule Authority Order (Conflict Resolution)

1. **CRITICAL RULES** (Section 5 below)
2. **`docs/internal/QUICK_REFERENCE.md`** — Global project invariants
3. **`docs/internal/GOVERNANCE.md`** — Coding conventions and patterns
4. **Matching `.agents/rules/*.md`** — Path-scoped deltas

---

## 5. CRITICAL RULES (Project-Specific Invariants)

> **Rule #1:** Never assume an exception. Get explicit permission before breaking any rule.

1. Repositories return **entities**, never DTOs (map in handlers).
2. Validators are **manually instantiated** (no DI).
3. Use `int` for lookups, `Guid` (UUIDv7) for aggregates, `long` for cursors.
4. GET = `[AllowAnonymous]`, write = `[Authorize]`.
5. **Self-Documenting Code & Natural Documentation Headers**: Source code (`.cs`, `.razor`, `.css`, project files) must be self-documenting through Clean Architecture naming, folder structure, and standard C# XML doc comments (`/// <summary>`) where non-inferable. The legacy `ABOUTME:` comment prefix is officially retired for source code (agents must not generate it). Documentation files in `docs/internal/` and `.agents/` use natural Markdown metadata blocks or standard frontmatter rather than synthetic code comments. See [`docs/internal/GOVERNANCE.md`](docs/internal/GOVERNANCE.md#header--file-metadata-policy-natural-metadata--code-retirement).
6. **HAL links are the single source of truth for UI**: Clients must gate action affordances (Edit/Delete) by checking `_links` presence, never local role/claim inspection.
7. **EF Core migrations are generated artifacts**: Never hand-edit migration or model-snapshot files. Fix entities/configurations or the migration generator, then delete and regenerate an unapplied development migration with `dotnet ef migrations`.
8. **IP, clean-room, and outbound-license protection**: Never ingest third-party copyleft, source-available, proprietary, or otherwise incompatible source code, snippets, ASTs, SQL, migrations, tests, comments, or assets into implementation context or copy them into this repository. Externally informed work must pass through a source-free functional specification and use independently designed project-native structure, sequence, and organization. A dependency is forbidden unless its terms preserve every intended ISLAMU outbound licensing path or the Project Steward has documented separate licensing and distribution approval. See [`docs/internal/legal/IP_GOVERNANCE.md`](docs/internal/legal/IP_GOVERNANCE.md).
9. **Agent tooling and execution boundary (No Python/JS scripts)**: Agents must NEVER run or generate ad-hoc Python (`python`, `python3`, `python -c`) or JavaScript/Node (`node`, `npm`, `node -e`) helper scripts. File edits must use native agent editing tools (`apply_patch`, `replace_file_content`, `write_to_file`). Shell tasks must use standard POSIX Bash commands. Creating scripts is an absolute last resort (only when there is overwhelming, lasting ROI); any persistent repo tool belongs in `eng/` (e.g. `eng/scripts/` or `eng/tools/`) as a C# file-based script (`dotnet run eng/.../*.cs`) or Bash script. Never put dev tools in `.ci/scripts/` (strictly for CI/CD pipelines).
10. **Secrets Isolation & Source of Truth**: Secrets, passwords, API tokens, connection strings, and encryption keys must NEVER be hard-coded, embedded, or defined in `Explore.AppHost` (`AppHost.cs`), test files/fixtures, controllers, appsettings, or anywhere in source code. Secrets originate strictly from **Infisical**, explicit environment injection documented by **`.env.example`**, or the explicitly selected shared **.NET User Secrets** authority in **Development/Testing only**. User Secrets are rejected in every other environment and never act as fallback. Tests and local hosting must bind dynamically via an approved authority or secret provider mocks—never inline plaintext credentials.
11. **Greenfield Breaking Change Freedom (No Backward Compatibility Baggage)**: This repository is pre-release with 0 external adopters. Never preserve obsolete endpoints, bad DTO shapes, legacy columns, or adapter shims for backward compatibility. Breaking changes are encouraged whenever they simplify code or align with Clean Architecture.
12. **Strict Test Quality Over Quantity (No Mock-Mirroring or Scraping)**: Tests MUST guard true business invariants, rich domain state machines, concurrency races, tenant isolation, and security fail-closed semantics. Prohibit tautological mock-mirroring (`Received(1)`), framework-testing boilerplate (testing EF Core cancellation), raw source-code / CSS text scraping, and ephemeral mutation test project sprawl.
13. **Dual-Documentation Parity & Separation (Public vs Internal)**: Any change impacting external configuration (`.env.example`), deployment topologies (`docker-compose.yml`), public API endpoints, or administrative features MUST update both the public adopter guide in `docs/public/` (operator/adopter perspective on GitBook) and the technical source anchor in `docs/internal/` (C# architecture and invariants) within the same PR, following Single Responsibility without duplicating raw configs. See `docs/internal/DOCUMENTATION_ARCHITECTURE.md`.
14. **Self-Contained Interaction & Zero Plan-Opening Overhead**: Prompts, questions, feedback requests, and status reports to the developer MUST be completely self-contained and immediately actionable without requiring the developer to open `dev/active/<task>/...` or grep internal plan files. Agents must NEVER reference bare phase/task IDs (`P04/P06`, `T02.1`, `P03 gates`) in isolation. Every approval request, decision prompt, or milestone update MUST provide a self-contained Decision Brief inline: descriptive human names of features/components, current context, the exact choice with rationale, and clear recommended options with trade-offs. The implementation plan is internal working memory; the chat response is the developer console.
15. **The 3-Ring Progressive Verification Model & Yak-Shaving Quarantine**:
    - **Ring 1 (Inner Loop / Sliced)**: Subtask changes MUST be verified via fast in-memory TUnit sliced tests (`--treenode-filter "/*/*/*<TestClass>/*"`) targeting Domain or Application unit tests in **< 2 seconds**. Zero Docker containers or network I/O in the inner loop. 90%+ of algorithmic/normalization/business invariants belong in `Event.Domain.UnitTests`.
    - **Ring 2 (Phase Exit Gate)**: Verify the single touched project against ONE selected provider (e.g., SQLite in-memory or single PostgreSQL container) in **< 15 seconds**.
    - **Ring 3 (PR Acceptance / Programme Exit)**: Every independently merged PR runs its applicable affected-provider matrix, migration, architecture and other required acceptance checks before merge. Later programme PRs cannot own the first validation of already merged behavior. Final programme acceptance verifies cross-capability promises when their prerequisites exist. Preserve explicit user verification overrides with their scope and unrun-check limits; Tier 4 documentation still uses document checks only.
    - **Yak-Shaving Quarantine**: Agents are strictly FORBIDDEN from absorbing or repairing pre-existing unrelated test suite rot encountered during feature work. If an existing test fails outside the task's path, verify if it reproduces on an untouched base worktree, log it under `*-context.md` (or `dev/backlog/`), and quarantine it. Never derail feature implementation to fix unrelated persistence suite failures.
16. **No Warning Suppressions to Force Build/Tests**: Never suppress compiler warnings or analyzer diagnostics via `#pragma warning disable` or `[SuppressMessage]` to force a build through. Fix the underlying root cause. If an intentional compiler ratchet is needed, obtain explicit maintainer approval to adjust `Directory.Build.props`.
17. **Execution Continuity Directive for Approved Tasks**: Within the selected approved PR scope, continue implementation and proportional verification end-to-end without routine stage pauses. Stop at its review handoff; retain future required scope in the same canonical programme. Pause earlier only at material boundaries: requirement ambiguity, unexpected scope creep, irreversible actions, or explicit user direction.
18. **Targeted Verification Default & Verification Evidence**: Always target verification against the specific affected project(s) by default using the verified commands in [`PROJECTS.md`](PROJECTS.md). Every task completion, milestone report, or PR description must record exact commands executed and their outcomes, plus any checks not run and why. Never state or imply a build or test suite passed when it was not physically executed.
19. **Application-Owned Authority, EF-First Persistence**: C# owns authorization, business rules, workflows, concurrency coordination and completion. Keep that logic in Domain/Application services and handlers, not controllers or a second database application. Use EF Core/LINQ and supported provider libraries for ordinary persistence. The database supplies transactions, foreign keys, uniqueness, constraints and useful tenant isolation; narrow permissions support legitimate application operations. Do not introduce or retain stored procedures, privileged business routines or database-enforced workflow authority to prevent an application from performing operations it is authorized to manage. Remaining handwritten SQL needs a demonstrated EF/provider capability gap and a small documented storage primitive. Granting an approved application purpose the fixed permissions its workflow needs is normal implementation, not automatically a defect or a new approval request. Document credential-only compromise risk once; do not repeatedly reopen an accepted trade-off. Escalate genuinely new trust boundaries, secret exposure or destructive actions. Existing SQL contracts are transitional, not a reason to preserve business logic in SQL or silently remove controls before a verified C# replacement. See [the accepted persistence decision](docs/internal/adr/ADR-application-owned-persistence.md).
20. **Project Tracking with Plane Compose**: Every implementation plan carries a right-sized **Plane Tracking Plan**: one tracked item per separately merged pull request. A single-PR plan owns 1 Work Item; a 2–5-PR plan owns 1 parent Work Item plus 1 Sub-item per PR; phases, tests, docs, reviews, and commits never become items. Larger programmes retain the same canonical triad and an explicit tracking budget; more than 6 new items or a new Epic needs approval ([taxonomy §4.1](docs/internal/project-management/work-item-taxonomy-and-granularity-report.md#41-tracking-budget-per-implementation-plan-plan--plane-mapping), [plan-tracking protocol](.agents/skills/plane-compose/resources/plan-tracking.md)). Reuse an existing item when one fits. Planning authors `event/work/active-<task-slug>.yaml` from `event/templates/active-workitem.yaml` locally with `id:` omitted and `parent:` set to the capability Epic UUID (never place template `.yaml` files inside `event/work/`). Execution start pushes it (`plane push --work-only`) to mint canonical uppercase `EVENT-XXX` for native Git Development linking (`feat/EVENT-XXX-<task>`, `Refs: EVENT-XXX`, PR `[EVENT-XXX]`); Plane state changes per pull request (`In Progress` → `Review Needed` → `Done`), never per phase. Intermediate merges retain active YAML and the canonical triad. Only after the final scope's verified merge, reconciled acceptance and resolution of every retained obligation, fold the owned active blocks into `event/work/workitems.yaml` and retire the active file; no `plane pull` is needed. Worktree/branch cleanup is separate and requires current user authorization and preservation. Isolated worktrees must link `event/` via `ln -s ../../event event`. Validate locally (`plane schema validate`, `plane validate --offline`) and dry-run (`plane push --work-only --dry-run`) before additive pushes. Destructive operations (`--force`, `schema sync`, `--prune`), tracking trivial edits, and editing items the plan does not own are strictly forbidden. Work items follow the [work-item taxonomy standard](docs/internal/project-management/work-item-taxonomy-and-granularity-report.md) and the [Plane project management ADR](docs/internal/adr/ADR-plane-project-management-standardization.md): one `EVENT` project, completable vertical items, `Epic → Work Item → Sub-item`, Surface Labels, Version Modules, and `priority` as functional criticality. `plane-compose` owns YAML truth and ID minting; the Plane MCP server (`plane-mcp` skill) owns module membership, comments, links, and approved deletions. Never mint IDs through MCP, and never add a custom Plane REST client.
21. **Serial Execution & Resource Execution Profiles (`constrained` / `balanced` / `performance`)**: Always build and run `.NET` test projects **sequentially one project at a time** (never launch parallel `dotnet build`/`dotnet test` background jobs or bare solution-wide `dotnet test`), separating compilation (`dotnet build <Project.csproj> --configuration Release -m:1 -nr:false --verbosity quiet`) from execution (`dotnet test --project <TestProject.csproj> --configuration Release --no-build --verbosity quiet`). All 16 TUnit assemblies inherit memory-aware concurrency via `BoundedTestDiscoveryHook` + `TestExecutionProfile`, and Testcontainers builders bind RAM/JVM ceilings via `ContainerResourceBounds`. When `ISLAMU_EXECUTION_PROFILE=constrained` (recommended for low-RAM laptops, multi-tasking workstations, and AI agent sessions), pair it with `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_GCConserveMemory=5`, and a disk-backed `0700` `TMPDIR` (e.g. `$HOME/.cache/agent-tmp`) so `Directory.Build.props` disables `UseSharedCompilation`/`BuildInParallel`, `.agents/hooks/BuildCheck.cs` scopes to changed Release projects, and Linux `/tmp` `tmpfs` is not exhausted. Remote/high-RAM hosts remain unthrottled in `balanced` or `performance` mode or via `--maximum-parallel-tests` / `TUNIT_MAX_PARALLEL_TESTS` / `ISLAMU_CONTAINER_MEMORY_MB`.

**Full list:** [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md)

---

## 6. Task-Routing Entrypoints

| Starting Point | Go To |
|---|---|
| New request | [`.agents/contract/intents.yaml`](.agents/contract/intents.yaml) — find `triggers` |
| Known path | [`.agents/rules/`](.agents/rules/) — find matching `paths` |
| Pattern/Skill | [`.agents/skills/`](.agents/skills/) — load relevant `SKILL.md` |
| Build/Test | [`docs/internal/OPERATIONS.md#verification-policy`](docs/internal/OPERATIONS.md#verification-policy) |
| UI Workflow | [`docs/internal/BLAZOR_DEV_WORKFLOW.md`](docs/internal/BLAZOR_DEV_WORKFLOW.md) |
| Local agent browser authentication | [`docs/internal/BLAZOR_DEV_WORKFLOW.md#2-local-agent-browser-authentication`](docs/internal/BLAZOR_DEV_WORKFLOW.md#2-local-agent-browser-authentication) |
| Agent Ops | [`.agents/CONTEXT_ENGINEERING.md`](.agents/CONTEXT_ENGINEERING.md) |
| PR Review | [`.agents/skills/review-pr/SKILL.md`](.agents/skills/review-pr/SKILL.md) |
| Finalize a reviewed PR on `develop` (explicit `pr-cleanup #<PR number>` request) | [`.agents/skills/pr-cleanup/SKILL.md`](.agents/skills/pr-cleanup/SKILL.md) |
| Log Finding | [`.agents/skills/finding/SKILL.md`](.agents/skills/finding/SKILL.md) |
| Project Tracking / Plane | [`.agents/skills/plane-compose/SKILL.md`](.agents/skills/plane-compose/SKILL.md) (YAML) · [`.agents/skills/plane-mcp/SKILL.md`](.agents/skills/plane-mcp/SKILL.md) (remote) |
| Work-item sizing & taxonomy | [`docs/internal/project-management/work-item-taxonomy-and-granularity-report.md`](docs/internal/project-management/work-item-taxonomy-and-granularity-report.md) · [ADR](docs/internal/adr/ADR-plane-project-management-standardization.md) |

---

## 7. Targeted Fetch And Reuse Rule

### Persistent Programmes And Bounded PR Execution

The hierarchy is programme → PR scope → phase → task. **Not every plan should be
multi-PR:** default to 1 multi-phase PR (or 2 PRs along a concrete risk, trust, or
contract boundary) with atomic phase commits; reserve 3+ PRs only for genuinely
multi-week or cross-surface programmes with explicit justification, and never split
phases into unnecessary serial PRs that merge unwired code or throwaway interim
work. Keep the complete canonical `dev/active/<programme>/` triad in the main
checkout across all PRs. Planning owns
the full requested scope; the tasks registry owns explicit delegation, delivery,
reconciliation and cleanup facts. One delegated PR has one live detailed execution
ledger; its canonical selected section is a labelled snapshot. Explicit user-selected
in-tree execution uses that canonical section directly.

Resume existing ownership before selecting an eligible Planned candidate. Mark it
Ready only after its merged/reconciled prerequisites, shared contracts, acceptance,
paths and verification are complete. Checked historical tasks never choose topology.
Extract only the selected scope and required shared invariants, I-VSD constraints,
dependency contracts and commit packets; never move the whole canonical directory.
Hub/spoke workers may serve only that PR, not accumulate future PRs.

Reconcile actual delivery against original intent before review handoff and after
verified merge. Patch only selected canonical sections and justified shared decisions;
preserve future edits and every unmet requested obligation. Approval is not merge,
and squash/rebase merge evidence must not depend solely on original-tip ancestry.
Cleanup requires current user authorization and preservation/accounting of local
and ignored work. Intermediate PR merges retain the canonical triad and active
Plane file; programme retirement follows final reconciled acceptance and durable
knowledge graduation.

The [shared scope contract](.agents/skills/implementation-plan/resources/pr-scope-contract.md)
defines ownership/readiness; the
[execution lifecycle](.agents/skills/implement-tasks/resources/pr-execution-lifecycle.md)
defines native setup, handoff and recovery. Normalize legacy plans only on explicit
resume by inventorying actual delivery and remaining scope. For this documentation
rollout, preserve its root triad and apply selected-scope execution from the first
task; the user's explicit in-tree request takes precedence over default isolation.

When a task touches a topic covered by docs, skills, or rules, retrieve the **smallest relevant heading, symbol, or bounded range once**. Follow [`.agents/CONTEXT_ENGINEERING.md`](.agents/CONTEXT_ENGINEERING.md).

**Required context:**
- Use this file from injected session context; do not reread it when it is already present.
- Resolve only the matching entry from [`.agents/contract/intents.yaml`](.agents/contract/intents.yaml); never load the full registry into task context.
- Load only the required headings from relevant `docs/internal/*.md`, the matching skill routers, and matching path rules.
- Prefer graph, outline, symbol, heading, and diff retrieval over full-file reads.
- **Zero-Turn Blast Radius**: For multi-layer or high-criticality tasks, perform pre-flight impact analysis on Turn 1 via `code-review-graph` MCP tools (`get_impact_radius_tool`, `get_affected_flows_tool`) to inject a bounded structural context slice (Callers, Callees, Impacted Flows, Tests) into intake/planning before exploring files.
- Reuse an in-session `path + heading/symbol + revision` ledger. Reread only after the source changes, a concrete decision lacks evidence, or contradictory evidence appears.
- Before external functional research, third-party design analysis, or dependency selection, load the relevant sections of [`.agents/skills/ip-clean-room/SKILL.md`](.agents/skills/ip-clean-room/SKILL.md) and [`docs/internal/legal/IP_GOVERNANCE.md`](docs/internal/legal/IP_GOVERNANCE.md); do not load the full legal chain for ordinary official framework documentation.

---

## 8. Verification Baseline

Before the first product edit, ensure local tracking is fresh against upstream. In a clean root workspace on `develop`, fast-forward cleanly: `git fetch origin develop && git pull --ff-only origin develop`. Never pull into a dirty shared checkout or switch its branch. Fresh feature execution defaults to a selected-PR worktree (`.worktrees/<programme>--<scope>`) from updated merged target reality; an explicit user in-tree request keeps the current branch and canonical selected ledger in place. Establish the green baseline once for code changes. Do not rerun an unchanged baseline; every PR touching product code must still leave the build and minimum tests green.

**The 3-Ring Progressive Verification Hierarchy:**
1. **Ring 1 (Inner Loop — Subtask Level, < 2s)**:
   - Run ONLY the target test class using TUnit slicing: `--treenode-filter "/*/*/*<TestClass>/*"`.
   - Strictly in-memory (`Event.Domain.UnitTests` or `Event.Application.UnitTests`).
   - Zero Docker containers, zero network I/O, zero database setup lag.
2. **Ring 2 (Phase Exit Gate — Phase Level, < 15s)**:
   - Run a single Release build and at most ONE selected project test against a single selected provider.
   - Forbid running the multi-database provider matrix during intermediate phase exits.
3. **Ring 3 (PR Acceptance And Programme Exit)**:
   - Each PR runs the matrix, migration round-trips, architecture guardrails and other checks applicable to its changed scope before merge. Do not run unrelated layer suites.
   - Final programme acceptance verifies cross-capability outcomes after their prerequisites exist. Preserve explicit programme-specific user overrides and their limitations; do not generalize them silently or repeat unchanged passing checks.

**Scope & Layer Discipline:**
- **Tier 4 (Docs / Agent Context):** For documentation, agent context, markdown-only, or comment changes, DO NOT run `dotnet build` or .NET test suites. Verification is strictly scoped to markdown formatting, link integrity, and schema checks.
- **Layer-Bounded Execution:** Never run test suites belonging to unrelated architectural layers (e.g., no database integration tests for UI changes; no Blazor tests for CQRS handlers).
- **Yak-Shaving Quarantine Rule:** Never derail feature implementation to fix pre-existing test rot or broken fixtures outside the task path. Verify reproduction on clean base, log under `*-context.md`, quarantine the failure, and proceed with the assigned deliverable.

**Build & Sequential Test Commands (Code Changes Only):**
```bash
dotnet build <TargetProject.csproj> --configuration Release -m:1 -nr:false --verbosity quiet
dotnet test --project <TestProject.csproj> --configuration Release --no-build --verbosity quiet
```
Set `ISLAMU_EXECUTION_PROFILE=constrained` (alongside `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_GCConserveMemory=5`, and disk-backed `TMPDIR="$HOME/.cache/agent-tmp"`) on memory-constrained or multi-tasking machines; use `balanced` (default) or `performance` on dedicated high-memory hosts. Never re-introduce static `[assembly: ParallelLimiter<T>]` attributes (`Event.Architecture.Tests` enforces adaptive `BoundedTestDiscoveryHook` parity).

**Full Test List:** [`docs/internal/OPERATIONS.md#full-project-test-list`](docs/internal/OPERATIONS.md#full-project-test-list)

---

## 9. Agent Operational Baseline

- **Tooling & Execution**: Prohibit ad-hoc Python/Node scripts. Default to native agent edit tools and POSIX Bash. Keep persistent engineering tools in `eng/`; keep `.ci/scripts/` dedicated to CI/CD pipelines.
- **Subagents**: Use the lowest-cost capable model. Broad read-only discovery goes to economical scouts with the bounded output contract in [`.agents/CONTEXT_ENGINEERING.md`](.agents/CONTEXT_ENGINEERING.md); the main agent keeps decisions and synthesis. Do not delegate atomic lookups. Index: [`.agents/agents/README.md`](.agents/agents/README.md).
- **Memory**: Resume substantial work from its task-owned `*-context.md`; do not automatically load plan/context/tasks together. Durable findings live in `dev/_journal/`.
- **Todos**: Create immediately for multi-step tasks.
- **Context**: Follow [`.agents/CONTEXT_ENGINEERING.md`](.agents/CONTEXT_ENGINEERING.md); duplicate unchanged context is a defect.

### Validate commit messages before recording history

Before an authorized commit, confirm Git uses the repository checks:
`git config --get core.hooksPath` must report `.githooks` (or its absolute path).
If no custom hook directory is configured, activate it with
`git config core.hooksPath .githooks`; preserve any other configured checks.
The `commit-msg` hook runs native `preflight-commit` against the proposed message
and staged provenance before Git records it. Do not bypass hooks. CI retains
`preflight-range` as the final enforcement point.

Keep the skip declarations in one message argument:

```bash
git commit \
  -m "test(access): isolate committed cancellation observation" \
  -m "Observe only keys created by this invocation." \
  -m $'Changelog: skip\nChangelog-Reason: Internal test isolation correction.'
```

Only stage owned paths first. Native policy also accepts blank lines between
terminal declarations, but rejects duplicate/conflicting declarations, missing
skip reasons and invalid release metadata. See
[the detailed commit workflow](.agents/skills/conventional-commit/SKILL.md#cli-recipe).

### Readable Technical Communication

This applies to commit messages, PR descriptions, plans, I-VSD reports, progress/completion reports, and feedback or decision requests.

- Lead with the concrete problem, who is affected, what changes, and why it matters. Then explain the technical mechanism and reasoning.
- Improve readability by **adding explanations, not removing technical detail or terminology**. Define consequential terms in context and connect them to practical effects; include examples when needed.
- Preserve mechanisms, architecture, rationale, invariants, exceptions, trade-offs, exact identifiers, deployment/rollback actions, ethical reasoning, evidence, and uncertainty. Prefer a longer complete explanation over a concise account that loses information.
- Summaries introduce the full analysis; they do not replace it. Tables and file inventories support explanation rather than forcing the reader to decode it.
- Decision requests must explain the practical consequences and technical trade-offs of each option, the recommendation, and what happens after the answer, without requiring the developer to open a plan.

Use the [shared writing guide](.agents/skills/conventional-commit/resources/reader-first-writing.md) for examples and PR structure, and [readable I-VSD reports](.agents/skills/i-vsd/resources/reader-first-reports.md) for findings, ethical reasoning, and traceability. These rules apply even when no writing skill is loaded.

### Final Teaching Summary Requirement

Before an implementation agent ends a task, pauses for the user's next prompt, performs a handoff, or claims work is complete, the final response MUST teach the user what changed. Do not give only an abstract status line such as “email sending implemented” or “docs updated.” The user is a developer and must understand the implementation without opening the diff.

The final summary must be complete and technically specific. Explain the delivered result before the architecture/design pattern used, concrete libraries/frameworks/infrastructure/protocols, important files/classes/handlers/components changed, data/control flow, relevant best practices such as transactional outbox, CQRS/native operations, Clean Architecture, HAL affordance gating, tenant isolation, idempotency, retry/error handling, and what was verified or remains. Explain how the relevant mechanisms produce the result. Expand the account as needed so the user understands the implementation without losing technical substance to brevity.

### Self-Contained Human Interaction & Decision Brief Requirement

> **The Golden Invariant**: The developer should **never** need to open the implementation plan (`dev/active/<task>/...`) just to understand an agent's question, status update, or approval request.

Active dev-docs (`plan.md`, `tasks.md`, `context.md`) serve as machine/session working memory and an execution ledger. They are **not** the developer's primary user interface. Forcing the user to leave the conversation, navigate files, and cross-reference cryptic phase codes (e.g. *"Do you approve proceeding with P04/P06 while keeping both P03 gates explicitly open?"*) is an unacceptable agent UX failure.

Whenever an agent prompts for approval, requests architectural direction, reports milestone completion, or flags a blocker, the response MUST be formatted as a **Self-Contained Decision Brief**:

1. **Context & Current Position**: 1–2 sentences on what was just completed or where the workstream currently stands.
2. **Plain-English Substance**: Always use descriptive feature/component names alongside any phase numbers (e.g., *"Phase 4 (PostgreSQL Outbox Worker & Dead-Letter Dispatch)"* instead of bare *"P04"*).
3. **The Exact Decision & Why It Matters**: Explain in plain English what decision is needed, why it arose, and what the real-world trade-off is (e.g., *"Why keep Phase 3 gates open? Because Redis distributed locking requires integration tests that depend on the benchmark harness"*).
4. **Structured Actionable Options**: Provide explicit, numbered choices with a clear recommendation (e.g., `Option A (Recommended): ...`, `Option B: ...`) and the pros/cons of each, so the developer can approve or guide in seconds without leaving chat.
5. **Immediate Next Action**: Clearly state what the agent will execute the moment the user responds.

---

## 10. Tool-Specific Bootloaders (Single Entrypoint Architecture)

`AGENTS.md` is the **single source of truth** for all agent instructions. Harness-specific files (`CLAUDE.md`, `.github/copilot-instructions.md`, `.cursorrules`) are **pure pointers** that redirect to `AGENTS.md` with zero complementary or diverged implementations.

| Tool / Harness | Entry File | Nature of Entry File | Dynamic Rules Injected Via |
|---|---|---|---|
| OmO (OpenCode / Senpi / Codex LazyCodex) | `AGENTS.md` (this) | Primary contract | [`.omo/rules/*.md`](.omo/rules/) (Hook: `rules-injector`, picomatch + distance) |
| Claude Code | `CLAUDE.md` | Pure pointer to `AGENTS.md` | Session AGENTS.md ingestion |
| Cursor / Windsurf | `.cursorrules` | Pure pointer to `AGENTS.md` | Session AGENTS.md ingestion |
| GitHub Copilot | [`.github/copilot-instructions.md`](.github/copilot-instructions.md) | Pure pointer to `AGENTS.md` | [`.github/instructions/`](.github/instructions/) (`applyTo` globs) |
| Gemini / Antigravity | [`AGENTS.md`](AGENTS.md) | Primary contract | Session rules injection |

> **Twin Rules Policy**: Path-scoped rules are maintained as identical copies in both `.agents/rules/*.md` (for the repository contribution contract system) and `.omo/rules/*.md` (for OmO's native `rules-injector` hook). When editing a rule, update both twin files — each twin's `ABOUTME:` header documents its counterpart path. This dual presence ensures that agents running through **any** harness receive automatic path-scoped rule injection without manual loading.

---

## Approvals

Generally speaking, I approve of the actions, commands, and tools required to complete the task I requested.

If I ask you to create a UI Pull Request with screenshots, I expect you to upload those screenshots and include them in the description. These are examples, not an exhaustive list. Use your judgment to apply the same principle to similar situations.

Approve the commands and tools needed to complete the task. Ask me first only when there is a real concern about exposing sensitive information or an action goes far beyond what I requested in an irreversible way.

When a step doesn't need my input, keep going. Put status notes in the same message as your next action. Stop and ask only when you can't continue without me, or before anything destructive: deleting data, force-pushing, or changing anything outside this repository.

---

## Local Configuration Overrides

If an `AGENTS.local.md` file exists in the repository root, inspect and follow all instructions, environment overrides, and system-specific constraints defined in it. Treat rules in `AGENTS.local.md` as overriding or extending the guidelines in this document. When an isolated worktree is spawned (e.g. via `implement-tasks`), `AGENTS.local.md` is copied into the worktree root (never moved), ensuring local environment constraints remain active across isolated executions without git tracking.

---

<!-- code-review-graph MCP tools -->
## MCP Tools: code-review-graph

**IMPORTANT: This project has a knowledge graph. ALWAYS use the
code-review-graph MCP tools BEFORE using Grep/Glob/Read to explore
the codebase.** The graph is faster, cheaper (fewer tokens), and gives
you structural context (callers, dependents, test coverage) that file
scanning cannot.

### When to use graph tools FIRST

- **Exploring code**: `semantic_search_nodes_tool` or `query_graph_tool` instead of Grep
- **Understanding impact**: `get_impact_radius_tool` instead of manually tracing imports
- **Code review**: `detect_changes_tool` + `get_review_context_tool` instead of reading entire files
- **Finding relationships**: `query_graph_tool` with callers_of/callees_of/imports_of/tests_for
- **Architecture questions**: `get_architecture_overview_tool` + `list_communities_tool`

Fall back to Grep/Glob/Read **only** when the graph doesn't cover what you need.

### Key Tools

| Tool | Use when |
| ------ | ---------- |
| `detect_changes_tool` | Reviewing code changes — gives risk-scored analysis |
| `get_review_context_tool` | Need source snippets for review — token-efficient |
| `get_impact_radius_tool` | Understanding blast radius of a change |
| `get_affected_flows_tool` | Finding which execution paths are impacted |
| `query_graph_tool` | Tracing callers, callees, imports, tests, dependencies |
| `semantic_search_nodes_tool` | Finding functions/classes by name or keyword |
| `get_architecture_overview_tool` | Understanding high-level codebase structure |
| `refactor_tool` | Planning renames, finding dead code |

### Workflow

1. The graph auto-updates on file changes (via hooks).
2. Use `detect_changes_tool` for code review.
3. Use `get_affected_flows_tool` to understand impact.
4. Use `query_graph_tool` pattern="tests_for" to check coverage.
