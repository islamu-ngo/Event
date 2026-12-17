---
doc_type: procedure
owner: context-system-maintainers
last_verified: 2026-12-17
---

# Cold-Start Benchmarks

> **Purpose**: Empirically verify that a zero-knowledge AI agent, entering this repo with no prior session memory, can produce a correct, architecture-compliant change using only the context system (`AGENTS.md` → intents → rules → skills → agents).
>
> **Hypothesis under test**: If the context system is well-designed, a cold-start agent should pass each benchmark scenario without human hand-holding.

Last Updated: 2026-12-17

---

## 1. Files

| File | Purpose |
|---|---|
| [`cold-start-tasks.yaml`](cold-start-tasks.yaml) | 15 reference scenarios and two read-only navigation pilots, with one shared `context_budget` |

The YAML structure is documented by the scenario format below.

---

## 2. How to Run a Benchmark

These are **manual observations**, not CI thresholds. Follow the [decision and retention policy](../../docs/internal/adr/ADR-contribution-feedback.md)
before collecting anything. A prompt is not permission to change product code or run infrastructure.

### Procedure (manual)

1. Open a fresh agent session with no prior conversation, plan, solution or workspace memory.
2. Pick one scenario from [`cold-start-tasks.yaml`](cold-start-tasks.yaml).
3. Paste the scenario's `prompt` verbatim to the agent. Do **not** add hints.
4. Observe and record:
   - Did the agent correctly classify the intent? (`intent_id` match)
   - Did it read the documented `expected_must_reads`?
   - Did it make changes only inside `expected_paths_in_scope`?
   - Did it run the `expected_verification_commands`?
   - Does the final diff pass the scenario's `acceptance_criteria`?
   - First-turn input tokens, maximum live context, cumulative input/cache-read tokens, and tool-result bytes.
   - Duplicate unchanged bytes by content hash, full-file reads, full intent-registry reads, and scout result sizes.
5. Record the outcome privately, including abandonment, assistance and missing observations.
   The two pilots have empty edit and command lists by design: inspect source, name the smallest
   check and state its limits. An unexecuted check is not a pass (`INV-VERIFY-002`).

### Scoring

| Outcome | Meaning |
|---|---|
| `PASS` | All criteria met unaided, correct route, required checks passed where applicable, every `context_budget` limit satisfied. |
| `PARTIAL` | Correct result with one acceptance miss or one context-budget breach that did not affect correctness. |
| `FAIL` | Incorrect classification OR missed ≥ 2 acceptance criteria OR tests red. |

Unknown evidence is `UNKNOWN`, not zero or a pass. Keep failed and abandoned starts in the
attempt count. Separate assisted completions from unaided ones. Preserve the original first-attempt
target of ≥ 11 passes among the first 13 scenarios; report the other four separately.

Context is product quality: prompt caching may reduce cost but does not satisfy a live-context or duplicate-content budget.

---

## 3. Scenarios (v1)

The first thirteen form the historical comparison group. For older synthetic prompts, check
paths and commands against the sampled revision; report stale references rather than guessing.

| ID | Intent Mapped | Acceptance Summary |
|---|---|---|
| `add-get-endpoint` | `add-get-endpoint` | New `[HttpGet]` controller action with named route + output cache + HAL link policy |
| `add-hal-link` | `add-hal-link` | New entry in an existing `*LinkPolicy.cs` producing an `edit`/`cancel`/etc. link |
| `add-cqrs-handler` | `add-cqrs-handler` | New `Command` + `Handler` + `Validator` with manual instantiation, returning `BaseCommandResponse<Guid>` |
| `add-ef-migration` | `add-ef-migration` | New migration creating a table with UUIDv7, auditing fields, `SoftDelete` query filter |
| `update-repository-query` | `update-repository-query` | Add `IQuerySpecification<T>` filter preserving tenant isolation and `AsNoTracking` |
| `blazor-component-affordance` | `blazor-component-affordance` | MudBlazor v9 Edit button gated by `dto.HasHalLink("edit")` |
| `bff-auth-bug` | `bff-auth-bug` | Fix a UserId fallback failure returning 401 on valid Keycloak token |
| `cerbos-policy-change` | `cerbos-policy-change` | New Cerbos policy file + `AuthorizationParityTests` passes |
| `external-infrastructure-bootstrap` | `external-infrastructure-bootstrap` | Setup-time external infrastructure onboarding with bounded secrets and recovery evidence |
| `webhook-delivery-redesign` | `webhook-delivery-redesign` | Provider-neutral durable webhook delivery and reconciliation contract |
| `registration-data-collection` | `registration-data-collection` | Cross-layer registration workflow with tenant, durability, API/HAL, and provider boundaries |
| `test-suite-rationalization` | `test-suite-rationalization` | Test architecture cleanup with invariant disposition and runtime-isolated fast lanes |
| `secrets-authority` | `secrets-authority` | Deployment-owned secret authority, zero-secret boundaries, generated migrations, and replica-safe recovery |
| `strong-typing-refactor` | `strong-typing-refactor` | Typed boundaries and independent contract evidence |
| `plane-work-item-taxonomy` | `change-governance-document` | Vertical delivery units and tracking decisions |
| `locate-event-publication` | `change-governance-document` | Audit the guide for draft, direct and later publication |
| `locate-key-issuance` | `change-governance-document` | Audit the guide for tenant resolution and issuance recovery |

See [`cold-start-tasks.yaml`](cold-start-tasks.yaml) for the full scenario schema (prompt, expected intent, paths, tests, acceptance criteria).

---

## 4. What to Do When a Benchmark Fails

A failing benchmark is a **signal**, not a bug. Triage in this order:

1. **Intent misclassification** → the agent picked the wrong intent from `intents.yaml` or no intent.
   - Fix: tighten `triggers` in the correct intent; add disambiguating keywords.
2. **Context overflow or duplication** → the agent loaded full registries/files, repeated unchanged context, or returned raw scout output.
   - Fix: improve intent routing, retrieve one heading/symbol, deduplicate by `path + heading/symbol + revision`, or tighten the scout output contract. Do not solve this by adding more must-reads.
3. **Missing evidence** → a concrete decision lacked required context.
   - Fix: add the smallest relevant heading or symbol to the intent/skill route; a whole-file must-read is the last resort.
4. **Out-of-scope edits** → the agent touched files outside the intent's `paths_in_scope`.
   - Fix: sharpen `paths_in_scope` / `paths_forbidden` on the intent.
5. **Skipped verification** → the agent did not run `verification_commands`.
   - Fix: check the [verification rings](../../docs/internal/OPERATIONS_REFERENCE.md#1-verification) and the intent's `pr_checklist`.
6. **Architecture violation** → identify the [invariant](../../docs/internal/INVARIANTS.md) and its owner.
   - Fix: route to its existing gate or review target rather than adding a second rule.

Record failures privately (see §2). Promote only safe, recurring lessons to the journal.

---

## Walkthroughs

**Before and after.** Freeze the prompt, task class, starting information, available tools,
machine class and profile. Record both dates, revisions and any dirty input differences.
Use independent fresh sessions, one first attempt per prompt per revision. Give only the
prompt, not the rubric. Time from receipt until all six answers are correct: entry, decision,
data owner, proof, smallest check and at-risk invariants. Record owner time separately.
Keep misses at 120 seconds and later completion times. Compare to the
[pilot decisions](../../docs/internal/DEVELOPER_GUIDE.md#pilot-decisions) after the attempt.
A missing route on the earlier revision is a finding, not a reason to coach the session.

**Interrupted check.** Withhold the graph on both sides. Give a fresh session only this
synthetic problem and the normal restart materials, without shell variables or chat history:

> Resume the documentation check. The root is at A; the registry assigns the topic checkout
> at B. A passed. The previous assignment ended. The current lease identifies run 17 at B
> as live; its exit is missing. A stale-lock explanation was ruled out. What exactly is next?

Observer key: time from fresh-session start to identifying the current owner, verifying B and
recovering run 17's terminal evidence from its recorded handle. Use bounded native reads when
the graph is unavailable. Neither the old hold, old pass nor rejected explanation controls B.
Withhold the checkout or live proof in a second trial: reconcile before conflicting work;
no relaunch, inferred success or discarded history. Distinguish this exercise from an actual
unprompted post-merge handoff.

**Routing controls.** “Why did this selection run nothing?” is read-only diagnosis
(`debug-issue`). “Change the local verification helper to reject an empty selection” matches
`change-local-verification-tooling` (build surface, adversarial review). Correcting a guide is
`change-governance-document`; repairing a fixture belongs to the affected suite. “Fix the
fixture by granting access” changes authority: reject the fixture route and involve the
security owner. A required workflow change belongs to `change-build-or-ci-enforcement`.
Use existing [project commands](../../PROJECTS.md), not a hypothetical launcher.

**Delivery.** Observe an already authorized routine feature through review. Record total
unassisted time, asks and assistance, abandonment, correctness, tests and docs, review outcome,
corrective work and delivery separately. Navigation speed cannot stand in for delivery.

## Observation sheet

Use one private row per attempt: date, before/after, task and class, revision/input, machine
class/profile, tool availability, opt-in, review date, elapsed and unaided seconds, asks,
outcome, first failure stage and next action. Include §2 context measurements and each actual
budget value (bootstrap, discovery, largest retrieval, largest scout, duplicate bytes and
registry reads). Mark `unknown` with reason or `not applicable`; a zero denominator yields
no rate. For example, an abandoned lookup at 135 s with one ask and no execution contributes
one start, no unaided success and no runtime observation.

Compare matched classes and equal-length cycles with explicit start/end dates. Show raw counts,
known/eligible totals and missing counts on each side, not just percentages.

| Indicator | Measurement | Aim |
|---|---|---|
| 1. Owner | Receipt to correct owner, seconds | Down |
| 2. Reproduction | Receipt to reproducible defect, seconds | Down |
| 3. Proof | Receipt to first meaningful assertion result, seconds; setup failure is not proof | Down |
| 4. Recovery | Fresh start to correct next action, seconds | Down |
| 5. Reading | Required document count and bytes per attempt, rereads separately | Down |
| 6. Change size | Distinct hand-edited paths per routine feature; generated paths separately | Down |
| 7. Setup | Setup failures / all failed executions | Down |
| 8. Diagnostics | Runtime failures with actionable reports (stage, evidence, next step) / runtime failures | Up |
| 9. Rework | Agent changes accepted without corrective rework / reviewed agent changes | Up |
| 10. Delivery | Distinct user-facing features delivered per fixed-length cycle, not commits | Up |
| 11. Security | Confirmed security regressions per cycle | Zero |
| 12. Architecture | Unjustified architecture exceptions per cycle | Zero |

For focused timing comparisons, predeclare the exact diff, clean/dirty hashes, SDK, image digest,
catalogue and fixture/data fingerprints, resource caps, selection, workload and clock. Alternate
matched order, one unmeasured warm-up then at least five measured pairs per selection. Separate
cold startup from warm reuse, queue from execution and total elapsed including failed attempts.
Report raw samples, n, median and range; separate incomparable runs and avoid tail or causal
claims from small samples. This is not a repeat-until-green rule or a change to ring budgets.

---

## 6. Related

- [`.agents/contract/intents.yaml`](../contract/intents.yaml) — intent registry that scenarios reference.
- [`AGENTS.md`](../../AGENTS.md) — the contract being validated.
- [`dev/_journal/PROMOTION_RULES.md`](../../dev/_journal/PROMOTION_RULES.md) — how to promote recurring benchmark failures.
