---
name: invariant-authoring
description: "Load when turning a rule into an enforced invariant: write the failing negative fixture, the gate, the registry entry, the regenerated view, the exemplar and the ratchet, then delete the prose it replaces. Do not use for auditing drift across the repository (use surface-audit)."
type: workflow
enforcement: suggest
priority: high
---

# Invariant Authoring

A rule that matters must fail something in the required workflow (`INV-GOV-002`, `INV-GOV-003`). This is the
Red-first path from a sentence to an executable invariant.

## Rules

- Write the negative fixture first and watch it fail for the stated property. A gate proven only by its passing case
  is not a gate.
- Prefer compiled or manifest evidence (reflection, endpoint metadata, workflow YAML, JSON manifests) over source text.
  Source-shape counting belongs in the census, not in an assertion.
- Mark the registry entry `enforced` only after the gate resolves and runs unconditionally in the required workflow.
  Existing violations become a ratchet (`ratcheted` + allowlist), never a silently skipped gate.
- One id per property. Never reuse a retired id; never renumber.

## Workflow

1. **Negative fixture.** In `tests/Event.Architecture.Tests`, add a test that mutates the real input in memory (or a
   `GovernanceTestRepository` fixture) and asserts the specific violation message.
2. **Gate.** Implement the check as a pure validator over the committed input, in the `Governance` category, or as a
   CI step declared in `eng/enforcement/ci-gates.json`.
3. **Registry.** Add or update the entry in `.agents/contract/invariants.json` (id, statement, polarity, surface
   class, area, owner, status, gate, sources); keep ordinal id order.
4. **Generated view.** `dotnet run eng/tools/render-governance.cs`.
5. **Exemplar.** Link the correct shape from `docs/internal/exemplars/` and from the governing path rule.
6. **Ratchet.** If the repository already violates the invariant, add a census counter in
   `eng/tools/Explore.AssuranceAudit/Governance/Census.cs`, bootstrap its allowlist with `--census update`, and mark
   the entry `ratcheted`.
7. **Delete replaced prose.** Remove the sentence the invariant replaces from docs, rules and skills; cite the id.

## Verification

```bash
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release \
  -- --treenode-filter "/*/*/*/*[Category=Governance]"
dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census check eng/enforcement/census-baseline.json
```

`InvariantRegistryTests` must stay green (the gate resolves), and the new negative fixture must fail when the gate's
logic is reverted.
