# Fresh PostgreSQL catalogue checks on protected writes

> **Status** Accepted for the cost reduction on 13 December 2026
>
> **Owner** platform-persistence
>
> **Source anchors** `PostgresContractAttestationSql`, `PostgresPrivilegeGuard`, `INV-PERSIST-004`, `INV-PERSIST-005`

## Why this matters

A connection may still be open when an administrator changes a role, function, policy or grant.
Accepting the previous decision could let a write use privileges the application never approved.
Conversely, an expensive check delays first sign-in and makes it harder for contributors to run the
security suite. Keep the decision fresh and reduce the work each statement performs.

On 6 December a local profile attributed about 82 of 99 seconds of setup to guard functions. The
mixed settings guard averaged 640 ms over 46 calls, support administration 926 ms over 19,
local administration 543 ms over 29 and human principal 175 ms over 42. The catalogue held 313
roles, 4,502 relations, 25,596 attributes and 1,558 policies. A mixed settings plan ran one
subplan 3,908 times while scanning functions. A nested loop rejected 4,318,684 pairs while
checking declared columns. These are historical observations from one machine.

In one security run, 41 SetupLive cases accounted for 72.7 of 81.8 summed test minutes.
That sum differs from elapsed job time. The fixture has since changed. Report guard costs
separately from reset, startup, scenario and complete CI timings. Restoration owns the workflow
budget. The earlier projections do not establish today's baseline.

## Decision and scope

1. **Check every guarded statement.** The current catalogue must still satisfy the contract.
   Preserve the error, rejection set, tenant boundary and the digest and privilege witness on
   the verifier itself. This includes a change between two writes on one transaction.
2. **State the property explicitly.** A write cannot rely on a result a catalogue change could
   have invalidated. No session flag, receipt table, extra role, or writable trust state is added.
3. **Keep one source for each rule.** First change the shared emitters. A later model can
   generalise a rule once three contracts demonstrate the same requirement. The 125 references
   to the privilege helper counted on 6 December are an inventory snapshot, not an enforcement count.
4. **Reduce repeated work within one statement.** Resolve the selected roles once for the
   function scan. Check ownership even without an explicit ACL. Inspect explicit grantees only
   where an ACL exists. The separate default-privilege check for declared functions still
   applies. Compare declared relation and column names against live, non-dropped catalogue
   attributes in the selected schema. Preserve relation kinds, column grants, grant options,
   the server-version condition for MAINTAIN and the pinned search path.
5. **Prove equivalence before lowering ceilings.** Use real guarded writes, an unchanged
   database as a positive control, hostile changes and deliberate local mutations of the
   verifier. Warm the statement once and compare the median of five measurements per family.
   Record all samples and ratchet ceilings down. The cost check and the independent denial
   tests answer different questions.
6. **Keep frequency changes gated.** After the shared model is measured, decision DG-1
   retains per-write verification if the complete check fits 25 ms. A miss first calls for
   profiling. Moving a rule to admission or audit requires a new decision record, adversarial
   review and explicit owner approval.
7. **Migrate incrementally.** Compare decisions on the same mutation corpus before replacing
   each old emitter. The later model change owns its expiring transition and shrinking census.
   Remove each old path when its replacement is proven.
8. **Record the boundary first.** Both invariants are planned. An unconditional workflow step
   and a census of inline catalogue SQL remain separate work. The
   [application-owned persistence decision](ADR-application-owned-persistence.md) keeps business
   authority in C#.

## Alternatives and evidence

- A caller can set a [custom parameter](https://www.postgresql.org/docs/18/runtime-config-custom.html).
  Even a protected receipt can go stale inside a transaction. An epoch derived from
  [event triggers](https://www.postgresql.org/docs/18/event-trigger-definition.html) misses
  shared objects such as roles. Pooled sessions also outlive the admission check.
- Preserve the protections for [privileged functions](https://www.postgresql.org/docs/18/sql-createfunction.html).
  PostgreSQL's [WITH materialization rules](https://www.postgresql.org/docs/18/queries-with.html)
  explain why evaluating a small input once can help while materializing a large intermediate
  result can prevent useful joins. Inspect real plans without forcing planner settings.
- Bypassing triggers during fixture resets would hide faults. Sharding alone leaves operators
  paying the full cost. Editing every consumer separately would repeat the defect that the
  December 2 investigation found in inline catalogue checks. Keep the comparison between
  declared and observed privileges deterministic. Follow the
  [incremental replacement pattern](https://martinfowler.com/bliki/StranglerFigApplication.html)
  for later consolidation.

## Deployment and reversal

The expected routine body hash changes with the generated SQL. A stale body must fail admission.
Recreate disposable development databases from the matching revision. For reversal restore the
previous application and its matching database together. Never edit a stored digest to make a
mismatched routine pass. Preserve the existing role and tenant isolation tests on both revisions.

## Measurements

### 13 December 2026 combined checkout

The original and optimized generators ran on restoration revision `8dd4f7fcf8`
with the same PostgreSQL 18.6 image, .NET 10.0.405 SDK and serial Release profile.
Both databases contained 3,934 routines, 324 roles, 4,520 relations, 25,699
attributes and 1,622 policies. The PostgreSQL image digest was
`sha256:d3e1620b530c944afa6e887d22eb899824da68e19c52024bf98f5220c88a65b2`.

`PostgresGuardCostBudgetTests` checks the call count and records the median
of five calls after a warm-up. These are server elapsed milliseconds from
`pg_stat_xact_user_functions`. They include nested work. They cannot be summed
or used as CPU time. Separate diagnostic runs used nested `auto_explain` plans.

| Guard | Original ms | Candidate ms | Original / candidate |
| --- | ---: | ---: | ---: |
| `mixed_settings_changed` | 785.904 | 202.977 | 3.87x |
| `local_administration_changed` | 504.870 | 128.332 | 3.93x |
| `human_principal_source_write` | 154.659 | 35.921 | 4.31x |
| `human_event_assignment_source_write` | 82.608 | 32.253 | 2.56x |
| `provider_configuration_changed` | 201.264 | 46.873 | 4.29x |
| `human_provisioning_changed` | 0.057 | 0.042 | 1.36x |
| `support_administration_changed` | 778.211 | 218.373 | 3.56x |
| `ordinary_settings_changed` | 455.123 | 95.191 | 4.78x |
| `storage_probe_source_changed` | 217.134 | 89.059 | 2.44x |
| `event_resource_provider_changed` | 322.571 | 94.712 | 3.41x |
| `storage_configuration_changed` | 290.474 | 139.810 | 2.08x |
| `human_support_access_source_write` | 45.248 | 16.866 | 2.68x |
| `policy_source_set_write` | 23.512 | 12.219 | 1.92x |
| `human_webhook_resource_source_write` | 127.971 | 32.583 | 3.93x |

The candidate passed all 73 warmed denial and rollback cases. Six medians
exceeded their target ceilings. Mixed settings still evaluates a large set of
tenant creation and worker policies. Local and support administration and event
assignment repeat the column privilege proof for the underlying writers.
Provider configuration and ordinary settings also verify the complete settings
writer. The target ceilings remain in force. The measurements alone do not
establish sign-in latency or CI readiness.

### Matched SetupLive runs on 13 December 2026

Both runs used restoration application sources at `f1f309ce1c`, identical
test sources including the local AT Protocol regression cases, the same
PostgreSQL fixture and the constrained .NET 10.0.405 Release profile. The
second run added only the guard source changes from `0f9348c1e8`. Each ran
the 41 non-quarantined `SetupLiveAuthoritySecurityTests` cases serially,
without coverage and with the existing 1,380-second deadline. All 41 passed
in each run with zero skips.

| TRX measurement | Restoration | With guard changes |
| --- | ---: | ---: |
| Run start to first case start | 417.883 s | 197.145 s |
| Sum of recorded case durations | 416.717 s | 244.780 s |
| Longest case | 34.685 s | 14.871 s |
| Full test run reported by the runner | 836.594 s | 444.769 s |

This pair took 47% less time with the guard changes. The first interval
includes fixture preparation. Case durations include scenario and reset work.
The runner also performs work outside these intervals. These measurements
do not isolate database CPU or individual reset costs. An earlier combined
run took 994.484 seconds on a different revision. Keep the per-guard limits
and verify hosted coverage independently.
