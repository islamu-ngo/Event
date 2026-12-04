# Contribution Contract

The **Contribution Contract** is the machine-readable routing layer for AI-assisted and human contribution. It
answers, before any code is written, what kind of change is being made, which invariants govern it, what may be
touched, and what must pass. Every source anchor it names is committed, so the same contract works in a fresh clone
or an isolated worktree.

| # | Question | Source of truth |
|---|---|---|
| 1 | What kind of change is this? | `intents.yaml` → matched `id` |
| 2 | Which invariants are authoritative? | `invariants.json` (rendered to [`docs/internal/INVARIANTS.md`](../../docs/internal/INVARIANTS.md)) |
| 3 | Which files must be read first? | `intents.yaml` → `must_read_docs` + `load_skills` |
| 4 | Which files may be changed? | `intents.yaml` → `paths_in_scope` (allow-list) |
| 5 | Which tests must run at minimum? | `intents.yaml` → `minimum_tests` |
| 6 | Which docs must be updated? | `intents.yaml` → `docs_to_update` |
| 7 | Which PR checklist applies? | `intents.yaml` → `pr_checklist` |
| 8 | What is forbidden without explicit approval? | `intents.yaml` → `forbidden_without_approval` + the prohibitions in root `AGENTS.md` |

## Files

| File | Purpose |
|---|---|
| `invariants.json` | The invariant registry: every normative rule as a stable `INV-*` id with statement, polarity, surface class, owner, status and gate. Validated against [`schemas/invariants.schema.json`](../../schemas/invariants.schema.json). |
| `intents.yaml` | The intent catalogue. Each entry is a machine-readable contract for one category of change. |
| `schema.json` | JSON Schema for `intents.yaml`. |
| `README.md` | This file. |

## The invariant registry

An invariant is a property the repository must keep. Its entry answers *what must never happen* (`statement`,
`polarity`), *where it applies* (`surface_class`, `area`), *who owns it* (`owner`) and *what fails when it is
broken* (`status` and `gate`).

| Status | Meaning | Required fields |
|---|---|---|
| `enforced` | A gate fails when the invariant is broken | `gate` |
| `ratcheted` | Existing violations are frozen in a shrink-only allowlist; new ones fail | `gate`, `allowlist` |
| `planned` | No gate yet; the entry names who delivers it | `target` (`by`, `description`) |
| `exception` | A recorded, reviewed decision not to gate | `target`, `deferral` |

Gate kinds are `architecture_test` (`Type/Method` in `Event.Architecture.Tests`), `ci_step` and `lint` (an id in
[`eng/enforcement/ci-gates.json`](../../eng/enforcement/ci-gates.json), which must run in the required workflow),
`analyzer` (a diagnostic id reachable under [`eng/enforcement/policy.json`](../../eng/enforcement/policy.json)) and
`external_test` (a test in another TUnit project plus the CI gate that runs it).

Rules for editing:

- Cite ids (`INV-WIRE-001`), never positional rule numbers. Ids are permanent; a retired invariant keeps its id out
  of circulation.
- Keep entries in ordinal id order. Never edit `docs/internal/INVARIANTS.md` by hand; edit the registry and
  regenerate the view.
- Mark an entry `enforced` only after reading the gate and confirming it fails when the invariant is broken.

```bash
dotnet run eng/tools/render-governance.cs   # regenerate INVARIANTS.md, DEBT_REGISTER.md and DRIFT_TREND.md
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release \
  -- --treenode-filter "/*/*/*/*[Category=Governance]"   # what CI runs
```

`InvariantRegistryTests` validates the registry's structure and cross-file references and proves by reflection that
every `architecture_test` reference resolves to a real test; `GovernanceViewsTests` fails when a generated view
differs from its rendering. The decision record is
[`ADR-invariant-registry.md`](../../docs/internal/adr/ADR-invariant-registry.md).

## How to use this contract

1. **Classify.** Resolve only the matching intent from `intents.yaml`; the full catalogue is an index, not task
   context. With `routing`, the primary intent controls only the conflicts named in `conflict_overrides`; every
   secondary obligation stays additive. With no match, ask one material clarification or follow `AGENTS.md`.
2. **Load once.** Retrieve only the needed headings from `must_read_docs`, the matching skill routers and the rules
   matching the changed paths. Reuse the ledger from [Context Engineering](../CONTEXT_ENGINEERING.md).
3. **Edit** only files matching `paths_in_scope`.
4. **Verify.** Run every `verification_commands` entry and every `minimum_tests` project, satisfy `pr_checklist`
   and update every `docs_to_update` entry in the same pull request.
5. **Escalate.** If anything in `forbidden_without_approval` is required, stop and ask.

## Governance checks and tools

- **Checks are architecture tests.** Registry, context surface, intents, enforcement parity, temporaries and
  generated-view freshness live in the `Governance` category of `Event.Architecture.Tests`, which the required
  `Build & Test` workflow runs in its `Governance Gates` step.
- **The debt census is a CLI** in `eng/tools/Explore.AssuranceAudit` because it reads allowlists at the merge base
  through git and rewrites them: `dotnet run --project eng/tools/Explore.AssuranceAudit -- . --census check
  eng/enforcement/census-baseline.json` (CI) and `-- . --census update` after fixing debt. Exit `0` clean, `1`
  findings, `2` input error; findings go to stderr as `code: subject: message`.
- **Generated views have one generator:** `dotnet run eng/tools/render-governance.cs`, which writes the same
  rendering the tests compare against.

## Adding an intent or a schema field

1. Add the entry to `intents.yaml` (or the property to `schema.json`, backfilling every intent in the same change).
2. Run the `Governance` category of `Event.Architecture.Tests`.
3. Exercise a new intent with one scenario in `.agents/benchmarks/cold-start-tasks.yaml`.

## What this contract does not do

| Out of scope | Where to look instead |
|---|---|
| Describe the architecture | `docs/internal/ARCHITECTURE.md`, `docs/internal/GOVERNANCE.md` |
| Explain how to implement a pattern | `.agents/skills/*/SKILL.md` |
| Record known deviations | `docs/internal/DEBT_REGISTER.md` (generated) |
