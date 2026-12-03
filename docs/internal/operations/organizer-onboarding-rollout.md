# Organizer onboarding: dark launch and rollback

**Admission is not recovery.** Every new start, including a request for another link to an existing account, must pass current rollout and paid-event policy. A start durably reserved before disable may finish its original provider interaction; a new request must never reuse that reservation to obtain another link. Disabling the pilot does not revoke a link already delivered or change the permissions for settling accepted work.

The ticket catalog advertises the start only on a Draft. Connection management is organizer-scoped and does not require the event to have a Draft catalog. Both retain native authorization, instance/tenant narrowing, and the same rollout decision. ADR-022 applies allowed organizer kind and local-verification requirements at paid publication, separately from acquiring a connection. A hosted onboarding URL is not publication approval.

**Owner:** Amir Akrari · **Decision:** `payments-organizer-connections` · **Review by:** 2027-02-01.
This runbook authorizes no change. Keep the deployment dark until the release owner
has representative staging evidence, support review and explicit human approval.

## What to measure before widening exposure

Record the deployment, policy revision, intended cohort size, start/end UTC, each
replica’s observed revision, eligible attempts, admissions, successful hosted-link
responses, evaluation errors, HTTP errors, p95 latency, unresolved provider operations
and age of the oldest such operation. Keep tenant lists and provider identifiers out
of public reports and metric labels. Preserve the previous dark manifest and a
restricted audit entry naming who changed the deployment, when, why, and how to undo it.

| Human decision point | Minimum observations before considering the next step |
|---|---|
| Dark | 24 h with representative eligible traffic. Saved starts create no links or operations. No start-success denominator exists. |
| Internal | 24 h and 20 eligible enabled attempts against the controlled provider, including a disable with a response in flight. |
| 1–5% of opted-in tenants | 48 h and 100 eligible enabled attempts. |
| 25% | 48 h and 200 eligible enabled attempts. |
| 50% | 48 h and 400 eligible enabled attempts. |
| 100% | Observe a full clean release cycle before considering removal; at least 400 eligible attempts. |

Use the **enabled** attempts to assess link success (at least 99%). Compare shared
HTTP error rate and p95 latency with a concurrent eligible dark cohort while one
exists, and otherwise with the recorded baseline. Hold if errors rise by more than
0.5 percentage points, p95 rises over 20%, or the aged unresolved-operation count
increases from baseline. Any evaluation fallback, unresolved payment incident,
unexplained binding change, missing replication observation or insufficient sample
holds promotion. A quiet window is not a pass. These are proposed gates, not measured results.

## Restore to off

1. Restore the known-good disabled manifest through the original deployment authority.
   Reload file-based configuration; restart each process if environment configuration
   takes precedence. Record each serving replica's actual convergence time.
2. In an authorized staging environment use an existing organizer account. Verify
   that both management resources omit the start relation, the saved POST returns
   not found without a URL, and the controlled provider issues no fresh link.
3. Verify status remains available and pre-disable operations settle to the original
   account or enter documented manual reconciliation. Never reset data or reassign a
   merchant. Disabling new starts does not revoke a URL previously issued by the provider.
4. Record outstanding work and recovery evidence before declaring mitigation. No
   integration test substitutes for representative staging traffic or human approval.
