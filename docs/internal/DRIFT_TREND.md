---
doc_type: debt
owner: maintainers
source_of_truth: eng/enforcement/census/history
generated: true
---

<!-- GENERATED FILE. Do not edit. Source: eng/enforcement/census/history. Regenerate: dotnet run --project eng/agent-workflow/src/ISLAMU.AgentWorkflow -- render-drift-trend -->

# Drift Trend

How ratcheted debt moves over time. Each row comes from a dated snapshot that `census --update` records
whenever an allowlist shrinks; the delta compares with the previous snapshot of the same invariant.

| Date | Invariant | Files | Occurrences | Delta |
|---|---|---|---|---|
| 2026-12-04 | `INV-FAILURE-001` | 54 | 100 | baseline |
| 2026-12-04 | `INV-LIMIT-001` | 39 | 47 | baseline |
| 2026-12-04 | `INV-QUERY-001` | 0 | 0 | baseline |
| 2026-12-04 | `INV-READ-001` | 154 | 401 | baseline |
| 2026-12-04 | `INV-READ-002` | 663 | 1157 | baseline |
| 2026-12-04 | `INV-ROUTE-001` | 61 | 61 | baseline |
| 2026-12-04 | `INV-WIRE-001` | 116 | 402 | baseline |
