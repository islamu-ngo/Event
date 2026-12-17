---
doc_type: invariant
owner: maintainers
source_of_truth: .agents/contract/invariants.json
last_verified: 2026-12-17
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
2. Authorize writes (only reviewed public-transactional or signature-gated exceptions); GET is not automatically public. Use EventControllerBase and PlatformIdentityPrincipalExtensions for identity, `_links` rather than claims for UI actions — `INV-AUTH-001`, `INV-AUTH-002`, `INV-HAL-001`, `INV-HAL-002`, `INV-HAL-003`.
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

Use the constrained profile and serial build, then `--no-build` slices. Preserve independent assertions,
production provisioning, controlled time and reported quarantine; no skips or retries to green
(`INV-TEST-001`, `INV-TEST-002`, `INV-TEST-003`, `INV-TEST-004`, `INV-VERIFY-001`).

## Work

1. **Classify by effect**, not keywords: [four authorization routes](.agents/contract/README.md#one-denial-four-tasks).
   Resolve the primary intent, additive obligations, criticality and surface. `wire`, `seam` and `build` changes
   get adversarial invariant review regardless of tier. Reclassify before crossing an authority boundary.
2. **Load** only the intent's required reads, the matching rules and skills — the smallest heading, once
   ([`.agents/CONTEXT_ENGINEERING.md`](.agents/CONTEXT_ENGINEERING.md)). Use the code-review-graph MCP tools before
   Grep or Read for blast radius and structure.
3. **Trace** the [capability](docs/internal/DEVELOPER_GUIDE.md#4-codebase-navigation-compass) to its owner and proof.
   Expand to provider detail only for an unresolved decision, history last. Edit within `paths_in_scope`:
   Domain → Application → Infrastructure → API. On resume recover live ownership first.
4. **Verify** proportionally, **review** with the intent's protocol, **report** per the `implement-tasks` skill
   (§ Reporting: self-contained Decision Briefs and a final teaching summary).
   For implementation, carry the [Invariant Card](.agents/skills/implement-tasks/SKILL.md#invariant-card):
   verbatim statements, owners, gate commands or planned review targets, actual evidence and limits.
   Missing evidence blocks review handoff; planned controls get manual counterexamples, not invented passes.

Plans and execution: [`implementation-plan`](.agents/skills/implementation-plan/SKILL.md),
[`implement-tasks`](.agents/skills/implement-tasks/SKILL.md), [`review-pr`](.agents/skills/review-pr/SKILL.md),
[`conventional-commit`](.agents/skills/conventional-commit/SKILL.md) (hooks stay active; stage literal owned paths),
[`plane-compose`](.agents/skills/plane-compose/SKILL.md). Operational detail, harness entry points and rule twins:
[`OPERATIONS_REFERENCE.md`](docs/internal/OPERATIONS_REFERENCE.md).

## Approvals

Proceed with necessary in-scope actions, commands and tools; pair updates with the next action (`INV-GOV-001`).
Limit external writes to the outcomes and destinations authorized by the request or its approved workflow.
For example, a request to open a UI PR with screenshots includes checking the images for sensitive data,
uploading those screenshots to that PR and embedding them in its description. A local UI review alone does not.
Ask first for material ambiguity, scope growth, sensitive disclosure, destructive or irreversible actions
(including data deletion or force-push), changes outside this repository or any required approval.
Respect explicit stops and unresolved ownership.

## Readable Technical Communication

For commits, PRs, plans, I-VSD, reports and requests, lead with the problem, who is affected, the change and why.
Define terms in context. Add explanation rather than cutting mechanisms, rationale, invariants, exceptions,
trade-offs, identifiers, deployment/rollback, ethics, evidence or uncertainty. Summaries and tables support
the analysis; they do not replace it.

Use the [shared writing guide](.agents/skills/conventional-commit/resources/reader-first-writing.md) for examples and PR structure, and [readable I-VSD reports](.agents/skills/i-vsd/resources/reader-first-reports.md) for findings, ethical reasoning, and traceability. These rules apply even when no writing skill is loaded.

### Final Teaching Summary Requirement

Before ending, pausing, handing off or claiming completion, teach the result without requiring the diff.
Name the important files, classes, handlers and components. Explain how the architecture, patterns, frameworks,
libraries, infrastructure and protocols produce the result. Trace relevant data/control flow, Clean Architecture
boundaries, CQRS/native operations, tenant isolation, HAL affordance gating, transactional outbox, idempotency,
retries and errors. Include exact commands, outcomes, omissions and remaining work (`INV-VERIFY-002`).

### Self-Contained Human Interaction & Decision Brief Requirement

Prompts and reports stand alone without opening plans (`INV-DOC-002`). For approvals, architectural choices,
milestones and blockers, use a **Self-Contained Decision Brief**: 1–2 sentences of context, descriptive feature
names alongside IDs, the exact decision and stakes, numbered options with practical and technical pros/cons,
recommendation and immediate next action. Give enough detail to decide in chat.
See [Reporting](.agents/skills/implement-tasks/SKILL.md#reporting).

<!-- code-review-graph MCP tools -->
## MCP Tools: code-review-graph

Always use the graph before Grep/Glob/Read for exploration. If unavailable or incomplete, record the gap
and use bounded native reads for missing evidence. Hooks refresh the graph; verify against the active checkout.

| Question | Tools |
|---|---|
| Structure and relationships | `get_architecture_overview_tool`, `list_communities_tool`, `semantic_search_nodes_tool`, `query_graph_tool` (`callers_of`, `callees_of`, `imports_of`, `tests_for`) |
| Impact and coverage | `get_impact_radius_tool`, `get_affected_flows_tool`, `query_graph_tool` with `tests_for` |
| Review and refactoring | `detect_changes_tool` + `get_review_context_tool`; `refactor_tool` for renames and dead code |

## Local overrides

If `AGENTS.local.md` exists in the repository root, follow it: it extends or overrides this file with machine-specific
constraints and is copied (never moved) into isolated worktrees.
