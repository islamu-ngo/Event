---
doc_type: invariant
owner: maintainers
source_of_truth: .agents/contract/invariants.json
last_verified: 2026-12-04
---

# AGENTS.md — Contribution Constitution

The always-on contract for every AI tool and contributor. It holds only what must never happen, where authority
lives and how to verify. Everything else loads on demand. Rules are cited by stable `INV-*` id; positional rule
numbers are retired (archaeology: `eng/enforcement/retired-rule-map.json`).

## Posture

Pre-release greenfield: zero users, zero external adopters. Breaking changes that simplify the design are preferred;
obsolete endpoints, DTO shapes, columns and adapters are deleted, never shimmed (`INV-GOV-007`).

## Authority

| Order | Source | Answers |
|---|---|---|
| 1 | [`docs/internal/INVARIANTS.md`](docs/internal/INVARIANTS.md) (generated from `.agents/contract/invariants.json`) | What must never happen, who owns it, which gate fails |
| 2 | [`.agents/contract/intents.yaml`](.agents/contract/intents.yaml) | Change class, surface class, paths in scope, required reads, tests, docs, forbidden actions |
| 3 | [`.agents/rules/*.md`](.agents/rules/) | Path-scoped deltas for the files being edited |
| 4 | [`.agents/skills/*/SKILL.md`](.agents/skills/) | Procedures: planning, execution, review, reporting, commits |
| 5 | [`docs/internal/OPERATIONS_REFERENCE.md`](docs/internal/OPERATIONS_REFERENCE.md), [`PROJECTS.md`](PROJECTS.md), [`docs/internal/GOVERNANCE.md`](docs/internal/GOVERNANCE.md) | How to verify, project map, conventions |

Known deviations live only in [`docs/internal/DEBT_REGISTER.md`](docs/internal/DEBT_REGISTER.md); they are never
guidance. [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md) is an index over these sources.
When any rule conflicts with a request, stop and ask the user. Never assume an exception.

## Prohibitions

1. Never return DTOs from repositories, inject validators, or break the identifier-type rule — `INV-LAYER-001`, `INV-LAYER-002`, `INV-LAYER-003`; never reference API-owned layers from Blazor — `INV-LAYER-004`; never add implicit entity defaults — `INV-DOMAIN-001`.
2. Never let an anonymous endpoint change state, derive identity outside the principal extensions, or gate a UI affordance on claims instead of `_links` — `INV-AUTH-001`, `INV-AUTH-002`, `INV-HAL-001`, `INV-HAL-002`, `INV-HAL-003`.
3. Keep tenant isolation and write junction rows through repositories. Never hand-edit migrations or model snapshots. Use C# for business rules and authorization, EF Core and LINQ for ordinary reads and writes — `INV-TENANT-001`, `INV-PERSIST-001`, `INV-PERSIST-002`, `INV-PERSIST-003`.
4. Never place secrets in source, `Explore.AppHost`, tests, controllers or appsettings — `INV-SECRET-001`.
5. Never ingest third-party source or add a dependency that blocks an outbound licensing path — `INV-IP-001`, `INV-IP-002`.
6. Never run or author ad-hoc Python or JavaScript; persistent tools are C# or Bash in `eng/` — `INV-TOOL-001`.
7. Never suppress warnings or disable analyzers to pass a build, run builds or tests in parallel, or put a gate outside the required workflow or behind `continue-on-error` — `INV-BUILD-001`, `INV-BUILD-002`, `INV-BUILD-003`, `INV-GOV-003`.
8. Never add a normative rule without an `INV-*` id, owner and gate, and never describe current debt as a rule — `INV-GOV-002`.
9. Never add a temporary without an owner and expiry, or raise a ratchet allowlist in the change that adds the violation — `INV-GOV-004`, `INV-GOV-005`.
10. Never hand-edit generated views (`INVARIANTS.md`, `DEBT_REGISTER.md`, `DRIFT_TREND.md`) or `.omo/rules` twins — `INV-GOV-006`.
11. Never add a second mechanism for a capability: no scaffolded or literal routes, wire envelopes, literal failure switches or rate-limit policies, parallel OpenAPI pipelines, request-container lookups or generic CRUD controllers — `INV-SEAM-003`, `INV-ROUTE-001`, `INV-ROUTE-002`, `INV-WIRE-001`, `INV-WIRE-002`, `INV-WIRE-003`, `INV-FAILURE-001`, `INV-ERROR-001`, `INV-LIMIT-001`, `INV-OAS-001`, `INV-API-001`, `INV-API-002`.
12. Never change middleware order without flow evidence, hand-roll timer loops, mutate query specifications, silently ignore filters, weaken validators or omit response-shaping inputs from cache keys — `INV-SEAM-001`, `INV-SEAM-002`, `INV-QUERY-001`, `INV-FILTER-001`, `INV-CONC-001`, `INV-CACHE-001`.
13. Never write tests that mirror mocks, test the framework or scrape source text; never repair unrelated test rot inside feature work — `INV-TEST-001`, `INV-VERIFY-001`; never add unreadable boolean call sites or bloated positional records — `INV-READ-001`, `INV-READ-002`; never generate `ABOUTME:` headers or block-scoped namespaces — `INV-STYLE-001`, `INV-STYLE-002`.
14. Never report an unexecuted check as passed, send a prompt that requires opening plan files or cites bare phase ids, stall an approved scope, skip a paired public/internal doc update, or mint tracking ids outside `plane push` — `INV-VERIFY-002`, `INV-DOC-002`, `INV-GOV-001`, `INV-DOC-001`, `INV-TRACK-001`.

## Persistence

For persistence changes, apply [the EF-first decision](docs/internal/adr/ADR-application-owned-persistence.md#choosing-a-persistence-path)
before writing SQL. A permission denial calls for checking the selected login, grants, tenant policies and
restricted projections. It does not demonstrate an EF Core limitation. Keep application CRUD, workflow
coordination and response shaping in C#. Document the specific capability gap and coverage for any
handwritten provider primitive under `INV-PERSIST-002`.

## Verification

Target the affected projects ([`PROJECTS.md`](PROJECTS.md)); one project at a time; Release; record every command and
outcome. Tier 4 documentation work runs document checks only. Details and the three-ring model:
[`OPERATIONS_REFERENCE.md` § 1](docs/internal/OPERATIONS_REFERENCE.md#1-verification).

```bash
export TMPDIR="$HOME/.cache/agent-tmp" ISLAMU_EXECUTION_PROFILE=constrained \
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5
dotnet build <Project.csproj> --configuration Release -m:1 -nr:false --verbosity quiet
dotnet test --project <TestProject.csproj> --configuration Release --no-build --verbosity quiet
dotnet test --project <TestProject.csproj> --configuration Release --no-build -- --treenode-filter "/*/*/*<TestClass>/*"
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/*/*[Category=Governance]"
```

## Work

1. **Classify** the change in `intents.yaml`: resolve one intent, its criticality and its surface class. `wire`,
   `seam` and `build` changes get adversarial invariant review regardless of tier.
2. **Load** only the intent's required reads, the matching rules and skills — the smallest heading, once
   ([`.agents/CONTEXT_ENGINEERING.md`](.agents/CONTEXT_ENGINEERING.md)). Use the code-review-graph MCP tools before
   Grep or Read for blast radius and structure.
3. **Edit** within `paths_in_scope`: Domain → Application → Infrastructure → API.
4. **Verify** proportionally, **review** with the intent's protocol, **report** per the `implement-tasks` skill
   (§ Reporting: self-contained Decision Briefs and a final teaching summary).

Plans and execution: [`implementation-plan`](.agents/skills/implementation-plan/SKILL.md),
[`implement-tasks`](.agents/skills/implement-tasks/SKILL.md), [`review-pr`](.agents/skills/review-pr/SKILL.md),
[`conventional-commit`](.agents/skills/conventional-commit/SKILL.md) (hooks stay active; stage literal owned paths),
[`plane-compose`](.agents/skills/plane-compose/SKILL.md). Operational detail, harness entry points and rule twins:
[`OPERATIONS_REFERENCE.md`](docs/internal/OPERATIONS_REFERENCE.md).

## Approvals

Generally speaking, I approve of the actions, commands, and tools required to complete the task I requested.

If I ask you to create a UI Pull Request with screenshots, I expect you to upload those screenshots and include them in the description. These are examples, not an exhaustive list. Use your judgment to apply the same principle to similar situations.

Approve the commands and tools needed to complete the task. Ask me first only when there is a real concern about exposing sensitive information or an action goes far beyond what I requested in an irreversible way.

When a step doesn't need my input, keep going. Put status notes in the same message as your next action. Stop and ask only when you can't continue without me, or before anything destructive: deleting data, force-pushing, or changing anything outside this repository.

## Readable Technical Communication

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

## Local overrides

If `AGENTS.local.md` exists in the repository root, follow it: it extends or overrides this file with machine-specific
constraints and is copied (never moved) into isolated worktrees.
