# Enforcement parity: governance gates run in the required workflow

> **Audience:** Contributors | Maintainers | AI agents
> **Status:** Accepted
> **Owner:** platform-build
> **Last Verified:** 2026-12-04
> **Source Anchors:** `eng/enforcement/policy.json`, `eng/enforcement/analyzer-exemptions.json`, `eng/enforcement/ci-gates.json`, `.github/workflows/_build-test.yml`, `tests/Event.Architecture.Tests/EnforcementParityTests.cs`, `Directory.Build.props`, `.editorconfig`

## Context

The repository configured analyzers in `Directory.Build.props` and `.editorconfig`,
but every primary CI build passed `-p:RunAnalyzers=false -p:RunAnalyzersDuringBuild=false`.
Local builds ran every analyzer while the merge gate ran none. Five
`dotnet_diagnostic.*` rules declared `severity = error` (`CA1001`, `RMG012`,
`RMG020`, `RMG037`, `RMG038`), yet CI could not report any of them.

That gap is one instance of a broader failure: the governance system described
behavior instead of requiring it. The failure modes this decision closes are:

| Failure mode | What it looks like | Consequence |
|---|---|---|
| Prose-only rule | A document states a rule; nothing fails when it is broken | Agents and humans treat the rule as advisory |
| Orphan gate | A guard exists (the former `ISLAMU.AgentWorkflow` tool was one) but no workflow invokes it | False assurance: the gate looks rigorous and never runs |
| Optional-workflow bypass | The only copy of a gate lives in a workflow that branch protection does not require | A pull request can merge while that gate fails |
| Conditional skip | A gate step is guarded by a lane input that some change classes leave `false` | GitHub reports a skipped step or job as success, so the gate passes vacuously |
| Silent failure | A gate step sets `continue-on-error: true` | The gate can never block a merge |
| Self-authorizing baseline | A change adds a violation and raises its allowance in the same commit | The ratchet becomes a formality |

## Decision

1. **The required workflow is the authority.** Every governance gate is declared
   in `eng/enforcement/ci-gates.json` and must be invoked by a step of
   `.github/workflows/_build-test.yml`, which `test.yml` calls as the required
   `Build & Test` check. A dedicated fast-feedback workflow may duplicate a gate
   but may never be its only home.
2. **Gate steps are unconditional within the build.** A gate step may be guarded
   only by a condition listed in `policy.json` `allowed_gate_conditions`
   (today `${{ inputs.run-fast-tests }}`, which the native selector sets for every
   change except public Markdown). It never sets `continue-on-error`.
3. **Analyzer families are named by their real MSBuild behavior.**
   - `package`: analyzers shipped in NuGet packages (`Riok.Mapperly`,
     `SonarAnalyzer.CSharp`). `EnableNETAnalyzers=false` does not disable them;
     only `RunAnalyzers=false` or `RunAnalyzersDuringBuild=false` does.
   - `sdk`: the built-in `CA*` analyzers under `AnalysisMode=Recommended`, which
     additionally require `EnableNETAnalyzers=true`.
   - `compiler`: `CS*` diagnostics, always reported by a build.
4. **Every code-building job is covered or exempted.** For each job that builds
   code, the effective MSBuild properties of its build commands (repository
   defaults from `Directory.Build.props`, then command-line `-p:` overrides) must
   enable every family the job requires, or an exemption in
   `analyzer-exemptions.json` must name the job, step, families, owner, reason,
   compensating coverage and an expiry date.
5. **Error rules must be reachable.** Every `.editorconfig`
   `dotnet_diagnostic.<id>.severity = error` entry must belong to a family that at
   least one required-workflow build executes. `dotnet_naming_rule.*` entries are
   a separate class: they need `EnforceCodeStyleInBuild=true` or a declared,
   expiring non-enforcing entry in `policy.json` that names its compensating gate.
6. **Checks are tests; only the census is a CLI.** Every governance check is an
   `Event.Architecture.Tests` test in the `Governance` category. The debt census runs as
   `Explore.AssuranceAudit -- <root> --census check` because it reads allowlists at the merge base
   through git; it exits `0` clean, `1` with findings and `2` on input errors, writes findings to
   stderr and never prompts.

The parity test reads the committed workflow, the policy, the exemptions and the
gate inventory. It does not run CI; it proves the configuration that CI will run.

## Exemption and expiry rules

- An exemption exists only for a measured, written reason (for example an
  integration job that rebuilds the same commit already analyzed by
  `build-and-test`). Speed alone is not sufficient: the cost must be measured and
  the compensating coverage named.
- `expires_on` is mandatory. An expired exemption fails the gate even if the
  workflow did not change, forcing a renewed decision instead of silent
  permanence.
- A new exemption is a reviewed diff with an owner. It never replaces a
  `#pragma`, `[SuppressMessage]`, or `NoWarn` change; those remain forbidden as a
  way to force a build through.

## Measured cost trade-off

Disabling analysis globally saves build time but converts every analyzer rule into
prose. The adopted mitigation converts the existing fast-lane solution build
instead of adding duplicate whole-solution builds, so the marginal cost is the
analyzer execution itself. If the `sdk` family exceeds the 10-minute budget on the
CI runner, `policy.json` `sdk_fallback` permits a changed-project subset plus a
declared nightly full run; it never permits dropping the family silently.

## Rejected alternatives

| Alternative | Why rejected |
|---|---|
| Status quo (analyzers off in CI, on locally) | Local and merge-gate behavior diverge; error rules are unreachable at the gate |
| A single global `RunAnalyzers=true` with no policy or test | Nothing prevents a later speed optimization from re-adding the disable flag |
| A dedicated analyzer-only workflow | Branch protection may not require it; it recreates the optional-workflow bypass |
| Inline suppressions to keep CI green | Moves debt into source where no owner or expiry exists |

## Consequences

- A contributor who adds `-p:RunAnalyzers=false` to a required build, moves a gate
  into an optional workflow, guards a gate with a narrower lane input, or sets
  `continue-on-error` gets a named architecture-test failure.
- Exemptions are visible, owned and temporary.
- Branch protection itself is external configuration that the checkout cannot
  read. Listing `Build & Test` as a required check is a maintainer obligation
  recorded in the programme context.

## Related

- [Progressive testing and quarantine](ADR-028-progressive-testing-and-quarantine.md)
