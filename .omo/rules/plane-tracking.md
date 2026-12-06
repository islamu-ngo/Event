---
name: plane-tracking
description: Apply when editing Plane project-management standards, Plane skills, or the GitHub issue/PR templates that feed Plane traceability.
paths:
  - "docs/internal/project-management/**/*.md"
  - ".agents/skills/plane-compose/**/*.md"
  - ".agents/skills/plane-mcp/**/*.md"
  - ".github/PULL_REQUEST_TEMPLATE.md"
  - ".github/ISSUE_TEMPLATE/*"
related_skills: [plane-compose, plane-mcp]
related_docs: [docs/internal/project-management/work-item-taxonomy-and-granularity-report.md, docs/internal/adr/ADR-plane-project-management-standardization.md, docs/internal/AGENTIC_CONTEXT_ENGINEERING.md, docs/internal/INVARIANTS.md]
minimum_tests: [Event.Architecture.Tests]
related_intents: [change-governance-document, create-agent-context-skill]
doc_type: procedure
owner: maintainers
last_verified: 2026-12-05
gates: [review]
invariant_ids: [INV-DOC-002, INV-TRACK-001, INV-TRACK-002]
---

<!-- GENERATED from .agents/rules/plane-tracking.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Plane Tracking And Work-Item Taxonomy

> **Applies to:** the Plane taxonomy standard, the `plane-compose` and `plane-mcp` skills, and GitHub issue/PR templates.
> **Authority:** [Plane project management ADR](../../docs/internal/adr/ADR-plane-project-management-standardization.md), [work-item taxonomy standard](../../docs/internal/project-management/work-item-taxonomy-and-granularity-report.md), and `INV-TRACK-001` / `INV-TRACK-002` in [`INVARIANTS.md`](../../docs/internal/INVARIANTS.md).

## Rules (Correct / Wrong)

| # | Rule | Correct | Wrong |
|---|---|---|---|
| 1 | Project boundary | One Plane project `EVENT`; surfaces and product areas are Labels, committed programs are Epics | Workspace-level Event config or per-surface Plane projects |
| 2 | Release scope | Version Modules `v0.1.0` / `v1.0.0` | Calling modules "Cycles" or adding Event cycles for releases |
| 3 | Item size | One completable vertical deliverable or one provider | Perpetual areas, `Stripe/PayPal` blobs, or eight horizontal layer tickets |
| 4 | Hierarchy | `Epic` (no parent) → Work Item (parent optional; standalone is normal) → optional Sub-item (no children) | Epic with a parent, Sub-item with children, or forcing an item under the nearest Epic |
| 5 | Definition of Done | Feature tests, migrations, and docs stay in acceptance criteria | "Write tests for X" or "Document X" tickets |
| 6 | Priority vs urgency | `priority` = functional criticality; urgency = Module + `due_date` | `urgent` meaning "soonest" |
| 7 | Tooling split | `plane-compose` for YAML and ID minting; Plane MCP for modules, comments, deletes | MCP-created item with hand-written YAML `id:`, or a custom REST client in `eng/` |
| 8 | Committed paths | Committed docs cite gitignored `event/` paths in backticks only | Linking `event/` files, or `file://` workstation URIs |
| 9 | Community intake | Issue templates gather evidence; maintainers promote via Plane Intake | Asking reporters to mint `EVENT-XXX` or split work by layer |
| 10 | Plan tracking size | One item per separately merged PR: single-PR plan = 1 Work Item; 2–5 PRs = 1 parent + 1 Sub-item per PR ([plan-tracking](../../.agents/skills/plane-compose/resources/plan-tracking.md)) | An item per phase, test, review, or commit; several merged PRs under one card; more than 6 new items without approval; fragmenting one programme into several plans to meet the budget |
| 11 | Ownership | Touch only the items a plan creates or binds | Opportunistic backlog clean-up, re-labelling, or stripping maintainers' assignments |
| 12 | Sync cost | Task loop: `plane validate --offline`, `plane push --work-only --dry-run`, conflict-checked push; retire task files by folding | `plane pull` or project-wide `plane diff` inside a task (each scans every item, about `items ÷ 50` minutes or more) |
| 13 | Programme retirement | Item `Done` after merge plus acceptance reconciliation; parent `Done` after every Sub-item and retained obligation; fold `active-<task>.yaml` only after the final programme reconciliation ([multi-PR workflow ADR](../../docs/internal/adr/ADR-multi-pr-agentic-workflow.md)) | `Done` on approval or merge alone; folding the active file or retiring the triad after an intermediate merge; mapping worktree cleanup or phases to Plane states |
| 14 | Epics (`INV-TRACK-002`) | Created when a program is committed: one outcome, a `Done when`, about 3–12 children, at most one quarter, closes when done; few open at once ([Epic quality bar](../../.agents/skills/plane-compose/resources/work-item-authoring.md#epic-quality-bar)) | Area Epics with `A, B & C` titles, Epics as idea folders, parenting items under legacy area Epics, Epics that never close |
| 15 | Types | New items use `Feature`, `Bug`, `Security` or `Chore` (`Epic` per rule 14); kind labels `Refactor`, `Testing`, `Docs`, `CI/CD`, `Config` | New items typed `Refactor`, `Test`, `Docs`, `CI/CD` or `Config` (retired types) |

## Must-Reads for This Path

- [Work-item taxonomy standard](../../docs/internal/project-management/work-item-taxonomy-and-granularity-report.md)
- [Plane project management ADR](../../docs/internal/adr/ADR-plane-project-management-standardization.md)
- [Multi-PR agentic workflow ADR](../../docs/internal/adr/ADR-multi-pr-agentic-workflow.md)
- [`plane-compose` skill](../../.agents/skills/plane-compose/SKILL.md) and [`plane-mcp` skill](../../.agents/skills/plane-mcp/SKILL.md)

## Anti-Patterns (Forbidden on These Paths)

- Growing `.agents/skills/plane-compose/SKILL.md` past its current byte size; route detail to `resources/`.
- Copying live security backlog content, member emails, or tokens from `event/` into committed files.
- Documenting legacy `plane_*` MCP tool names; the live server uses resource-action tools (`workitem`, `module`, …).

## Verification

- `git diff --check -- docs/internal/project-management/ .agents/skills/plane-compose/ .agents/skills/plane-mcp/ .github/`
- `rg -n "file:///" docs/internal/project-management/ .agents/skills/plane-*/` returns no hits.
- `wc -c .agents/skills/plane-compose/SKILL.md` does not exceed its previous size.

## Related

- [`.agents/rules/README.md`](../../.agents/rules/README.md)
- [Agentic Context Engineering — taxonomy policy](../../docs/internal/AGENTIC_CONTEXT_ENGINEERING.md#single-project-event-taxonomy-granularity--importance-policy)
