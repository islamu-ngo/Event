---
doc_type: decision
owner: maintainers
last_verified: 2026-12-17
---

# Contribution feedback: deciding what a check proves

> **Audience:** Contributors, reviewers and maintainers
> **Status:** Accepted for the navigation pilot
> **Owner:** Maintainers
> **Last Verified:** 2026-12-17
> **Source Anchors:** [Pilot decisions](../DEVELOPER_GUIDE.md#pilot-decisions), [manual benchmarks](../../../.agents/benchmarks/README.md), [verification rings](../OPERATIONS_REFERENCE.md#1-verification)

## Context

A reader can find a passing assertion quickly and still recommend the wrong behavior. A fresh
session can also mistake a previous pass for evidence about a changed checkout. We want to
find where the contribution process fails without turning observations into contributor scores.

## Decision

For **intended behavior**, start with the approved product or security decision, then the
published API or domain contract, named scenario, integration evidence and finally implementation,
in that order. The [pilot decisions](../DEVELOPER_GUIDE.md#pilot-decisions) record the targets once.
They do not certify a branch. For **observed behavior**, report the revision, input, entry point,
executed assertions and effects actually observed. Source inspection can identify an expectation,
not establish an execution. Repository [invariants](../INVARIANTS.md) still govern changes.

### When evidence disagrees

Compare like inputs first: caller authority, resolved tenant, required fields, policy, operation
identity and revision. Record expected and observed outcomes separately, including forbidden
effects and missing proof. Assign the discrepancy to the narrowest owner:

| Class | Discriminating question | Next action |
|---|---|---|
| Specification | Are decisions inconsistent or silent on this combination? | Ask the product/security owner to settle precedence before changing that behavior or its oracle. |
| Drift | Does guidance or a published description lag a settled decision? | Flag the mismatch to the contract owner; distinguish correcting prose from changing the wire contract. |
| Fixture | Did the request actually reach the intended branch? | Check setup and required inputs; retain the existing negative control and add the missing case in the owning suite. |
| Runner | Was the intended assertion executed on these inputs? | Recover selection, counts and terminal evidence. A setup failure or unknown exit cannot establish a product defect. |
| Product | Does a valid reproduction violate a settled outcome or side-effect boundary? | Route to the capability owner with the reproducer and independent failing assertion; preserve the contract. |

For example, grouping all owner types in one HTTP assertion does not make their inputs equivalent.
Check required targets before comparing the rows. If unresolved, mark the disputed result unknown,
keep the competing evidence and continue independent work. Neither a merge nor a timing improvement
settles the dispute (`INV-VERIFY-001`, `INV-VERIFY-002`).

### Consent and retention

The pilot uses voluntary fresh agent sessions and synthetic inputs only. The project steward
records opt-in and purpose before collection; no consent means no sample. Use only opt-in,
de-identified cycle totals for delivery. No personal identifiers, individual comparisons,
transcripts, customer data, credentials or raw payloads belong in observations.

Keep minimal samples in private, ignored execution evidence, separate from the live restart
note. At collection record the steward role, review date and end event (cycle reconciliation).
At reconciliation the steward reviews continued need, retains only safe aggregate lessons for
comparison and requests authorized disposal of expired samples. Record a reason and next review
date for any hold; no automatic deletion or disposal of required verification history. Withhold
small or linkable breakdowns from shared reports. A withdrawal ends optional collection and
routes retained samples for the same review.

## Consequences

Manual review costs time and small samples cannot establish causation. In return, a missed
lookup, an inconclusive run and a failed product assertion remain distinguishable. Use the
[walkthroughs](../../../.agents/benchmarks/README.md#walkthroughs) to refine the route, not to
add a CI gate, relax a guard or authorize new product work.
