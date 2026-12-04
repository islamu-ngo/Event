---
name: gate-parity
description: "Load when adding, moving or reviewing a CI gate or governance check, to prove which required-workflow job, command and test fails and that it cannot be skipped, tolerated or bypassed through an optional workflow. Do not use for authoring the invariant itself (use invariant-authoring)."
type: guardrail
enforcement: block
priority: high
---

# Gate Parity

A gate that exists but does not run is worse than none: it creates false assurance (`INV-GOV-003`,
`INV-BUILD-003`). Answer four questions with evidence before claiming a gate.

## Rules

1. **Which job and step?** The gate is a step of a job in the required workflow `.github/workflows/_build-test.yml`
   (called by `test.yml` as the `Build & Test` check), declared in
   [`eng/enforcement/ci-gates.json`](../../../eng/enforcement/ci-gates.json) with `required: true`.
2. **Which command?** The step's `run` contains the declared `command` verbatim.
3. **Can it be skipped?** The step's `if:` is absent or listed in `policy.json` `allowed_gate_conditions`; the job has
   no `if:`. GitHub reports a skipped step or job as success, so a narrower lane condition is a bypass.
4. **Can it be tolerated?** No `continue-on-error` on the step or job.
5. **Is it only in fast feedback?** `agent-context.yml` may duplicate a gate; every governance command there must
   match a required gate, or `EnforcementParityTests` fails.
6. **Prove the drill.** Name the negative fixture that fails the gate, and the parity drill that fails when the step
   is removed, narrowed or tolerated.

Analyzer gates add one question: which analyzer families does the build execute (`package`, `sdk`), and is every
`.editorconfig` error rule reachable? An exemption needs an owner, reason, compensating coverage and expiry in
`eng/enforcement/analyzer-exemptions.json`.

## Verification

```bash
dotnet test --project tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj --configuration Release \
  -- --treenode-filter "/*/*/EnforcementParityTests/*"
```

Report the job, step, command, test and drill by name. Branch protection itself is external configuration: state
whether `Build & Test` is a required check as verified, or as an open maintainer obligation.
