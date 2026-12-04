---
name: surface-audit
description: "Load for a recurring drift audit: run the debt census, compare it with the baseline and history, classify new, worsening, improving and stale findings, and propose invariants, gates, exemplars and ratchets as a Decision Brief. Do not use to fix product code or to author a single gate (use invariant-authoring)."
type: workflow
enforcement: suggest
priority: medium
---

# Surface Audit

Turns the one-off "commissioned audit" that produced the API and readability programmes into a repeatable,
measured procedure. The audit observes and proposes; it never mutates product code (`INV-GOV-002`, `INV-GOV-005`).

## Rules

- Measure, do not grep: counts come from `Explore.AssuranceAudit --census`, which uses Roslyn syntax and stable
  fingerprints. A text search overcounts (it reported 109 `FailureCode` files where the census finds 54).
- Classify every finding as exactly one of: **new** (no allowlist entry; a ratchet should already be failing),
  **worsening** (a family's total grew between history snapshots), **improving** (shrank; confirm the allowlist and
  views were updated), **stale gate** (an invariant marked `enforced` whose gate no longer fails for the property),
  or **ungoverned** (a recurring shape with no invariant at all).
- Every proposal names all four parts: the invariant (id, statement, polarity, owner), the gate (test class or CI
  gate id plus its negative fixture), the exemplar to copy, and the ratchet if debt exists today.
- Report as a self-contained Decision Brief (`implement-tasks` § Reporting); never cite bare phase ids.
- Write the report to `dev/report/surface-audit-<yyyy-MM-dd>.md` (local working evidence, gitignored).

## Workflow

1. Run the census and the governance suite; keep raw output outside the conversation.
2. Diff the census JSON against `eng/enforcement/census-baseline.json` and the latest
   `eng/enforcement/census/history/*.json` snapshot.
3. Walk `docs/internal/INVARIANTS.md`: for each `planned` entry, check whether its target has landed; for each
   `enforced` entry touched since the last audit, confirm the gate still has a negative fixture.
4. Classify findings, then draft proposals (invariant, gate, exemplar, ratchet) ordered by blast radius:
   `wire` and `seam` before `build`, `local`, `docs`.
5. Emit the report and the Decision Brief. Hand approved proposals to `invariant-authoring`.

## Resources

- [Census procedure](resources/census.md) — load when running or interpreting the census and its history.

## Verification

```bash
dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census json > "$TMPDIR/census.json"
dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census check eng/enforcement/census-baseline.json
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release \
  -- --treenode-filter "/*/*/*/*[Category=Governance]"
```

The report names at least one concrete drift finding (or states that none exists, with the census totals as
evidence) and one proposed or confirmed gate.
