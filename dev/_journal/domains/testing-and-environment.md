<!-- ABOUTME: Domain journal for testing harnesses, TUnit execution, Testcontainers, and SDK environments. -->
<!-- ABOUTME: Captures durable findings on test runners, rate-limit bypassing, and containerized integration testing. -->

# Testing & Environment Knowledge Ledger

> **Scope**: TUnit test runner, `Event.*Tests`, `Explore.Diagnostic`, Testcontainers, Podman/Docker, and CI environment.

---

## 1. Architectural Decisions

- **Forward-Only Ratchets**: `ApiLiabilityRatchetTests` enforces an exact allowlist for legacy debt. Introducing a new occurrence fails, and fixing an issue without removing its ratchet entry also fails. Never relax ratchets.
- **Testing Environment Rate Limiting**: ASP.NET Core rate limiting is completely disabled in the `Testing` environment (`NoLimiter` policy) because `WebApplicationFactory` test clients lack loopback IP resolution.
- **Targeted Project Test Execution**: Tests must always be run at the project level (`dotnet test --project <path>.csproj`), never at the whole-solution level.

---

## 2. Technical Insights & Patterns

- **TUnit Runner Filtering Quirks**: TUnit / Microsoft Testing Platform does NOT accept standard VSTest `--filter` syntax. Use full project execution (`dotnet test --project ...`) or TUnit's native tree-node filter syntax (`--treenode-filter "/*/*/*TestClassName/*"`).
- **All-Skipped Visual Tests Exit Code**: When every test matched by a filter is marked with a manual skip reason, TUnit reports `Zero tests ran` and exits with code `8`. Treat this as a skip status, not a build failure.
- **SDK Workload Corruption vs Code Regression**: If `dotnet build` fails before compilation with `MSB4242` ("missing manifests likely removed by package management"), the root cause is corrupted host SDK workloads, not repository code. Run `dotnet workload repair`.
- **Podman Testcontainers Endpoint Configuration**: Running Testcontainers under Podman requires exporting:
  ```bash
  export DOCKER_HOST=unix:///run/user/$(id -u)/podman/podman.sock
  export TESTCONTAINERS_RYUK_DISABLED=true
  export TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/run/user/$(id -u)/podman/podman.sock
  ```
  Without these variables, suites fail with `DockerUnavailableException`.

---

## 3. Failed Approaches & Lessons

- **Overnight Solution-Level Test Runs in Clean-Room Context**: Running `dotnet test` solution-wide causes massive context output and memory consumption. Always isolate test execution to the single relevant test project.
- **PowerShell Syntax in Bash Shell**: Shell verification commands must use strictly POSIX Bash syntax. Never use PowerShell constructs or aliases.

[2026-09-06 Europe/Brussels] — Compiler servers can inherit and retain build locks

**Context**: Serializing shared-output .NET builds during the approved Unicode workstream's Architecture/Persistence regression repairs.

**Symptom / Observation**: A finished build left later builds waiting indefinitely. Native `lslocks -o COMMAND,PID,MODE,BLOCKER,PATH` showed `VBCSCompiler`, not the waiting test processes, holding the task's build lock.

**Root Cause**: Plain `flock <lock-file> <command>` allowed the lock file descriptor to reach the compiler server started by the build. That daemon outlived the command and retained the lock. A waiter PID and elapsed time alone did not identify the blocker.

**Resolution**: Validate the exact lock owner and command before stopping an orphaned task-created process. Use `flock --close <lock-file> <command>` for subsequent serialized builds; native `flock --help` confirms that this closes the descriptor before running the command. Corrected focused Architecture executions passed6/6 and7/7, and lock inspection showed active flock owners instead of retained compiler-server ownership. No global build-server shutdown or repository helper script was needed.

**Why This Matters for Future Work**: Build serialization can itself create a false test hang when child daemons inherit file descriptors. Check the real lock owner before restarting tests, and prevent inheritance rather than adding timeouts or killing unrelated processes.

**References**:

- `.agents/CONTEXT_ENGINEERING.md#in-session-test-economy--clean-architecture-scoping`
- `tests/Event.Architecture.Tests/Event.Architecture.Tests.csproj`
- Native `flock --help` and `lslocks --help`
- Verified Architecture repair: `8e252c831465555fa6492071b82ef9e086348991`.

**Promotion Consideration**:

- [ ] Candidate for `docs/internal/QUICK_REFERENCE.md`.
- [ ] Candidate for new `.agents/rules/*.md` entry.
- [ ] Candidate for skill update.
- [ ] Candidate for ADR.
- [x] Stays in journal only (observed build-orchestration lesson).

---

[2026-09-06 Europe/Brussels] — Global signal callbacks can retain disposed test hosts

**Context**: Full API acceptance exhausted memory while constructing many hosts. A bounded investigation separated host disposal from process-wide callback ownership before another complete run.

**Symptom / Observation**: Native API and BFF host controls released caller-owned shutdown state after disposal. Registering the actual startup/shutdown callbacks kept that state reachable after both normal stop and disposal without starting. Each four-case Red had two passing controls and two failing registered cases.

**Root Cause**: `Console.CancelKeyPress` and BFF `ProcessExit` are process-global event roots. Disposing a WebApplication does not remove application-owned static event subscriptions. Their closures retained shutdown state and, in the BFF, the application. Additionally, application roots without lexical disposal could throw during initialization before reaching the disposal performed by `Run`.

**Resolution**: `HostProcessSignalSubscriptions`, created and disposed by the host DI container through `AddServiceDefaults`, records and removes the exact delegates. All three application roots use `await using` for their application. Existing signal callbacks remain unchanged. The native filtered commands `dotnet run --project tests/Event.API.IntegrationTests --configuration Release -- --treenode-filter "/*/*/*ApiHostLifetimeTests/*"` and the corresponding BFF project/`GracefulShutdownLifetimeTests` filter each passed four cases. This establishes released references, not total memory stability or the sole cause of the full-suite failure.

**Why This Matters for Future Work**: An `ApplicationStopped` callback alone is not a disposal owner for a host that never starts. Use a container-created disposable, not an externally constructed singleton instance, when relying on DI disposal. Weak-reference controls can isolate this defect without repeatedly driving the entire suite to OOM. An application log saying “SIGTERM received” is also not proof of an OS signal: the existing handler emits it for any `ApplicationStopping` notification; process termination attribution needs OS/process evidence.

**References**:

- `src/Explore.ServiceDefaults/HostProcessSignalSubscriptions.cs`
- `src/Explore.API/Hosting/ApiHostStartupExtensions.cs`
- `src/Explore.Blazor/Extensions/MiddlewareExtensions.cs`
- `tests/Event.API.IntegrationTests/Hosting/ApiHostLifetimeTests.cs`
- `tests/Explore.Blazor.IntegrationTests/Hosting/GracefulShutdownLifetimeTests.cs`
- `docs/internal/TESTING.md`

**Promotion Consideration**:

- [x] Stays in journal as diagnostic evidence; the host-fixture contract is recorded in TESTING.md.

---

[2026-10-03 Europe/Brussels] — Validate class-segment OR before bounded TUnit acceptance

**Context**: Exhaustive API and Persistence acceptance required separate processes to bound accumulated integration-host memory without omitting cases.

**Symptom / Observation**: Joining complete tree paths with `|` executed unrelated classes rather than the intended two-class slice. Native managed-stack inspection identified unrelated test executors. A leading class wildcard also selected both `PrimaryDatabaseProviderBehaviorContractTests` and `ContainerizedPrimaryDatabaseProviderBehaviorContractTests`.

**Root Cause**: TUnit tree filters express alternatives within a path segment, not as independently joined complete paths. A wildcard before a class name deliberately permits additional prefixes. Successful execution alone cannot prove the requested class set.

**Resolution**: Use exact, parenthesized class alternatives in one segment: `--treenode-filter '/*/*/(EmailDeliveryGraphRevisionTests)|(EventResourceStorageCleanupTests)/*'`. Before executing a new cohort, run the native project executable with `--list-tests json`, inspect `.tests[].type.typeName`, and verify the exact selected classes and case count. The corrected two-class inventory selected exactly 27 cases; separate exact-class executions passed 15/15 and 12/12. Validate exhaustive cohorts as a non-overlapping partition and give each run a unique TRX filename. `dotnet test` wrapper output that says zero tests ran while listing is not execution evidence.

**Why This Matters for Future Work**: A malformed slice can silently become a broad run, producing misleading provider coverage and defeating the memory bound. Inventory validation establishes selection; exit status and unique TRX counters establish execution. Neither substitutes for the other.

**References**:

- `docs/internal/OPERATIONS.md#verification-policy`
- `tests/Event.Persistence.IntegrationTests/Repositories/EmailDeliveryGraphRevisionTests.cs`
- `tests/Event.Persistence.IntegrationTests/EventResourceStorageCleanupTests.cs`
- https://tunit.dev/docs/execution/test-filters/

**Promotion Consideration**:

- [x] Operator guidance is recorded in `docs/internal/OPERATIONS.md`; this entry retains the observed diagnostic evidence.

---

[2026-10-23 Europe/Brussels] — Test navigation rejection through configured EF access

**Context**: Testing assurance modernization replaced private Location probes with public Domain transitions and configured SQLite materialization/tracking witnesses.

**Symptom / Observation**: Assigning another Location's PII through a tracked EF navigation threw, but the target navigation had already changed. An exception alone therefore did not prove rejection without mutation.

**Root Cause**: The configured navigation allowed EF to write the backing field before relationship fixup reached the Domain setter's ownership validation. A direct setter test bypassed that configured access path.

**Resolution**: `LocationConfiguration` selects `PropertyAccessMode.Property` for `Pii`, preserving `AutoInclude`. The existing setter rejects foreign, erased or ownerless attachments before changing either aggregate. Configured materialization, erasure, rightful attachment and scalar storage constraints remain covered. The owner executed these selections with `R` set to the task's NVMe `continuation/location` evidence directory:

```bash
dotnet run --project tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj -c Release --no-build -- --treenode-filter "/*/*/LocationMaterializationInvariantTests/*" --minimum-expected-tests 15 --maximum-parallel-tests 1 --report-trx --results-directory "$R/sqlite-quiet-window"
dotnet run --project tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj -c Release --no-build -- --treenode-filter "/*/*/Location*InvariantTests/*" --minimum-expected-tests 14 --report-trx --results-directory "$R/domain-final"
```

The configured SQLite selection passed 15/15 and retained Domain selection 14/14, with zero skips. The actual SQLite pending-model check reported no changes. This does not certify other database engines.

**Why This Matters for Future Work**: For an ORM mutation boundary, assert both the rejection and unchanged tracked aggregate state through the actual configured navigation. A private setter or an expected exception can miss mutation that happened before the exception; selecting property access keeps validation ahead of that mutation.

**References**:

- `src/Explore.Persistence/Configurations/Entities/LocationConfiguration.cs`
- `tests/Event.Persistence.IntegrationTests/LocationMaterializationInvariantTests.cs`
- `tests/Event.Domain.UnitTests/LocationCoordinateInvariantTests.cs`
- Commits `a3d6665899` and `43cc5b7279`.

**Promotion Consideration**:

- [x] Stays in the testing journal as observed configured-ORM evidence; existing Domain ownership invariants remain authoritative.

---

[2026-10-23 Europe/Brussels] — Await TUnit assertions outside synchronous bUnit waits

**Context**: A rendered Studio resource export test used TUnit assertions inside bUnit's synchronous `WaitForAssertion` callback.

**Symptom / Observation**: Deliberately expecting the wrong export title still passed before the correction. After awaiting the interaction and assertion, the same wrong-title control failed its exact export method; restoring the rightful title passed all 24 class cases with zero skips in 8.006 seconds.

**Root Cause**: The synchronous callback discarded the asynchronous TUnit assertion rather than awaiting its failure. Waiting for the callback to return was not proof that the assertion completed. Synchronous click calls also did not express completion of the asynchronous resource action.

**Resolution**: The three affected publish/export tests await `ClickAsync` and then await their TUnit rendered-outcome assertions directly. Existing HAL affordance, version, denied-action and confidentiality assertions remain. The final Client Release build passed with zero errors; the recorded before/after sensitivity and restored-class logs are under the task's NVMe `continuation/ui-bff` evidence directory. The integrated correction is `f8ec28c09f`; no production UI behavior changed.

**Why This Matters for Future Work**: A deliberately incorrect expectation is a useful check that an asynchronous assertion can actually fail its test. Every assertion task must reach an awaited test path; a synchronous polling helper cannot observe a discarded asynchronous failure. Await the meaningful UI event before checking its rendered result.

**References**:

- `tests/Explore.Blazor.Client.Tests/Pages/Studio/StudioEventResourcesTests.cs`
- Methods `StalePublishDenialRefreshesAndRemovesTheAction`, `ExportRequiresCollectionLinkAndRendersAuthorizedMetadata` and `ChangedVersionDeniesPublishWithoutSubmittingAndRefreshes`.
- `.agents/skills/blazor-ui-conventions/SKILL.md`
- Commit `f8ec28c09f`.

**Promotion Consideration**:

- [x] Stays in the testing journal as an observed false-green mechanism; the existing UI workflow already requires awaiting the actual event.

---

[2026-10-23 Europe/Brussels] — Keep finite process-child module dispatch synchronous

**Context**: The owned k6 runner harness launches its own executable in finite child modes to verify process cancellation, output limits, version refusal and descendant cleanup without starting an application or real load.

**Symptom / Observation**: The original selection passed 30 pure cases but timed out all eight real process cases. A direct four-second POSIX timeout of the version child returned 124 after writing its owned marker and producing no stdout. With only finite child dispatch made synchronous, the same child returned 0 in 66 milliseconds with the expected version output and marker.

**Root Cause**: The test executable dispatched asynchronous child work during module initialization and synchronously waited for it. The actual child stalled after its asynchronous marker write. This was a child harness execution defect, not evidence that k6 or the application exceeded a latency budget.

**Resolution**: `K6LoadTests` uses synchronous file/process work only for its finite module-initializer child dispatch. The parent `K6LoadRunner.RunOwnedProcessAsync` remains asynchronous, with its original deadlines, cancellation, process-tree termination and output draining. The exact closed commit subset rebuilt with zero warnings/errors and executed:

```bash
dotnet run --project tests/Event.Distributed.IntegrationTests/Event.Distributed.IntegrationTests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/K6Load*HarnessTests/*" --minimum-expected-tests 38 --progress off --maximum-parallel-tests 1
```

All 38 cases, including the eight real process controls, passed with zero skips in 5.211 seconds. The integrated checksum/finite-child commit is `31e897b75e`. Actual k6 workloads, application recovery and capacity measurements remain separate unexecuted profiles at this checkpoint.

**Why This Matters for Future Work**: When every process case times out but pure parsing cases pass, first run the finite child directly with a bounded timeout and an owned safe marker. That separates a broken child entry path from the parent's cancellation implementation without increasing deadlines or weakening cleanup.

**References**:

- `tests/Event.Distributed.IntegrationTests/K6LoadTests.cs`, `DispatchChild` and `RunChild`.
- `tests/Event.Distributed.IntegrationTests/K6LoadRunner.cs`, `RunOwnedProcessAsync`.
- `docs/internal/testing/LOAD_ASSURANCE.md`
- Commit `31e897b75e`; task scratch logs `load-child-before-sync.log`, `load-child-after-sync.log` and `load-harness-38-sync.log`.

**Promotion Consideration**:

- [x] Stays in the testing journal as a demonstrated process-harness failure and differential check.

---

[2026-10-23 Europe/Brussels] — Join the actual AppHost task before deleting owned stores

**Context**: Owned AppHost cancellation tests held a real `IHostedLifecycleService.StartingAsync` callback open while requesting shutdown through the pinned Aspire 13.4.6 testing facade.

**Symptom / Observation**: Shutdown reached the held callback's cancellation token, yet facade stop completion and service disposal could finish before the callback settled. A separate faulted task carrying `OperationCanceledException` was also incorrectly accepted as cancellation by an initial observer implementation.

**Root Cause**: The fixture treated completion of the testing facade's operation as evidence that the existing AppHost execution had settled. Catching an exception by type additionally confused a faulted task with one whose actual state was canceled. Neither assumption proves that application code has stopped using its stores.

**Resolution**: The owned AppHost reports its one existing `RunAsync` task to `TestingApplicationExecution`; it does not start another host operation. The fixture awaits that exact task before removing stores, including a built host that was never explicitly started through the fixture. Missing or duplicate observations fail closed, duplicate observation permanently invalidates completion, and a held task retains its owned root. Cancellation is accepted only when the observed task is actually canceled. Independent authority/cleanup reviews bind the final source; the observer four-case selection, Harness 34 and four actual lifecycle controls passed before integration in `a913977a22`. Full topology readiness remains a separate pending gate.

**Why This Matters for Future Work**: A stop request, cancellation signal or disposed service is not a join on the task still running application code. Cleanup must observe that specific task's completion and state. Retaining proven-owned stores on ambiguous completion is safer than deleting files under an unsettled application.

**References**:

- `src/Explore.AppHost/AppHost.cs`
- `src/Explore.AppHost/TestingApplicationExecution.cs`
- `tests/Event.Distributed.IntegrationTests/OwnedAppHostFixture.cs`
- `tests/Event.Distributed.IntegrationTests/AppHostRuntimeTests.Lifecycle.cs`
- `docs/internal/testing/DISTRIBUTED_ASSURANCE.md`
- Commit `a913977a22`.

**Promotion Consideration**:

- [x] The owned distributed guide already records the lifecycle contract; retain this observed failure and task-state distinction in the testing journal.

---

[2026-10-23 Europe/Brussels] — Reauthentication containers are not credential identity

**Context**: Native JWT/SQLite storage-configuration tests exercised the registered authentication pipeline and captured original-request authority through `StorageConfigurationAuthority`.

**Symptom / Observation**: Two successful real `AuthenticateAsync` calls returned different ticket wrappers while retaining the native principal, scheme and lifetime receipt. The original storage source rejected the valid request with `UnauthorizedAccessException`. A separate genuine `IClaimsTransformation` decorator invoked the real `AdminClaimsTransformation` and returned a fresh `ClaimsPrincipal` container over the same native identity objects; that legitimate container also failed the initial guard. Its precondition proved distinct containers with identical identity references before source capture.

**Root Cause**: The source treated authentication-result ticket/principal container reference equality as credential continuity. These wrappers can be recreated without changing the authenticated identities. The original request principal is a separate custody boundary and must still remain the captured object. Conversely, observing only the selected persistence tenant missed mutation of the distinct request tenant marker.

**Resolution**: Preserve original request/principal/services/command custody and compare the exact native identity and claim sequences, authentication scheme, issued/expiry properties and human lifetime receipt across reauthentication. Retain the persisted principal/support authority checks. Capture request tenant-marker presence and its nonempty typed Guid separately from the selected persistence tenant. This does not permit cloned identities, rewritten claims or a different request principal. The normal/fresh-container selection first produced one pass and one failure against the old container guard, then both named cases passed with zero skips in 36.882 seconds after the correction. The separately observed HTTP writer transaction-ordering failure remains open; these cases do not certify the whole storage HTTP profile.

The physically executed passing command was:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet tests/Event.API.IntegrationTests/bin/Release/net10.0/Event.API.IntegrationTests.dll --treenode-filter "/*/*/StorageProbeOriginalActionTests/NativeStorageConfigurationAcceptsReauthenticationAndRejectsChangedOriginalSources" --minimum-expected-tests 2 --progress off --maximum-parallel-tests 1 --report-trx --report-trx-filename storage-auth-principal-green.trx --results-directory "$TMPDIR/testing-assurance-modernization/continuation/storage-auth-principal-green-results"
```

**Why This Matters for Future Work**: Native authority tests should challenge both legitimate framework reconstruction and actual source replacement. A recreated result container is different from a changed authenticated identity. Keep request custody, credential identity, lifetime and persisted authority as explicit boundaries rather than binding them all to a wrapper object's allocation.

**References**:

- `src/Explore.Infrastructure/Services/StorageConfigurationAuthority.cs`
- `tests/Event.API.IntegrationTests/Authentication/StorageProbeOriginalActionTests.AuthenticationCustody.cs`
- `docs/internal/API.md`, Validated Human Credential Lifetime.
- `docs/public/documentation/readme/integrations-and-ai/storage.md`, Storage configuration authority.
- Candidate source SHA-256 `6f6d4f1e9646e6f08031d2b48eca82b83b4bdc4b0aa7e18b05048ce95ca3bbba`; named Green TRX SHA-256 `5b863984f580fdec13fe3cc7d3ddd0a0d851ec53284c399bc377677375e9ef79`.
- Storage-only correction commit `e324167a6eb68ad987923eddd81756fef758514a`; transaction-observation correction remains separate.

**Promotion Consideration**:

- [x] Retain this measured framework/container distinction and independent request-tenant custody lesson in the testing journal; the API/storage guides own the production contract.

---

[2026-10-31 Europe/Brussels] — Retired foreign volume paths are not owned custody

**Context**: The native assurance parent was qualifying the genuine managed-cleanup child under the `ci-cd-change` contract. The selected Docker Desktop inventory included unrelated historical containers that the workstream did not own.

**Symptom / Observation**: The configured-resource join failed before qualified inventory. A private read-only snapshot contained 37 containers; 15 named-volume mounts had an explicitly empty string `Source`, all on unrelated exited containers without assurance labels. Names, destinations and `RW` fields remained present. The intended host-free regression failed on accepting one such unrelated row beside an otherwise valid owned resource.

**Root Cause**: `TryReadConfiguredOwnedResources` parsed every mount with the strict owned-source contract before classifying the row's owner. Historical foreign volume-consumption evidence therefore had to establish the same canonical source path as an owned mount. Foreign named-volume conflicts actually depend on retained volume names; foreign bind conflicts still require canonical source paths and overlap checks.

**Resolution**: Commit `4759a7a51e7d8830ab0710b29be237d004bd5b02` classifies validated labels first and allows an explicitly empty named-volume source only for foreign rows with explicit string state `exited` or `dead`. It retains every mount for conflict checks. Owned sources and other shared-parser callers remain strict; missing, null, wrong-type, relative and empty bind sources remain refusals. No unrelated container or volume was removed.

The owning Release build passed with zero errors, and this exact selection passed 8/8 with zero skips in 19.578 seconds:

```bash
dotnet eng/release/tests/ISLAMU.ReleaseEngineering.Tests/bin/Release/net10.0/ISLAMU.ReleaseEngineering.Tests.dll --treenode-filter "/*/*/SecurityExecutionEvidenceParentModelTests/*" --minimum-expected-tests 8 --maximum-parallel-tests 1 --timeout 300s --report-trx --results-directory "$TMPDIR/pr79-assurance-intake/retired-foreign-volume-parent-green"
```

The subsequent native cleanup attempt failed earlier in daemon image acquisition and did not reach this repaired join. These results do not certify native fallback cleanup or candidate admission.

**Why This Matters for Future Work**: Distinguish foreign-conflict evidence from evidence granting owned-resource custody. Preserve conflict-relevant fields when accepting a legitimate historical shape; do not skip stopped rows, fabricate paths, prune somebody else's runtime, or relax every caller of a shared parser.

**References**:

- `eng/release/src/ISLAMU.ReleaseEngineering/SecurityExecutionEvidence.Execution.cs`, `TryReadConfiguredOwnedResources` and `TryReadRuntimeMounts`.
- `eng/release/tests/ISLAMU.ReleaseEngineering.Tests/SecurityExecutionEvidenceExecutionTests.cs`, `PrivateDeclarationRequiresExactOwnerResourceImageAndMountInventory`.
- `docs/internal/testing/DISTRIBUTED_ASSURANCE.md`, Controlled cleanup child.
- `docs/public/documentation/readme/contributing/distributed-testing.md`.
- Commit `4759a7a51e7d8830ab0710b29be237d004bd5b02`.

**Promotion Consideration**:

- [x] Keep the observed historical-container failure in this journal; the internal and public distributed guides already own the narrow parser contract.

---

[2026-10-31 Europe/Brussels] — Cached Desktop metadata does not prove engine readiness

**Context**: Native managed-cleanup qualification under `ci-cd-change` repeatedly stopped at image acquisition before child launch. Local Unix-peer tests passed, and instrumentation or a later independent client sometimes made the native sequence pass.

**Symptom / Observation**: The actual acquisition methods reported `selected_daemon_read_failed:3`. Version, info and container-list requests had succeeded. Socket-mode, fresh-connection and worker-scheduling experiments did not isolate a transport defect.

**Root Cause**: In the timestamp-correlated reproduction, the Docker Desktop proxy served the first three requests from cache while its VM was stopped. Image inventory started the VM at 16:40:19 UTC; the runtime reported the daemon ready at 16:40:31 UTC, after both five-second image requests expired. A later passing client therefore did not constitute a contemporaneous control for the cold engine.

**Resolution**: Restore the original asynchronous client and request deadlines; retain the independently proven handler-local trace-context isolation. Establish actual engine readiness with a separately bounded read-only uncached inventory request on the same selected socket. Do not change global settings, restart the backend, substitute endpoints or retry mutations. Archive rejected transport experiments and their failures instead of shipping them as a cure.

The owning Release build and all three real-peer privacy/cancellation cases passed. After the separate readiness operation returned HTTP 200, this original asynchronous acquisition selection passed 2/2 with zero failures or skips in 2.053 seconds, without diagnostic runtime overrides:

```bash
timeout --signal=INT --kill-after=5s 150s dotnet eng/release/tests/ISLAMU.ReleaseEngineering.Tests/bin/Release/net10.0/ISLAMU.ReleaseEngineering.Tests.dll --treenode-filter "/*/*/SecurityExecutionEvidenceDaemonTransportTests/SelectedSocketCompletes*AcquisitionSequence" --minimum-expected-tests 2 --maximum-parallel-tests 1 --timeout 60s --report-trx --results-directory "$TMPDIR/pr79-assurance-intake/daemon-restored-ready-native"
```

Genuine killed-child cleanup was still running when this finding was recorded. These transport results do not establish cleanup, resource custody or registered-lane admission, and the correlation does not classify every historical failure.

**Why This Matters for Future Work**: Correlate the selected runtime's actual startup state before rewriting an apparently stalled client. Cached metadata, instrumented passes and later probes can mask a cold-engine prerequisite; keep startup readiness distinct from bounded operational requests.

**References**:
- `docs/internal/testing/DISTRIBUTED_ASSURANCE.md`, Engine readiness before bounded daemon exchanges.
- `docs/public/documentation/readme/contributing/distributed-testing.md`.
- `eng/release/tests/ISLAMU.ReleaseEngineering.Tests/SecurityExecutionEvidenceDaemonTransportTests.cs`.
- PR79 task context and private `daemon-desktop-readiness-correlation.json`, which locates the actual native TRX and runtime-log timestamps.

**Promotion Consideration**:
- [x] Keep the reproduction in this journal; the paired distributed-testing guides own the operational prerequisite.

[2026-10-31 Europe/Brussels] — Green cleanup cases do not establish descendant custody

**Context**: The PR79 follow-up reproduced an exited load parent leaving a live descendant with inherited output pipes. The work used the approved test-suite and CI tooling contracts.

**Symptom / Observation**: The original runner skipped tree termination after parent exit and raised a drain `TimeoutException`. A proposed numeric process-group repair passed all 11 then-selected cases, but independent review still found session escape and an inspection-to-signal identity-reuse window. That Green run was rejected, not treated as containment proof.

**Root Cause**: Process identity checks and later numeric signalling are separate operations; adding another check does not make them atomic. Tests that only keep the parent and descendants in one session omit the boundary that the repair claims to protect. A separate readiness test also required processes to remain live after their deadline had correctly removed them.

**Resolution**: Commit `07004574d008312bb27b67fbbd821835c7c3866f` uses a dedicated native subreaper, exclusive waiting and pidfds acquired before reaping. Its protocol lease covers controller exit, and acceptance requires kernel `ECHILD` plus real output EOF. The paired guides own the operational contract and SIGKILL limitation. The corrected 16-case class includes actual parent exit, session escape, controller exit, unrelated-process preservation and event-controlled adapter failures. The owning Release build passed with 10 existing warnings; all 16 cases passed with no failures or skips in 7.722 seconds:

```bash
dotnet build tests/Event.Distributed.IntegrationTests/Event.Distributed.IntegrationTests.csproj --configuration Release --no-restore --verbosity quiet
timeout --signal=INT --kill-after=15s 150s dotnet tests/Event.Distributed.IntegrationTests/bin/Release/net10.0/Event.Distributed.IntegrationTests.dll --treenode-filter "/*/*/K6LoadProcessHarnessTests/*" --minimum-expected-tests 16 --maximum-parallel-tests 1 --timeout 120s --progress off --report-trx --show-stdout All --results-directory "$TMPDIR/pr79-assurance-intake/k6-native-owner-green"
```

These working-source lifecycle receipts do not qualify offered load, application capacity, container cleanup or final-candidate admission.

**Why This Matters for Future Work**: Name the lifetime and escape boundary before accepting a cleanup test result. Preserve a rejected Green experiment when adversarial review exposes a missing invariant; expand the native regression rather than weakening the ownership claim or repeatedly rerunning the same cases.

**References**:
- `eng/release/src/ISLAMU.ReleaseEngineering/LoadProcessOwner.cs:394`.
- `tests/Event.Distributed.IntegrationTests/K6LoadRunner.cs:1533`.
- `tests/Event.Distributed.IntegrationTests/K6LoadTests.cs:896`.
- `docs/internal/testing/DISTRIBUTED_ASSURANCE.md`, Load-process custody.
- Commit: `07004574d008312bb27b67fbbd821835c7c3866f`.

**Promotion Consideration**:
- [x] Stays in journal as the rejected-approach lesson; the existing paired guides own the implemented contract.

[2026-11-01 Europe/Brussels] — Temporary role grants need lifetime-owned revocations

**Context**: Native PostgreSQL privacy-assurance cases needed fixed table and projected-column permissions for their existing ordinary application purpose. The test-suite fixture retained its private-data denials and generated temporary logins.

**Symptom / Observation**: After adding those permissions, both settlement cases failed during disposal with `2BP01`: the temporary global role could not be dropped because objects depended on it. Both independent static reviews identified missing privilege revocation. An `await using` disposal exception could replace an earlier workflow exception, so this failure did not establish that the workflow body had succeeded.

**Root Cause**: The fixture's old cleanup revoked its previous mirror-table, eligibility-column and role-membership grants, but not the new direct table and column grants. The create and dispose paths no longer described the same privilege lifetime.

**Resolution**: Record exact inverse `REVOKE SELECT` and `REVOKE UPDATE(column)` statements alongside each fixed grant group, then execute those statements before the existing role removal. Resolve physical identifiers through EF metadata. Do not replace this with `DROP OWNED`, cascading object deletion or a database-wide privilege sweep. The owning build passed:

```bash
dotnet build tests/Event.Persistence.IntegrationTests/Event.Persistence.IntegrationTests.csproj --configuration Release --no-restore --verbosity quiet
```

The subsequent two-case native run reported no cleanup exception, but still failed both cases on the previously masked `NpgsqlRetryingExecutionStrategy`/manual-transaction conflict in recognition expiry. Its result was **0 passed, 2 failed**, not a successful settlement or whole-fixture qualification. The task ledger retains the exact native commands and all earlier failures.

The four newly affected forgery cases then passed on the current fixture: **4 passed, 0 failed or skipped**, in 21:02.716. Those cases include the private-read assertions and successful scope teardown. They do not qualify the two still-failing settlement cases.

```bash
timeout --signal=INT --kill-after=15s 1680s dotnet tests/Event.Persistence.IntegrationTests/bin/Release/net10.0/Event.Persistence.IntegrationTests.dll --treenode-filter "/*/*/PostgresSubjectPrivacyErasureAuthorityTests/ForgedPreparationAndMismatchedNativeTupleCannotErase" --minimum-expected-tests 4 --maximum-parallel-tests 1 --timeout 1620s --progress off --report-trx --results-directory "$TMPDIR/pr79-assurance-intake/privacy-fixture-forged-current"
```

**Why This Matters for Future Work**: A temporary database principal owns a privilege lifecycle as well as a login lifecycle. Keep each new permission and its inverse together, including column grants, and preserve the original body failure separately from teardown failure. Removing a cleanup error can reveal another defect; it is not evidence that the protected business operation completed.

**References**:
- `tests/Event.Persistence.IntegrationTests/Privacy/PostgresSubjectPrivacyErasureAuthorityTests.cs`, `OrdinaryLogins.CreateAsync` and `DisposeAsync`.
- `dev/active/pr79-testing-assurance-follow-up/pr79-testing-assurance-follow-up-tasks.md`, native privacy fixture qualification.
- Private native receipts: `privacy-fixture-key-native/` and `privacy-fixture-revoke-native/`.
- Commit: `9deb4a917815d3f7dbe41e2563744b93268e4662`.

**Promotion Consideration**:
- [x] Stays in the testing journal; this is an observed fixture-lifetime failure, not a new product authorization or transaction policy.

---

[2026-11-05 Europe/Brussels] — Test private listeners through real dual-stack sockets

**Context**: Split Blazor was running but its private readiness endpoint returned 404. Earlier synthetic listener tests supplied ordinary IPv4 connection metadata.

**Symptom / Observation**: Real dual-stack Kestrel reported the IPv4 loopback local address in IPv4-mapped IPv6 form. Direct `IPAddress.Equals` against configured `127.0.0.1` rejected the equivalent physical address.

**Root Cause**: Synthetic connection metadata omitted a representation produced by the real server socket. The access boundary was correct, but its address comparison assumed matching address families.

**Resolution**: Normalize only an IPv4-mapped physical local address before the existing exact private-address and local-port checks. Two real-socket cases passed for matching and different private addresses. Four existing host, wrong-port and liveness cases also passed:

```bash
dotnet run --project tests/Explore.Infrastructure.Tests/Explore.Infrastructure.Tests.csproj --configuration Release --no-restore -- --treenode-filter '/*/*/OperationalEndpointListenerTests/*' --minimum-expected-tests 2 --maximum-parallel-tests 1
dotnet run --project tests/Event.Standalone.IntegrationTests/Event.Standalone.IntegrationTests.csproj --configuration Release --no-restore -- --treenode-filter '/*/*/EffectiveHostSecurityTests/(PrivateIpv4ProbeRequiresDeclaredHostAndExactListener|OperationalReportsRequireTheActualPrivateListenerWhileLivenessHasNoBody)' --minimum-expected-tests 4 --maximum-parallel-tests 1
```

**Why This Matters for Future Work**: Real listener tests complement TestServer metadata tests. Normalize equivalent socket representations without substituting forwarded headers, relaxing the declared address, or accepting a public listener port.

**References**:
- `src/Explore.ServiceDefaults/OperationalEndpointAccess.cs:28`
- `tests/Explore.Infrastructure.Tests/Infrastructure/OperationalEndpointListenerTests.cs`
- `tests/Event.Standalone.IntegrationTests/EffectiveHostSecurityTests.cs`

**Promotion Consideration**:
- [x] Stays in the journal; the physical listener contract is documented in the security model.

---

[2026-11-05 Europe/Brussels] — Operational probes must retain their original listener

**Context**: Correcting mapped IPv4 comparison passed real-socket tests but did not qualify the full Split BFF pipeline.

**Symptom / Observation**: Temporary rejection-coordinate logging showed a configured private listener at `127.0.0.1:45293`, while health reached public `::1:40287`. Complete BFF host tests reproduced HTTPS redirects for health and metrics. Removing their first redirect exposed another: UI error-page re-execution redirected the guard's public-listener 404.

**Root Cause**: Generic browser middleware moved operational requests away from the physical connection their access policy needed to check. A handler-only wire test did not exercise HTTPS redirection or UI error rendering.

**Resolution**: Keep exact health/metrics requests out of HTTPS redirection and UI error-page re-execution, retaining the existing physical-listener guard. Preserve public UI HTTPS redirection. Remove temporary diagnostics. Five complete-host cases passed, covering private responses, public denial, parsed no-store policy and the ordinary public HTTPS control:

```bash
dotnet run --project tests/Explore.Blazor.IntegrationTests/Explore.Blazor.IntegrationTests.csproj --configuration Release --no-restore -- --treenode-filter '/*/*/BffOperationalListenerTests/*' --minimum-expected-tests 5 --maximum-parallel-tests 1
```

**Why This Matters for Future Work**: Readiness must not become a browser redirect or rendered UI error. Preserve health's 503 response and the listener guard's 404. Check the semantic no-store directive rather than rejecting additional no-cache/must-revalidate directives. These focused cases do not certify native startup.

**References**:
- `src/Explore.Blazor/Hosting/BlazorHostApplicationExtensions.cs`, `UseBlazorHostMiddlewareCore`
- `src/Explore.ServiceDefaults/OperationalEndpointAccess.cs`
- `tests/Explore.Blazor.IntegrationTests/Endpoints/BffOperationalListenerTests.cs`

**Promotion Consideration**:
- [x] Stays in the journal; security documentation records the operational response boundary.

---

[2026-11-12 Europe/Brussels] — Empirically calibrated TUnit concurrency, Postgres 1024 MiB floor, `/tmp` `tmpfs` trap, and multi-clone `BuildCheck` cache scoping

**Context**: Full in-tree implementation of `bounded-test-execution-and-resource-governance` across all 16 TUnit assemblies, 4 Testcontainers integration projects, `Directory.Build.props`, and `.agents/hooks/BuildCheck.cs` on a Linux workstation running `ISLAMU_EXECUTION_PROFILE=constrained`.

**Symptoms & Empirical Observations**:

1. **TUnit `4 * Environment.ProcessorCount` default**: Without `BoundedTestDiscoveryHook`, TUnit spawned unconstrained worker pools across test assemblies, while static `[assembly: ParallelLimiter<T>]` attributes ignored `--maximum-parallel-tests` overrides.
2. **PostgreSQL `512 MiB` OOM vs `1024 MiB` empirical floor**: Running `Event.Persistence.IntegrationTests` with `ContainerServiceRole.PostgreSql` capped at `512 MiB` (`task-465`) OOM-killed Postgres mid-`MigrateAsync()` (`PostgresEventCreationPublisherReadContract.ApplyAsync` threw `EndOfStreamException` after 34s). Raising the Postgres/PostGIS floor to `1024 MiB` allowed `PostgresModelConstraintApplierTests` (`2/2`) and `PostgreSqlDatabaseResetTests` container boot + `CreateIsolatedDatabaseAsync()` to complete reliably without OOM (`task-471`, `task-496`). Note that existing `RegistrationFinalizationEffectPersistenceTests`, `RegistrationConsentRecordPersistenceTests`, and `PostgreSqlDatabaseResetTests` fail identically to baseline with `InvalidOperationException: tenant_lease_not_bound` in `ExploreDbContext.RequireBoundTenantLease()` while proving shared-container reuse (`DROP DATABASE ... WITH (FORCE)` cleanup left zero orphan containers).
3. **Docker Desktop & Linux `/tmp` `tmpfs` trap**: On Linux hosts where `/tmp` is RAM-backed `tmpfs`, heavy builds and test dumps consume host RAM directly unless `TMPDIR` points to a canonical `0700` disk path (e.g., `$HOME/.cache/agent-tmp`); similarly Docker Desktop VMs enforce total VM RAM separately from host cgroups, requiring both `HostConfig.Memory` bounds and `MaximumParallelTests=1` for container lanes.
4. **`.claude/build-cache` cross-clone leak**: `.claude/build-cache/<session>/edited-files.log` contained historical absolute paths from another local clone (`/home/amir/ISLAMU/Github/islamu.ngo/...`). Without filtering `edited-files.log` paths against the active solution root (`FindSolutionRoot`), `BuildCheck.cs --dry-run` resolved `.csproj` files outside the active repository.

**Resolution**:

- Implemented `tests/Shared/Execution/TestExecutionProfile.cs` + `BoundedTestDiscoveryHook.cs` across all 16 TUnit projects (`TestExecutionProfileTests` `21/21` passed; `TestExecutionGovernanceArchitectureTests` `2/2` passed), deleted static limiters, and enforced `HostConfig.Memory` + `AssuranceOwnershipContext` reuse suppression via `ContainerResourceBounds.cs` (`ContainerResourceBoundsTests` `25/25` passed).
- Scoped `.agents/hooks/BuildCheck.cs` strictly to `rootDir` descendants in `FindOwningProject(...)`, gated `UseSharedCompilation=false` + `BuildInParallel=false` behind `ISLAMU_EXECUTION_PROFILE=constrained` in `Directory.Build.props`, and dropped bespoke wrapper shell scripts in favor of native SDK flags and env vars (`DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_GCConserveMemory=5`).

**References**:

- [ADR-bounded-test-execution-profiles](../../docs/internal/adr/ADR-bounded-test-execution-profiles.md)
- `tests/Shared/Execution/TestExecutionProfile.cs`, `tests/Shared/Execution/BoundedTestDiscoveryHook.cs`
- `tests/Shared/Containers/ContainerResourceBounds.cs`, `tests/Shared/Containers/TestcontainersBuilderExtensions.cs`
- `Directory.Build.props`, `.agents/hooks/BuildCheck.cs`
- Commits `6706f01fd2` (Phase 1), `a2d25a2d30` (Phase 2), `1bc067dac6` (Phase 3), `2337d3e9f7` (Phase 4).

**Promotion Consideration**:

- [x] Architectural invariants promoted to [ADR-bounded-test-execution-profiles](../../docs/internal/adr/ADR-bounded-test-execution-profiles.md), `AGENTS.md`, `docs/internal/TESTING.md`, `docs/internal/OPERATIONS.md`, and `docs/public/documentation/readme/contributing/local-development.md`.

---

[2026-12-08 Europe/Brussels] — Fail-fast CI and disabled caller inputs hid 7 weeks of test rot

**Context**: Investigating 497 failures in `Explore.Infrastructure.Tests` on `develop` and PRs #99/#100 during the `test-suite-restoration` (`PR-SUITE-TRUTH`) programme.

**Symptom / Observation**: Every PR and `develop` run after 2026-10-13 stopped in the first failing step of the single `build-and-test` job (initially a whitespace check, later `Explore.Infrastructure.Tests` failing with 497 errors in run 47654128938 / job 146096774123). All later fast-lane test steps (`Explore.Blazor.Client.Tests`, `Explore.Blazor.IntegrationTests`, `Event.Wire.Contracts.UnitTests`, `Event.Standalone.IntegrationTests`) were skipped without running, hiding 84 additional fast-lane failures and 6 real production defects (in storage upload/deletion/reconciliation, event-resource upload/settlement/heavy redaction, tenant lifecycle transitions, bootstrap provider validation ordering, moderation case concurrency stamp rotation, and BFF diagnostic log scope overwriting). Simultaneously, `.github/workflows/test.yml:117` passed `run-integration-tests: false`, keeping the PostgreSQL integration and database-provider matrix lanes out of every PR merge gate since 2026-04-25; on `develop` pushes, those jobs were also skipped because they depended on the failed fast job.

**Root Cause**: Two workflow-architecture gaps compounded: (1) a fail-fast single job caused the earliest failing step to short-circuit every downstream lane and omit its TRX evidence, while dependent integration/provider jobs waited on fast-lane pass instead of build success; (2) GitHub branch protection reports a skipped required job as success, and the required caller explicitly disabled `run-integration-tests` without an aggregate decider or per-lane `--minimum-expected-tests` floors. On top of that, 590 test sites hand-built `ExploreDbContext` and 246 files manually called `BindTenantLease()`, so routine production persistence hardening broke hundreds of unexecuted tests silently.

**Resolution**: Delivered `PR-SUITE-TRUTH` (`feat/test-suite-restoration-truth`, PR #101):
- Converted `.github/workflows/_build-test.yml` to fail-late post-build execution (`!cancelled() && steps.build.outcome == 'success'`), decoupled `integration-tests` and `database-provider-matrix` to depend on `needs.fast-tests.outputs.build-ok == 'true'`, added `--minimum-expected-tests` floors to every lane, and added an unconditional `if: always()` `required-check` (`Build & Test`) job driven by native C# commands `decide-required-check` (`095358e40d`) and `summarize-test-lanes` (`d336cdbaa4`, `19a6401631`), guarded by `EnforcementParityTests`.
- Introduced `tests/Event.Testing.Persistence` (`480c846d5b`, `7563d60006`) so tests clone production-migrated SQLite templates via serialized online backup and resolve contexts from `ConfigurePersistenceServices`; extended `Explore.AssuranceAudit` census ratchets (`INV-TEST-001`..`INV-TEST-004`) over `tests/` (`4236814c2b`) and wired quarantine into `eng/enforcement/temporaries.json` (`7b91bed59c`).
- Fixed all 6 uncovered production defects (storage enrollment gate `cb551d8ca9`, bootstrap provider validation order `9a6d57605e`, moderation case stamp rotation `74e222763d`, BFF diagnostic scope overwrite `18e32ef864` and `5c78b96356`, tenant lifecycle gate `2d313d5a03`, event-resource upload gate `c86d6dde62`), renamed the misleading portable moderation-recipe field `credentials` to `entitlementLifecycle` (`1cdb9b5b11`, a verifier false positive, not a defect), and greened every fast lane locally in Release: Architecture Governance 68/68, Architecture 794/794, Domain 4,318/4,318, Application 5,552/5,552, Infrastructure 3,126/3,126, Blazor Client 3,858/3,858, Blazor Integration 1,081/1,081, Wire Contracts 87/87, Generated Contracts 57/57, Diagnostic 68/68, Standalone 117/117, Distributed Harness 255/255, ReleaseEngineering 569/569; `census_within_ratchet: 8445`. Promoting integration and provider lanes into the required PR caller remains tracked for `PR-INTEGRATION-GREEN` Phase 5.

**Why This Matters for Future Work**: Never structure a multi-suite CI gate as a fail-fast step chain or allow a required check to succeed when a lane was skipped or ran zero tests. Always run independent lanes after a verified build, require explicit minimum test floors and TRX summaries, and enforce workflow/caller invariants with architecture parity tests (`EnforcementParityTests`) rather than manual vigilance.

**References**:
- `.github/workflows/_build-test.yml`
- `.github/workflows/test.yml`
- `eng/release/src/ISLAMU.ReleaseEngineering/RequiredCheckDecision.cs`
- `eng/release/src/ISLAMU.ReleaseEngineering/TestLaneSummary.cs`
- `tests/Event.Architecture.Tests/EnforcementParityTests.cs`
- `docs/internal/adr/ADR-test-quarantine-and-fail-late-ci.md`
- `docs/internal/CI_CD_GOVERNANCE.md`
- `docs/internal/TESTING.md`
- PR #101 (`095358e40d`..`7563d60006`)

**Promotion Consideration**:
- [x] Architectural decisions and CI invariants promoted to `docs/internal/adr/ADR-test-quarantine-and-fail-late-ci.md`, `docs/internal/CI_CD_GOVERNANCE.md`, `docs/internal/TESTING.md`, `.agents/contract/invariants.json` (`INV-TEST-001`..`INV-TEST-004`), and `tests/Event.Architecture.Tests/EnforcementParityTests.cs`.

---
