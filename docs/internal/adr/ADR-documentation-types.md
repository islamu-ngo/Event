# Governance documentation types, budgets and generated views

> **Audience:** Contributors | Maintainers | AI agents
> **Status:** Accepted
> **Owner:** maintainers
> **Last Verified:** 2026-12-04
> **Source Anchors:** `eng/enforcement/context-surface.json`, `eng/tools/Explore.AssuranceAudit/Governance/ContextValidator.cs`, `tests/Event.Architecture.Tests/ContextSurfaceTests.cs`, `.github/workflows/_build-test.yml`, `.github/workflows/agent-context.yml`

## Context

Governance documents had no type, owner or size budget, and nothing distinguished a required behaviour from a
description of current behaviour. That ambiguity is how three defects (weak ETags, silently dropped filters, `bool`
deletes) became numbered "critical rules" in the Quick Reference, and how the always-on context grew to roughly 900
lines before an agent read any code.

## Decision

1. **Document types.** Every governed document declares `doc_type` and `owner` in YAML frontmatter:

   | Type | Holds | Example |
   |---|---|---|
   | `invariant` | What must never happen, each item citing an `INV-*` id | `AGENTS.md`, `INVARIANTS.md` |
   | `procedure` | How to do something; may reference invariants | `.agents/CONTEXT_ENGINEERING.md`, path rules |
   | `reference` | Lookup tables and indexes; no rules of their own | `OPERATIONS_REFERENCE.md`, `QUICK_REFERENCE.md` |
   | `debt` | Known deviations and their owners | `DEBT_REGISTER.md`, `DRIFT_TREND.md` |
   | `decision` | Accepted decisions with rationale | ADRs |

2. **Budgets.** `eng/enforcement/context-surface.json` sets per-file line budgets for hand-authored governed
   documents (`AGENTS.md` 150, `.agents/CONTEXT_ENGINEERING.md` 250, `QUICK_REFERENCE.md` 60, each path rule 80).
   Exceeding a budget means deleting or demoting content to a skill or reference, never raising the budget silently.
3. **Generated views are never hand-edited.** `INVARIANTS.md`, `DEBT_REGISTER.md` and `DRIFT_TREND.md` are rendered
   from machine sources with `generated: true` and `source_of_truth` frontmatter by
   `dotnet run eng/tools/render-governance.cs`; `GovernanceViewsTests` renders the same views in memory and fails
   when a committed file differs.
4. **Truthful rule documents.** In `invariant` and `procedure` documents, the phrases `currently uses`,
   `currently use`, `silently ignored` and `for now` fail validation: they describe present behaviour, which belongs
   in the debt register. In `invariant` documents, a normative list item (`never`, `must`, `forbidden`, `do not`)
   without an `INV-*` id fails as a prose-only rule. A document entry may name `guidance_sections`: headings whose
   section (down to the next heading of the same or a higher level) holds communication or tooling procedure rather
   than invariants, so their list items are exempt from the prose-only check and from nothing else. `AGENTS.md`
   declares "Readable Technical Communication" this way. Unknown `INV-*` ids fail everywhere in the surface.
5. **Truthful authority pointers.** A governed line that names a retired authority (the Quick Reference) together
   with an authority marker such as "invariant reference" fails and names the replacement (`INVARIANTS.md`).
6. **Where it runs.** `ContextSurfaceTests` (the `Governance` category of `Event.Architecture.Tests`) runs in the
   required `Build & Test` workflow and, as duplicate feedback, in the path-filtered `agent-context.yml` workflow,
   which is never the only place a gate runs.

## Rationale for the banned phrases

The phrases are the linguistic signature of descriptive drift: a sentence that reports what the code does today,
placed where a reader expects a requirement. A lint on four phrases is deliberately narrow; it catches the observed
failure without flagging ordinary prose, and it routes the author to the debt register instead of silently allowing
the sentence.

## Consequences

- The Quick Reference is an index of at most 60 lines; its former rules are invariants, operations entries or
  tombstones in the debt register.
- Adding a governed document means declaring it in `context-surface.json` with a type, owner and budget.
- Rule-twin generation and rule frontmatter (`gates`, `invariant_ids`) extend the same surface.

## Related

- [Invariant registry](ADR-invariant-registry.md)
- [Enforcement parity](ADR-enforcement-parity.md)
