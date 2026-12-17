---
doc_type: procedure
owner: maintainers
source_of_truth: .agents/CONTEXT_ENGINEERING.md
last_verified: 2026-12-04
---

# Context Engineering Contract

## 0. Posture

The repository is pre-release greenfield: breaking changes are preferred over compatibility shims (`INV-GOV-007`), and
the maintainers will refactor this framework when a public release requires compatibility. Tests guard rich domain
state, invariants, concurrency, tenant isolation and fail-closed security; they never mirror mocks, test framework
mechanics or scrape source text (`INV-TEST-001`). Stryker threshold gating is disabled during greenfield development.

### Human readability versus agent context efficiency

- **Human-facing documents expand explanation.** ADRs, I-VSD reports, commit bodies and decision briefs explain
  meaning, scenarios and causes before mechanics; never shorten them to meet a brevity target.
- **Agent context stays targeted.** Skill entry points are lightweight routers; templates, checklists and references
  live under `resources/` and are retrieved on demand.
- **Principle:** never delete technical information to save tokens; structure documents for heading- and
  symbol-level retrieval.

## Objective

Give the main agent the smallest decision-complete working set. Repository context is retrieved once, summarized
once, and reused until the underlying file or decision changes.

## Context Ledger

The main agent keeps a short in-session ledger of loaded evidence using `path + heading/symbol + revision`. Before
retrieving anything, check the ledger and the current conversation.

- Do not reread unchanged content already present in the session.
- A summary does not require reopening its sources unless the source changed, the summary is insufficient for a
  concrete decision, or contradictory evidence appears.
- After an edit, reread only the changed symbol or section and the invalidated callers or tests.
- A handoff names evidence locations; it does not paste source, logs, plans or previous conversation text.

## Retrieval Order

1. Resolve the primary intent and any applicable additive routing entries; never load the full intent registry as task context.
2. Resolve the invariants the intent cites (`invariant_ids`) from [`docs/internal/INVARIANTS.md`](../docs/internal/INVARIANTS.md).
3. Use the knowledge graph or a structural outline to locate owners, symbols, callers and tests.
4. Retrieve only the required symbol, Markdown heading or bounded line range.
5. Load one sibling pattern (prefer [`docs/internal/exemplars/`](../docs/internal/exemplars/)) and the directly
   relevant test when implementation needs precedent.
6. Expand only when the first retrieval leaves a named decision unresolved.

Raw full-file reads are a fallback for small files with no structural retrieval path.

## Pre-Flight Blast Radius

For multi-layer or high-criticality work, run the `code-review-graph` impact tools (`get_impact_radius_tool`,
`get_affected_flows_tool`) on turn 1 and inject a bounded structural slice (about 1 KB) into the intake notes or plan:

```yaml
# Injected Structural Context (Pre-Flight Blast Radius)
Target: <Namespace.ClassName.MethodName>
Callers (Upstream):
  - <Controller.Action> (Route: <route_template>)
Callees (Downstream):
  - <Repository.Method>
  - <Outbox.EnqueueAsync> (Event: <DomainEventName>)
Impacted Flows:
  - Flow: <BusinessFlowName> (Criticality: <Tier>)
Test Coverage:
  - <PathToTests>
```

Map the vertical chain (route → native CQS handler → outbox event → repository → tests) before authoring changes, so
downstream side effects (outbox events, cache invalidation, UI links) are captured up front.

## Default Budgets

The machine-readable limits live once in [`benchmarks/cold-start-tasks.yaml`](benchmarks/cold-start-tasks.yaml) under
`context_budget`: additional bootstrap after the injected `AGENTS.md`, one retrieval result, the initial discovery
result, scout output, duplicate unchanged bytes and full-registry reads. Governance document line budgets live in
[`eng/enforcement/context-surface.json`](../eng/enforcement/context-surface.json) and are enforced by
the `ContextSurfaceTests` architecture tests.

When a tool would exceed a budget, return a summary plus artifact or path handles and retrieve the next section only if
needed. Build and test tools keep full logs outside the conversation and return exit code, counts, the first
actionable failures and the artifact path.

## Model Economy And Delegation

Use model capability for decisions, not for bulk reading.

| Work | Default model tier |
|---|---|
| File discovery, symbol inventory, documentation routing, codebase search, mechanical evidence collection | `economical` |
| Focused implementation and deterministic verification | `balanced` |
| Architecture synthesis, security/privacy judgement, adversarial review, unresolved multi-system debugging | `advanced` |

The main agent keeps goals, constraints, decisions and synthesis. Economical read-only scouts receive one narrow
question, exact scope and the machine-readable result cap; they return findings and locations only, never raw files,
command logs or copied documentation. Escalate a scout only after a concrete ambiguity or failed evidence pass. Do not
delegate an atomic lookup: each subagent pays its own bootstrap cost.

## Criticality Matrix

Context budgets adapt to the criticality tier resolved from [`.agents/contract/intents.yaml`](contract/intents.yaml).
The intent's `surface_class` adds a second axis: `wire`, `seam` and `build` changes get adversarial invariant review
regardless of tier.

| Criticality tier | Exploration protocol | Intake and inquiry mode | Test strategy | Multi-agent review |
|---|---|---|---|---|
| **Tier 0: Sovereign** | Exhaustive knowledge graph (callers, callees, outbox, DB locks, ADRs) | Mandatory `/grill-me` (money flows, hold expiration, refund authority) | Invariant-breaker concurrency tests + PostgreSQL container races | Anonymized epistemic MAD (weighted voting) |
| **Tier 1: Security** | Exhaustive graph + policy (Cerbos, BFF, global filters, tokens) | Mandatory `/grill-me` (threat modeling, fail-closed auth, tenant spoofing) | Invariant breakers + multi-provider DB tests + tenant isolation | Anonymized epistemic MAD (weighted voting) |
| **Tier 2: Privacy** | Exhaustive data flow (all `*Pii` fields, `IAiContextGateway`, log sinks) | Mandatory `/grill-me` (erasure authority, anti-resurrection, receipt tokens) | Invariant breakers + log-sink PII scans + purge tests | Anonymized epistemic MAD (weighted voting) |
| **Tier 3: Domain State** | Bounded caller/callee tracing of the target aggregate or handler | Standard Q&A (only if requirements are ambiguous) | Pure domain invariant and CQRS contract tests | Peer review (`backend-engineer-agent`) |
| **Tier 4: Standard** | Local surface reading (target razor/css/doc file only) | Autonomous defaults | HAL affordance and component render tests (`_links`) | Lightweight self-check (`presentation-engineer-agent`) |

## In-Session Test Economy

Verification follows the three-ring model and quarantine rule in
[`OPERATIONS_REFERENCE.md` § 1](../docs/internal/OPERATIONS_REFERENCE.md#1-verification) (`INV-VERIFY-001`). Run only
the test project that protects the modified layer:

| Modified source path | Permitted test suites | Forbidden suites (sprawl) |
|---|---|---|
| `docs/**`, `.agents/**`, `dev/**`, `*.md` | None (Markdown, link and schema checks only) | All `dotnet build` and test runs |
| `src/Explore.Blazor.Client/**` | `Explore.Blazor.Client.Tests`, `Event.Architecture.Tests` | Application, Domain, Persistence and API integration suites |
| `src/Explore.Blazor/**` (BFF) | `Explore.Blazor.IntegrationTests`, `Event.Architecture.Tests` | Persistence, Domain, Application, Quartz integration suites |
| `src/Explore.Application/**` | `Event.Application.UnitTests`, `Event.Architecture.Tests` | Blazor client suites; persistence container suites unless a repository port changed |
| `src/Explore.Domain/**` | `Event.Domain.UnitTests`, `Event.Application.UnitTests` | Blazor UI, BFF and Quartz integration suites |
| `src/Explore.Persistence/**` | `Event.Persistence.IntegrationTests`, `Event.Architecture.Tests` | Blazor UI, BFF and secrets unit suites |
| `src/Explore.API/**` | `Event.API.IntegrationTests`, `Event.Architecture.Tests` | Blazor client UI and secrets unit suites |
| `src/Explore.Infrastructure/Secrets/**` | `Explore.Infrastructure.Tests`, `Event.Architecture.Tests` | Unrelated UI or database-provider suites |
| `src/Explore.ServiceDefaults/Secrets/**`, `src/Explore.ServiceDefaults/DataProtection/**` | Native secret/host slices in `Explore.Infrastructure.Tests`, `Explore.Blazor.IntegrationTests`, `Event.API.IntegrationTests`, `Event.Standalone.IntegrationTests`; architecture boundaries | Unrelated business or provider-matrix suites |
| `eng/tools/Explore.AssuranceAudit/**`, `eng/enforcement/**` | Governance slice of `Event.Architecture.Tests` (`[Category=Governance]`) | Product integration suites |

During active development run only the target class with `--treenode-filter "/*/*/*<TestClass>/*"`; full project runs
are for phase exits and PR acceptance. Shift 90 % or more of algorithmic, normalization, validation and state-machine
checks into in-memory domain tests (under 50 ms); persistence integration tests cover EF mapping, foreign-key
cascades and provider dialect behaviour only.

## Research Boundary

Repository research stays local first. Official documentation or external research is loaded only for a named
unresolved framework, protocol, dependency, standard or advisory question. Results are summarized into
repository-relevant facts and source handles; raw external content never enters implementation context
(`INV-IP-001`). Tooling stays native (`INV-TOOL-001`); secrets stay with approved authorities (`INV-SECRET-001`).

## Human-Agent Interaction

Active task artifacts (`plan.md`, `tasks.md`, `context.md` in `dev/active/<task>/`) are machine and session working
memory, not the developer's interface. Prompts, approvals and reports are self-contained Decision Briefs
(`INV-DOC-002`); the format lives in [`implement-tasks` § Reporting](skills/implement-tasks/SKILL.md#reporting).

## Workstream And Handoff State

For a substantial programme, resume from the canonical `*-context.md`, then its PR registry or current task and only
the referenced design headings. Resolve existing delegation, review or finalization before selecting a new Planned
candidate; mark it Ready only after merged and reconciled prerequisites and complete contracts are verified. Do not
load the whole triad automatically or choose topology from historical checkboxes.

The hierarchy is programme → PR scope → phase → task. A plan has 1–2 PR scopes: one multi-phase PR by default, two
at one real boundary. Three or more are fine when every boundary names a forcing reason in the plan's PR Count
Justification ([boundary test](skills/implementation-plan/resources/pr-scope-contract.md#boundary-test)); standalone
value, review convenience, size and "cross-surface" are not reasons.
The canonical triad stays in the main checkout across PRs. One delegated execution copy owns only the selected PR's
live ledger; the canonical selected checklist is a labelled snapshot, and explicit in-tree execution keeps the
canonical section live. Extraction includes the shared invariants, scenarios, I-VSD constraints,
predecessor/downstream contracts, verification and exact commit packets.

Use the [scope contract](skills/implementation-plan/resources/pr-scope-contract.md) and
[execution lifecycle](skills/implement-tasks/resources/pr-execution-lifecycle.md). Before review and after merge,
reconcile original intent with delivery, changed decisions, evidence and unmet obligations; patch selected sections
and justified shared decisions only. Required scope remains in the programme unless the user removes it. Cleanup is
separate from delivery: it requires current user authorization, native merge evidence and preservation of ignored and
local work. The final step for a reviewed PR targeting `develop` is a separate user invocation of
[`pr-cleanup #<PR number>`](skills/pr-cleanup/SKILL.md).

Context is a pointer, not a chronological handoff log. Use the
[Restart template](skills/implementation-plan/resources/operational-artifacts.md#restart-template) and its
[context budget](skills/implementation-plan/resources/operational-artifacts.md#context-file)
in the one live task ledger for capability, status, evidence and next action. Use the
[recovery procedure](skills/implement-tasks/resources/pr-execution-lifecycle.md#recover-a-pending-action)
to reconcile ownership and retire only ended holds; history stays evidence, not authority. Retrieve long evidence
by its recorded path only when needed. Generic dev-directory README and handoff templates are intentionally absent
because directory-context systems may inject them into every nested read.

## Multi-Harness Rules

| Location | Consumed by | Discovery |
|---|---|---|
| `.agents/rules/*.md` (authoritative) | ISLAMU contract (all agents via `AGENTS.md`), Gemini/Antigravity | Intent `must_read_docs` and matching `paths` |
| `.omo/rules/*.md` (generated twins) | OmO (OpenCode, Senpi, Codex LazyCodex) | `rules-injector`: picomatch globs over YAML frontmatter, distance weighting, char-budget truncation (12K/rule, 40K total) |
| `.claude/rules/`, `.cursor/rules/`, `.github/instructions/` | Claude Code, Cursor/Windsurf, GitHub Copilot | Native injection |

Twins are never symlinks: OmO's rules engine deduplicates by `realpathSync`, which would collapse symlinked twins into
one candidate. OmO frontmatter matching accepts `globs:`, `paths:`, `alwaysApply: true`, `description:` and negative
globs (`!pattern`). Authority with OmO follows the constitution: registry ([`INVARIANTS.md`](../docs/internal/INVARIANTS.md))
→ intent → path rule (injected `.omo` twin or loaded `.agents` original, identical by construction) → skill →
reference.

## QA Evidence Gate

For Tier 0, 1 and 2 changes, record verification evidence as plain files under `.omo/evidence/<YYYYMMDD>-<task-slug>/`
or `evidence/<YYYYMMDD>-<task-slug>/`.

| Artifact | Contents | When required |
|---|---|---|
| `test-results.txt` | Fast-loop slice output or full project test output | Every code change |
| `invariant-breaker-results.txt` | Concurrency race, tenant spoofing, double-capture or replay adversarial test logs | Tiers 0–1 |
| `blast-radius.yaml` | Pre-flight knowledge-graph dump | Multi-layer changes |
| `summary.md` | What was tested and observed, why it suffices, what was omitted | Always |

No evidence file means the verification did not happen (`INV-VERIFY-002`). Redact secret-bearing logs. Evidence for
Tiers 3–4 is optional but encouraged for complex behavioural changes; OmO QA skills write to `.omo/evidence/` natively.

## Hashline Edit Support

With OmO `hashline_edit`, every read tags lines with content hashes (`LINE#HASH|`, xxhash32) and edits are rejected
when the file shifted underneath (concurrent edits, rebases, post-compaction staleness) instead of overwriting the wrong
lines. It matters most for large C# files and concurrent sessions. Other harnesses use their native edit tools; twin
rules, intents and verification policy apply identically.

## Dual-Documentation Parity

`docs/internal/` is the engineering reference; `docs/public/` holds adopter, operator and integrator guides (synced
with GitBook). A change to configuration (`.env.example`, configuration extensions), deployment topology, a public API
contract or an administrative runbook updates the technical anchor in `docs/internal/` and the public projection in
`docs/public/` in the same pull request (`INV-DOC-001`); resolve the twin through the parity matrix in
[`docs/internal/DOCUMENTATION_ARCHITECTURE.md`](../docs/internal/DOCUMENTATION_ARCHITECTURE.md).

## Measurement

Cold-start benchmarks record first-turn input tokens, maximum live context, cumulative input and cache-read tokens,
tool-result bytes, duplicate bytes by content hash, full-file reads and scout result size. A scenario that exceeds its
context budget is not a pass, even when correct. Governance drift is measured by the census
([`DRIFT_TREND.md`](../docs/internal/DRIFT_TREND.md)) and the `surface-audit` skill.
