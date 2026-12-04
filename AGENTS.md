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
3. Never bypass tenant isolation — `INV-TENANT-001`; never hand-edit migrations or model snapshots, or move business authority into SQL — `INV-PERSIST-001`, `INV-PERSIST-002`, `INV-PERSIST-003`.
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

## Local overrides

If `AGENTS.local.md` exists in the repository root, follow it: it extends or overrides this file with machine-specific
constraints and is copied (never moved) into isolated worktrees.
