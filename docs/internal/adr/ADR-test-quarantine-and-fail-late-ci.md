# Test quarantine and fail-late CI

> **Audience:** Contributors | Maintainers | AI agents
> **Status:** Accepted; amends [ADR-028](ADR-028-progressive-testing-and-quarantine.md) § 2
> **Owner:** platform-build
> **Last Verified:** 2026-12-07
> **Source Anchors:** `.github/workflows/_build-test.yml`, `eng/enforcement/temporaries.json`, `eng/enforcement/policy.json`, `eng/release/src/ISLAMU.ReleaseEngineering/RequiredCheckDecision.cs`, `tests/Event.Architecture.Tests/EnforcementParityTests.cs`, `tests/Event.Architecture.Tests/TemporariesGovernanceTests.cs`, `eng/tools/Explore.AssuranceAudit/Governance/Census.cs`

## Context

The required check `run-tests / Build & Test` used to report less than it seemed to:

- **Fail-fast hid lanes.** The fast job ran its test lanes one after another, and a failure in an early lane
  skipped every later one. The integration and provider jobs depended on the whole fast job, so they were skipped
  too. GitHub reports a skipped job as *Success*, even a skipped required check. For about seven weeks nobody
  could see which lanes were red or how many tests failed.
- **Lanes could shrink silently.** Most lanes declared no minimum test count, so a filter or discovery change
  could make a lane run a handful of tests and stay green.
- **"Quarantine" had no mechanism.** ADR-028's Yak-Shaving rule told agents to "quarantine" an unrelated
  pre-existing failure, but nothing defined what that did to the test. In practice the failure was narrowed out of
  a local filter, logged in a plan file, and kept failing in CI, or a `[Skip]` was added and tracked in one of two
  hand-maintained ledgers (`TEST_RELIABILITY.md`, `API_CONTRACT_TEST_DEBT.md`). Both ledgers had drifted: they
  listed skips that no longer existed.

The repository already has one enforced ledger for owned, expiring debt: `eng/enforcement/temporaries.json`,
validated by `TemporariesGovernanceTests` and rendered into the Debt Register.

## Decision

### 1. Fail-late lanes and one always-running aggregate

1. **Every lane reports.** In every job, each step after its build (or restore) runs on
   `${{ !cancelled() && steps.<build|restore>.outcome == 'success' }}` plus its lane selector, so a red lane fails
   its job but never hides another result. The fast lanes are separate jobs beside the one analyzed build
   (amended 2026-12-09; they were one serial `fast-tests` job). `integration-tests` and
   `database-provider-matrix` depend only on the analyzed build succeeding
   (`needs.analyzed-build.outputs.build-ok`), not on the fast lanes passing.
2. **One aggregate owns the required check.** The `required-check` job (check name `Build & Test`, so the ruleset
   context is unchanged) runs `if: always()`, needs every gating test job and gate job and nothing else, and calls
   the release engine's `decide-required-check`. The check passes only when every lane job succeeded or was skipped
   because the caller disabled it. A failed, cancelled or unexpectedly skipped lane fails it. The decision is
   typed C# with unit tests (`RequiredCheckDecisionTests`), not inline shell.
3. **Every lane declares a floor.** Each `dotnet test` step passes `--minimum-expected-tests`. Microsoft.Testing.Platform
   exits with code 9 when fewer tests ran. A floor is the measured executed count, raised when tests are added
   and lowered only in the commit that deletes tests.
4. **Evidence per lane.** Each job writes one summary row per lane (outcome, executed count, floor, duration, TRX
   present) with `summarize-test-lanes`, read from the workflow's own commands and the lane's TRX file.

### 2. Quarantine is a registered, expiring temporary (amends ADR-028 § 2)

The Yak-Shaving rule still keeps work in scope: an unrelated failure that reproduces on a clean `develop` is not
repaired inside the feature change. "Quarantine" now means exactly this mechanism:

1. The failing test carries `[Category("Quarantine")]`, and `eng/enforcement/temporaries.json` holds a
   `quarantined_test` entry for its file (`id` `TMP-TEST-NNN`, `path`, `owner`, `reason`, `removal_condition`,
   `invariant: INV-TEST-004`, `expires_on`).
2. Every gating lane excludes the category (`[Category!=Quarantine]`, combined with an existing filter as
   `[(Category!=Runtime)&(Category!=Quarantine)]`).
3. The reporting-only job `quarantined-tests` runs `[Category=Quarantine]` in every project that has an entry, in
   that project's lane environment, and writes the ledger rows and the outcome to its summary. The aggregate does
   not need it, and it uses no `continue-on-error`, so a quarantined failure shows as a red, non-required check.
4. `TemporariesGovernanceTests` keeps code and ledger in step: a file with the category needs a live entry, an
   entry whose file lost the category fails, an expired entry fails even when nothing changed, and no entry may
   sit under a `TenantIsolation/`, `Authorization/`, `Security/` or `Privacy/` folder. Critical coverage is
   fixed or escalated, never quarantined.
5. `EnforcementParityTests` fails when a gating lane forgets the exclusion, when the aggregate needs the reporting
   job, or when the workflow has no reporting job.
6. Skips and retries are banned. The governance census counts `[Skip]` and `[Retry]` under `INV-TEST-004` with a
   baseline of zero.
7. The two hand ledgers and the API-contract skip-inventory script are deleted. Their lane-promotion checklist
   moves to [Testing § Promoting a lane to the required check](../TESTING.md#promoting-a-lane-to-the-required-check).

`INV-VERIFY-001` now reads: "Verification follows the three rings, and unrelated pre-existing test failures are
quarantined as registered, expiring temporaries that still run in a reported lane, rather than repaired inside
feature work or silently skipped."

## Alternatives considered

| Alternative | Why rejected |
|---|---|
| `continue-on-error` on test steps | Turns failures green; banned by `INV-GOV-003` |
| A third-party aggregate action (`re-actors/alls-green`) | Adds supply-chain surface for one decision that is tested in-repo |
| An inline shell decision in the aggregate | The required check's worst break would live in untested code |
| A merge queue that runs integration lanes only on `merge_group` | Needs a ruleset change, and contributors would learn of failures only at queue time; revisit if PR wall-clock exceeds its budget |
| A new quarantine ledger or markdown inventory | A second ledger for a capability `temporaries.json` already provides (`INV-SEAM-003`); the old ledgers drifted |
| Retry-until-green (TUnit `[Retry]`, the MTP retry extension) | Hides real intermittent defects |
| `[Skip]` with a reason string | The test stops running, so a fix or a regression is never observed |

## Consequences

- A green `Build & Test` means every enabled lane ran at least its floor and passed. A red one names the lanes.
- CI minutes rise slightly because lanes keep running after an earlier failure.
- A quarantine is visible on every run, owned and dated. When it expires, `TemporariesGovernanceTests` fails the
  required check until the test is fixed, deleted with a disposition, or deliberately re-registered.
- When nothing is quarantined, the reporting job costs under a minute per code-changing run: it starts its
  PostgreSQL service, checks out, reads the ledger and skips the build and test steps.
- Branch protection is external configuration: the ruleset must keep requiring only `run-tests / Build & Test`,
  never `Quarantined Tests (reporting only)`.

## Related

- [ADR-028: Progressive 3-Ring Verification Model and Yak-Shaving Quarantine Rule](ADR-028-progressive-testing-and-quarantine.md)
- [Enforcement parity](ADR-enforcement-parity.md)
- [Testing § Quarantine](../TESTING.md#quarantine)
- [CI/CD Governance § Fail-late lanes](../CI_CD_GOVERNANCE.md#fail-late-lanes-and-the-always-running-required-check)
