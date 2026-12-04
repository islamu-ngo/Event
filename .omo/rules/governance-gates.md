---
name: governance-gates
description: Apply when editing agent governance, internal documentation, build or CI configuration, package management, Dockerfiles, or lockfiles.
paths:
  - "AGENTS.md"
  - ".agents/**"
  - "docs/internal/**"
  - "eng/enforcement/**"
  - "eng/tools/Explore.AssuranceAudit/**"
  - "Directory.Build.props"
  - "Directory.Packages.props"
  - ".editorconfig"
  - ".github/workflows/**"
  - "**/Dockerfile"
  - "**/packages.lock.json"
related_skills: [skill-authoring, conventional-commit, implementation-plan]
related_docs: [docs/internal/INVARIANTS.md, docs/internal/adr/ADR-enforcement-parity.md, docs/internal/adr/ADR-invariant-registry.md, docs/internal/adr/ADR-documentation-types.md]
minimum_tests: [Event.Architecture.Tests]
related_intents: [change-governance-document, ci-cd-change, create-agent-context-skill]
doc_type: procedure
owner: maintainers
last_verified: 2026-12-04
gates: [EnforcementParityTests, InvariantRegistryTests, ContextSurfaceTests, GovernanceViewsTests, TemporariesGovernanceTests, census-check]
invariant_ids: [INV-BUILD-001, INV-BUILD-003, INV-DOC-001, INV-GOV-002, INV-GOV-003, INV-GOV-004, INV-GOV-005, INV-GOV-006, INV-GOV-007, INV-STYLE-001, INV-TOOL-001]
---

<!-- GENERATED from .agents/rules/governance-gates.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Governance Gate Rules

The governance system is held to the same standard it enforces: a rule that matters must fail something in the
workflow that gates a merge.

## Applies To
- Agent contracts, rules, skills, internal docs, enforcement manifests, build and CI configuration, Dockerfiles and lockfiles.

## Rules (Correct / Wrong)

| # | Rule | Correct | Wrong |
|---|---|---|---|
| 1 | Never add a normative rule without an id, owner and gate (`INV-GOV-002`) | Registry entry first, then cite the id | A new "must" sentence in prose |
| 2 | Never place a gate outside the required workflow or behind `continue-on-error` (`INV-GOV-003`, `INV-BUILD-003`) | A step in `_build-test.yml` declared in `ci-gates.json` | A check only in `agent-context.yml`; a lane-narrowed `if:` |
| 3 | Never add a temporary without owner, removal condition and expiry (`INV-GOV-004`) | An entry in `eng/enforcement/temporaries.json` | A "temporary" adapter with a TODO comment |
| 4 | Never add a gate without a negative fixture (`INV-GOV-002`) | A test that mutates the input and asserts the specific failure | A gate proven only by its passing case |
| 5 | Never raise an allowlist in the change that adds the violation (`INV-GOV-005`) | Fix the violation; land an `approved_exception` as its own reviewed change | Editing the allowlist count next to the new code |
| 6 | Never describe current debt as a rule, or hand-edit a generated view (`INV-GOV-006`) | Record the deviation in the debt register; run `dotnet run eng/tools/render-governance.cs` | A rule that reports what the code does today; editing `INVARIANTS.md` |
| 7 | Never duplicate an authority or suppress a diagnostic (`INV-BUILD-001`, `INV-GOV-007`) | Point at the one source; fix the warning | A second rule list; `#pragma warning disable`; a compatibility shim |

Tooling stays native: C# or Bash in `eng/`, never ad-hoc Python or JavaScript (`INV-TOOL-001`); no `ABOUTME:` headers in
source (`INV-STYLE-001`); public and internal docs change together (`INV-DOC-001`).

## Must Read
- [INVARIANTS.md](../../docs/internal/INVARIANTS.md) and the enforcement, registry and documentation-type ADRs.

## Verification
- `dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release -- --treenode-filter "/*/*/*/*[Category=Governance]"`
- `dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census check eng/enforcement/census-baseline.json` when allowlists or census code change.

## Related
- Rules: `tests.md`, `work-criticality-matrix.md`, `plane-tracking.md`
