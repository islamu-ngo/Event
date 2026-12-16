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
3. **Reuse the existing emitters.** The 125 references to the privilege helper counted on
   6 December are an inventory snapshot, not evidence that a new rule library is needed.
   Prefer a local simplification when it removes repeated work without changing a decision.
4. **Reduce repeated work within one statement.** Resolve the selected roles once for the
   function scan. Check ownership even without an explicit ACL. Inspect explicit grantees only
   where an ACL exists. The separate default-privilege check for declared functions still
   applies. Compare declared relation and column names against live, non-dropped catalogue
   attributes in the selected schema. Preserve relation kinds, column grants, grant options,
   the server-version condition for MAINTAIN and the pinned search path.
   For assignment and mixed settings, `AssertWithSiblingPrivileges` combines the
   typed privileges with provisioning only when the role graphs and routine names
   are independent. Shared tables retain distinct role keys. If provisioning is
   absent, check the sibling alone. If the combined privilege check fails, check
   provisioning separately to preserve its diagnostic priority, then reject.
   That second check can never turn a refusal into permission.
5. **Prove equivalence before lowering ceilings.** Use real guarded writes, an unchanged
   database as a positive control, hostile changes and deliberate local mutations of the
   verifier. Warm the statement once and compare the median of five measurements per family.
   Record all samples and ratchet ceilings down. The cost check and the independent denial
   tests answer different questions.
6. **Keep checking every guarded write.** A timing miss calls for profiling, not moving
   a rule to admission or audit. Changing frequency requires a separate decision record,
   adversarial review and explicit owner approval.
7. **Stop when the measured problem is resolved.** On 15 December 2026 the maintainers
   deferred the shared model and bulk migration (`backlog:guard-contract-model`).
   Revisit only if recurring drift or maintenance cost justifies it. Compare decisions on
   the same mutation cases before replacing any emitter. Neither a uniform 25 ms goal
   nor the historical 8× aspiration replaces the existing per-family and full-lane limits.
8. **Record the boundary first.** Both invariants are planned. An unconditional workflow step
   and a census of inline catalogue SQL remain separate work. The
   [application-owned persistence decision](ADR-application-owned-persistence.md) keeps business
   authority in C#.

## Checking mapped columns without repeating the catalogue query

Tenant creation, managed worker creation and external enrollment derive their
expected columns from EF Core. `PostgresContractAttestationSql.DeclaredColumnsMatch`
compares those declarations with live `pg_attribute` rows inside the existing
statement. A missing, dropped, generated, identity, differently typed or
differently nullable application column cannot satisfy the declaration.
Only the worker's validated concurrency mapping can request the separate
`xmin` check (system attribute −2, type `xid`).

The creator checks its selected properties, not all columns in each table.
The worker leaves the provisioning policy table to its dedicated verifier.
External enrollment checks one set per relation in `SourcePredicate`, where
all callers also verify the exact column count. The comparison does not infer
permissions from the model. Role membership, access grants, keys, policies
and trigger checks still run independently. Nothing about the live database
is cached between statements.

The creator compares live column ACLs with the recursive membership and
declared grant sets by login, relation, column and privilege. A missing
join cannot hide a `PUBLIC` grant. A membership match still requires the
login itself as grantee, the table owner as grantor and no grant option.
The only permitted system-column read remains the provisioning operation's
declared `xmin`. External enrollment uses one EF-derived source inventory
for its optional check. The installer and the complete check use the same
required-grant definition; a baseline allowance cannot replace it.

`PostgresTenantCreationPermissions` resolves the mapped relation names once
per statement. The table check and the column check use the same live owner
identities. The column check collects grants to `PUBLIC` and to members of
the selected logins before matching them against declared privileges.

The administrative and membership readers use `PostgresGlobalReadPermissionsHelper`.
Their table check rejects ownership and effective table privileges. For
column grants the helper examines live access control lists (ACLs) instead
of trying four privileges for every column and every role. The inventory
includes non-inheriting memberships. Only an expected user column with a
direct, non-delegable owner grant to Global is allowed. `PUBLIC`, other
members, system columns and grant options still cause rejection. The
separate check for missing required grants remains in place.

For trusted settings, the six permissive and restrictive policies share
one expected condition for the selected login and allowed keys. PostgreSQL
renders the expected text once per complete check, using the current
session's string-literal rules. The guard still checks each policy's
command, roles, expressions, fingerprint and dependencies, and rejects
unexpected policies. No policy result survives the statement.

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

### 16 December 2026 serviced guard comparison

The earlier #106 installer passed seven of the 14 limits. The corrected
candidate passed all 14. The baseline was the serviced #106 merge tree
`1b64632fcc2f`, **not** restoration alone: it already included the first
guard changes. The candidate was working tree `16e8d892b2db` before this
documentation update. Both ran `PostgresGuardCostBudgetTests` alone with
the same probe, minimum one test, one worker, SDK 10.0.405, Release and no
coverage. Both used the [pinned image](../../../eng/ci/postgresql-test-image.txt)
at digest `d3e1620b530c…`, PostgreSQL 18.6, 3,937 functions, 327 roles,
4,520 relations, 25,699 attributes and 1,632 policies.

Each time is the median of five server elapsed times in milliseconds after
one warm-up. The ratio divides the earlier median by the corrected one.

| Guard | Earlier | Corrected | Ceiling | Ratio |
|---|---:|---:|---:|---:|
| `mixed_settings_changed` | 208.687 | 108.965 | 120 | 1.92× |
| `local_administration_changed` | 139.449 | 95.483 | 105 | 1.46× |
| `human_principal_source_write` | 39.048 | 32.279 | 38 | 1.21× |
| `human_event_assignment_source_write` | 32.854 | 21.344 | 23 | 1.54× |
| `provider_configuration_changed` | 47.861 | 40.404 | 45 | 1.18× |
| `human_provisioning_changed` | 0.066 | 0.038 | 1 | 1.74× |
| `support_administration_changed` | 222.676 | 165.002 | 173 | 1.35× |
| `ordinary_settings_changed` | 98.574 | 62.738 | 90 | 1.57× |
| `storage_probe_source_changed` | 84.682 | 44.452 | 278 | 1.91× |
| `event_resource_provider_changed` | 90.467 | 160.620 | 535 | 0.56× |
| `storage_configuration_changed` | 133.717 | 56.956 | 375 | 2.35× |
| `human_support_access_source_write` | 15.093 | 11.750 | 60 | 1.28× |
| `policy_source_set_write` | 11.999 | 9.792 | 36 | 1.23× |
| `human_webhook_resource_source_write` | 33.623 | 30.231 | 188 | 1.11× |

Thirteen medians fell. Event-resource verification took 70.153 ms longer
but remained within its limit. The comparison does not isolate a cause.
None of these incremental ratios reached 8×. Both versions still check
live permissions on every statement; these numbers do not measure the
entire change from the original implementation or predict CI throughput.

The 171-case local guard run also passed. Provisioning installs before
SetupLive grants the bootstrap profile. Once writes exist, provisioning
uses `GlobalBootstrapCataloguePredicate` to check the exact profile rather
than rejecting the legitimate installation. No new grant is needed. The
three regression cases distinguish missing, extra and delegable rights and
confirm readiness after rollback. In a separate installation check the
current migrator refused the earlier database at `discovery_traversal_body_drift`.
All 524 application routine body and comment hashes remained unchanged.

### 16 December 2026 matched setup runs

Both local runs passed the same 41 `SetupLiveAuthoritySecurityTests` cases
with no skips. The restoration input already met the 1,380-second comparison
deadline. Adding the guard changes reduced elapsed time by 390.943 seconds
(50.6%) in this pair. Both used the same PostgreSQL image pin, test sources,
serial Release profile and .NET 10.0.405 SDK, without coverage.

| Elapsed seconds | Restoration | With guard changes |
|---|---:|---:|
| Host startup | 323.316 | 156.251 |
| Initial fixture arrangement | 39.717 | 11.834 |
| Subsequent resets including cache refresh | 101.889 | 92.694 |
| Sum of case durations, including those resets | 398.498 | 202.544 |
| Longest case | 33.234 | 13.089 |
| Full runner duration | 772.768 | 381.825 |

Each run recorded 42 complete reset sequences: initial arrangement plus
41 resets during tests. Only 9.195 seconds of the difference came from
those later resets. Do not add them to case durations or attribute the
remaining difference to one trigger. This comparison uses restoration's
serviced dependencies; it does not certify the standalone branch or CI.

The separate signed organizer replay used the same persistence binary as
the 14 passing guard measurements. Creating the event and session returned
201 in 8.658 s, with one tenant-bound writer and one observed commit. The
authenticated management summary returned 200 and the expected session in
14.759 s. The restoration-only read took 30.018 s and returned 504. The
request limit stayed at 30 seconds; this pair does not isolate a single guard.

### 15 December 2026 local restoration comparison

On the detached restoration input at `998c0c72fc` plus local changes,
the signed organizer case committed the event and session on one tenant
writer in both runs. Without the guard changes, the POST took 24.583 s
and the management GET timed out at 30.018 s. With the guard changes,
the POST took 9.257 s and the GET returned the expected session in
15.748 s. This comparison predates the two inventory changes above.
It does not isolate a single guard or establish a hosted result.

On PostgreSQL 18.6 with 3,934 routines, 329 roles, 4,520 relations,
25,699 attributes and 1,622 policies, the mixed-settings median was
175.407 ms. Resolving creator sources once and collecting relevant grants
reduced it to 129.907 ms. Checking administrative column ACLs brought it
to 118.187 ms, below the unchanged 120 ms limit. All 14 medians passed
on that input. Event assignment was close to its limit at 22.855 of
23 ms. Each figure is the median of five uninstrumented calls after a
warm-up. Nested diagnostic plans identified repeated work but were not
used for acceptance. This timing result is not a full-suite result.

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
