using Explore.AppHost;
using Aspire.Hosting.ApplicationModel;
using Event.Testing.Persistence;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Event.Distributed.IntegrationTests;

[Category("Distributed")]
public sealed partial class AppHostRuntimeTests
{
    [Test]
    public async Task ReplacementContainerInspectionRequiresExplicitPermissionAndMatchingIdentity()
    {
        var resource = new ContainerResource("session-authority");
        const string runId = "replacement-test";
        string image = new('b', 64);
        string originalId = new('a', 64);
        string replacementId = new('c', 64);
        var targets = new HashSet<string> { "/data" };
        string Inspection(string id, string owner, string resourceLabel, string volume) =>
            JsonSerializer.Serialize(new object[]
            {
                id, "/session-instance", "sha256:" + image,
                new Dictionary<string, string>
                {
                    ["islamu.assurance.owner"] = owner,
                    ["islamu.assurance.resource"] = resourceLabel
                },
                new[] { new { Type = "volume", Name = volume, Destination = "/data", RW = true } },
                true, 0
            });
        var empty = new HashSet<string>();
        bool originalValid = OwnedAppHostFixture.TryReadContainerIdentity([resource], resource,
            "session-instance", runId, image, targets, empty, empty,
            Inspection(originalId, runId, resource.Name, "session-data"), out var original, out _);
        await Assert.That(originalValid).IsTrue();

        bool Accept(string owner, string resourceLabel, string volume, bool permit, IReadOnlySet<string> initialIds) =>
            OwnedAppHostFixture.TryReadContainerIdentity([resource], resource, "session-instance", runId,
                image, targets, initialIds, empty, Inspection(replacementId, owner, resourceLabel, volume),
                out _, out _, original, permit);

        await Assert.That(Accept(runId, resource.Name, "session-data", true, empty)).IsTrue();
        await Assert.That(Accept(runId, resource.Name, "session-data", false, empty)).IsFalse();
        await Assert.That(Accept("foreign", resource.Name, "session-data", true, empty)).IsFalse();
        await Assert.That(Accept(runId, "foreign-resource", "session-data", true, empty)).IsFalse();
        await Assert.That(Accept(runId, resource.Name, "different-volume", true, empty)).IsFalse();
        await Assert.That(Accept(runId, resource.Name, "session-data", true, new HashSet<string> { replacementId })).IsFalse();
    }

    [Test]
    [Explicit]
    public async Task NativeVolumeConsumerInventoryUsesSelectedDaemonRuntimePaths()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        string absent = Guid.NewGuid().ToString("N");
        _ = await OwnedAppHostFixture.ReadVolumeConsumersAsync(
            "islamu-absent-" + absent, "/islamu-absent-" + absent,
            OwnedAppHostFixture.ReadRuntimeContainerInventoryAsync, deadline.Token);
    }

    [Test]
    public async Task VolumeConsumerInventoryRequiresCompleteBoundedHttpResponse()
    {
        foreach (var response in new (HttpStatusCode Status, bool Range, bool Oversized, bool Accepted)[]
        {
            (HttpStatusCode.OK, false, false, true),
            (HttpStatusCode.PartialContent, false, false, false),
            (HttpStatusCode.Found, false, false, false),
            (HttpStatusCode.NoContent, false, false, false),
            (HttpStatusCode.OK, true, false, false),
            (HttpStatusCode.OK, false, true, false)
        })
        {
            using var handler = new VolumeInventoryResponseHandler(response.Status, response.Range, response.Oversized);
            using var client = new HttpClient(handler, disposeHandler: false);
            string? inventory = null;
            Exception? failure = null;
            try { inventory = await OwnedAppHostFixture.ReadRuntimeContainerInventoryAsync(client, CancellationToken.None); }
            catch (Exception exception) { failure = exception; }
            if (response.Accepted)
            {
                await Assert.That(failure).IsNull();
                await Assert.That(inventory).IsEqualTo("[]");
            }
            else
            {
                await Assert.That(inventory).IsNull();
                await Assert.That(failure is InvalidOperationException or HttpRequestException).IsTrue();
            }
        }
    }

    private sealed class VolumeInventoryResponseHandler(HttpStatusCode status, bool range, bool oversized) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get || request.RequestUri?.PathAndQuery != "/v1.40/containers/json?all=true")
                throw new InvalidOperationException("test_runtime_inventory_request_invalid");
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(oversized ? new string(' ', 4 * 1024 * 1024 + 1) : "[]")
            };
            if (range) response.Content.Headers.ContentRange = new(0, 1, 4);
            return Task.FromResult(response);
        }
    }

    [Test]
    public async Task ManagedResourcePidRequiresExactResourceInstanceAndTypedProperty()
    {
        var selected = new ProjectResource("explore-api");
        var foreign = new ProjectResource("explore-api");
        bool Accepted(IResource resource, string? instance, ImmutableArray<ResourcePropertySnapshot> properties) =>
            OwnedAppHostFixture.ManagedResourceLaunchObservation.TryGetPid([selected], resource, instance, properties, out int pid)
                && pid == 37;
        await Assert.That(Accepted(selected, "owned-instance", [new("executable.pid", 37)])).IsTrue();
        await Assert.That(Accepted(foreign, "owned-instance", [new("executable.pid", 37)])).IsFalse();
        await Assert.That(Accepted(selected, null, [new("executable.pid", 37)])).IsFalse();
        foreach (object value in new object[] { "37", 37L, 0, -1, new ThrowOnShapeFormatting() })
            await Assert.That(Accepted(selected, "owned-instance", [new("executable.pid", value)])).IsFalse();
        await Assert.That(Accepted(selected, "owned-instance", [new("executable.pid", 37) { IsSensitive = true }])).IsFalse();
        await Assert.That(Accepted(selected, "owned-instance", [new("executable.pid", 37), new("executable.pid", 37)])).IsFalse();
        await Assert.That(Accepted(selected, "owned-instance", [new("pid", 37)])).IsFalse();
    }

    [Test]
    public async Task ManagedEntryUsesOnlyClosedObservedArgumentSlots()
    {
        string root = Path.GetFullPath(Path.GetTempPath());
        string entry = Path.Combine(root, "managed-entry.dll");
        string executable = Path.Combine(root, "dotnet");
        await Assert.That(OwnedAppHostFixture.ManagedResourceLaunchObservation.ParseManagedEntry(
            $"dotnet\0{entry}\0application-argument.dll\0", root, executable) == entry).IsTrue();
        await Assert.That(OwnedAppHostFixture.ManagedResourceLaunchObservation.ParseManagedEntry(
            "dotnet\0exec\0managed-entry.dll\0", root, executable) == entry).IsTrue();
        foreach (string command in new[]
        {
            "dotnet\0--depsfile\0other.dll\0managed-entry.dll\0",
            "dotnet\0exec\0--runtimeconfig\0other.json\0managed-entry.dll\0",
            "dotnet\0run\0--project\0managed-entry.dll\0", "apphost\0managed-entry.dll\0",
            "dotnet\0\0managed-entry.dll\0", "dotnet\0exec\0\0managed-entry.dll\0",
            "dotnet\0managed-entry.dll", "dotnet\0exec\0"
        })
            await Assert.That(() => OwnedAppHostFixture.ManagedResourceLaunchObservation.ParseManagedEntry(command, root, executable))
                .Throws<InvalidOperationException>();
        await Assert.That(() => OwnedAppHostFixture.ManagedResourceLaunchObservation.ParseManagedEntry(
            "dotnet\0managed-entry.dll\0", root, Path.Combine(root, "foreign-host"))).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ManagedProcessJoinCalibratesLiveParentAndRejectsIdentityReplacement()
    {
        await Assert.That(OperatingSystem.IsLinux()).IsTrue();
        if (!OperatingSystem.IsLinux()) return;
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        OwnedAppHostFixture.ManagedProcessInputs observed;
        string stage = "identity";
        try
        {
            var current = await OwnedAppHostFixture.ManagedResourceLaunchObservation.ReadIdentityAsync(Environment.ProcessId, token);
            stage = "inputs";
            observed = await OwnedAppHostFixture.ManagedResourceLaunchObservation.ReadProcessInputsAsync(Environment.ProcessId, current.Parent, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            string reason = OwnedAppHostFixture.ManagedResourceLaunchObservation.FailureReason(exception);
            throw new InvalidOperationException($"test_managed_process_calibration_failed:{stage}:{reason}");
        }
        await Assert.That(observed.Ancestry.Length == 2 && observed.Ancestry[0].Pid == Environment.ProcessId
            && observed.Entry == System.Reflection.Assembly.GetEntryAssembly()?.Location && observed.Files.Length == 4).IsTrue();
        var identity = observed.Ancestry[0];
        await Assert.That(OwnedAppHostFixture.ManagedResourceLaunchObservation.SameAncestry(
            [identity with { State = 'R' }], [identity with { State = 'S' }])).IsTrue();
        foreach (var replacement in new[]
        {
            identity with { Start = identity.Start + 1 }, identity with { Parent = identity.Parent + 1 },
            identity with { User = identity.User + 1 }, identity with { Session = identity.Session + 1 },
            identity with { Group = identity.Group + 1 }, identity with { State = 'Z' }
        })
            await Assert.That(OwnedAppHostFixture.ManagedResourceLaunchObservation.SameAncestry([identity], [replacement])).IsFalse();
        foreach (var replacement in new[]
        {
            observed with { Executable = observed.Executable + "-replaced" },
            observed with { WorkingDirectory = observed.WorkingDirectory + "-replaced" },
            observed with { Entry = observed.Entry + "-replaced" },
            observed with { Files = [observed.Files[0] with { LastWriteUtcTicks = observed.Files[0].LastWriteUtcTicks + 1 }, .. observed.Files.Skip(1)] }
        })
            await Assert.That(OwnedAppHostFixture.ManagedResourceLaunchObservation.SameProcessInputs(observed, replacement)).IsFalse();
        await Assert.That(async () => await OwnedAppHostFixture.ManagedResourceLaunchObservation.ReadProcessInputsAsync(
            Environment.ProcessId, Environment.ProcessId, token)).Throws<InvalidOperationException>();
        await Assert.That(async () => await OwnedAppHostFixture.ManagedResourceLaunchObservation.ReadProcessInputsAsync(
            observed.Ancestry[0].Parent, Environment.ProcessId, token)).Throws<InvalidOperationException>();
        await Assert.That(async () => await OwnedAppHostFixture.ManagedResourceLaunchObservation.ReadProcessInputsAsync(
            int.MaxValue, Environment.ProcessId, token)).Throws<IOException>();
    }

    [Test]
    public async Task ManagedFileBracketRejectsSameBytesWithChangedModificationStamp()
    {
        await using var owner = new OwnedAppHostFixture("Split");
        string path = Path.Combine(owner.Root, "managed-input.bin");
        await File.WriteAllBytesAsync(path, RandomNumberGenerator.GetBytes(64));
        var before = await OwnedAppHostFixture.ManagedResourceLaunchObservation.HashInputAsync(path, "entry", "before", CancellationToken.None);
        File.SetLastWriteTimeUtc(path, new DateTime(before.LastWriteUtcTicks, DateTimeKind.Utc).AddSeconds(10));
        var after = await OwnedAppHostFixture.ManagedResourceLaunchObservation.HashInputAsync(path, "entry", "after", CancellationToken.None);
        await Assert.That(before.Bytes == after.Bytes && before.Sha256 == after.Sha256 && before != after).IsTrue();
        var missing = await Assert.That(async () => await OwnedAppHostFixture.ManagedResourceLaunchObservation.HashInputAsync(
            Path.Combine(owner.Root, "missing.bin"), "deps", "before", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(missing!.Message == "test_managed_input_invalid:deps:before:missing:file:0").IsTrue();
        string fileLink = Path.Combine(owner.Root, "linked-input.bin");
        File.CreateSymbolicLink(fileLink, path);
        var linked = await Assert.That(async () => await OwnedAppHostFixture.ManagedResourceLaunchObservation.HashInputAsync(
            fileLink, "entry", "after", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(linked!.Message == "test_managed_input_invalid:entry:after:link:file:0").IsTrue();
        string directoryLink = Path.Combine(owner.Root, "linked-directory");
        Directory.CreateSymbolicLink(directoryLink, owner.Root);
        var ancestor = await Assert.That(async () => await OwnedAppHostFixture.ManagedResourceLaunchObservation.HashInputAsync(
            Path.Combine(directoryLink, "managed-input.bin"), "runtimeconfig", "before", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(ancestor!.Message == "test_managed_input_invalid:runtimeconfig:before:link:ancestor:1").IsTrue();
    }

    [Test]
    public async Task ManagedObserverArmsBeforeSynchronousStartFailureAndJoinsShutdown()
    {
        using var startup = new CancellationTokenSource();
        var primary = new InvalidOperationException("test_managed_start_failed");
        bool armed = false, joined = false, stopped = false, firstFailureObserved = false;
        async Task Observe(CancellationToken token)
        {
            armed = true;
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            finally { joined = true; }
        }
        var failure = await Assert.That(async () => await OwnedAppHostFixture.RunObservedStartupAsync(Observe,
            _ => { if (!armed) throw new InvalidOperationException("test_observer_not_armed"); throw primary; },
            _ => Task.CompletedTask, () => stopped = true,
            (phase, reason, requested) => firstFailureObserved = phase == "application_start_call"
                && reason == "guard_unclassified" && !requested && !stopped && !startup.IsCancellationRequested,
            startup)).Throws<InvalidOperationException>();
        await Assert.That(ReferenceEquals(failure, primary) && joined && stopped && firstFailureObserved
            && startup.IsCancellationRequested).IsTrue();
        foreach (bool cancelCaller in new[] { false, true })
        {
            using var caller = new CancellationTokenSource();
            using var independent = new CancellationTokenSource();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
            var cancellation = new OperationCanceledException(cancelCaller ? linked.Token : independent.Token);
            var releaseObserver = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool sampledBeforeStop = false, cancellationStopped = false;
            var canceled = await Assert.That(async () => await OwnedAppHostFixture.RunObservedStartupAsync(
                async token =>
                {
                    try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    { await releaseObserver.Task; throw; }
                }, _ => Task.CompletedTask,
                async _ =>
                {
                    if (cancelCaller) await caller.CancelAsync();
                    else await independent.CancelAsync();
                    throw cancellation;
                }, () => { cancellationStopped = true; releaseObserver.TrySetResult(); },
                (phase, reason, requested) => sampledBeforeStop = phase == "readiness_wait"
                    && reason == (cancelCaller ? "canceled_linked" : "canceled_other")
                    && requested == cancelCaller && caller.IsCancellationRequested == cancelCaller
                    && !cancellationStopped,
                linked)).Throws<OperationCanceledException>();
            await Assert.That(ReferenceEquals(canceled, cancellation) && sampledBeforeStop
                && cancellationStopped && linked.IsCancellationRequested).IsTrue();
        }
    }

    [Test]
    public async Task ManagedObserverRetainsPrimaryIndependentFaultAndCancellationCallbackFailure()
    {
        using var startup = new CancellationTokenSource();
        var primary = new InvalidOperationException("test_managed_start_failed");
        var observerFailure = new InvalidOperationException("test_managed_observer_failed");
        var cancellationFailure = new InvalidOperationException("test_managed_cancellation_failed");
        var diagnosticFailure = new InvalidOperationException("test_managed_diagnostic_failed");
        var proofFailure = new InvalidOperationException("test_resource_cleanup_proof_failed");
        using var registration = startup.Token.Register(() => throw cancellationFailure);
        bool joined = false, stopped = false, proofPrecededStop = false;
        async Task Observe(CancellationToken token)
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw observerFailure; }
            finally { joined = true; }
        }
        var failure = await Assert.That(async () => await OwnedAppHostFixture.RunObservedStartupAsync(Observe,
            _ => throw primary, _ => Task.CompletedTask, () => stopped = true,
            (_, _, _) => throw diagnosticFailure, startup, beforeStop: () =>
            {
                proofPrecededStop = !stopped;
                return Task.FromException(proofFailure);
            })).Throws<AggregateException>();
        var causes = failure!.Flatten().InnerExceptions;
        await Assert.That(joined && stopped && proofPrecededStop && causes.Any(item => ReferenceEquals(item, primary))
            && causes.Any(item => ReferenceEquals(item, observerFailure))
            && causes.Any(item => ReferenceEquals(item, cancellationFailure))
            && causes.Any(item => ReferenceEquals(item, diagnosticFailure))
            && causes.Any(item => ReferenceEquals(item, proofFailure))).IsTrue();
        string sentinel = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var knownDenial = new InvalidOperationException("test_resource_container_identity_unknown:postgres:candidate-unproved");
        var unknownDenial = new InvalidOperationException(sentinel);
        var original = new AggregateException(knownDenial, unknownDenial);
        var denials = new[]
        {
            new OwnedAppHostFixture.CleanupProofDenial("postgres", "completed-proof", knownDenial, true),
            new OwnedAppHostFixture.CleanupProofDenial(sentinel, sentinel, unknownDenial, false)
        };
        var closed = OwnedAppHostFixture.CreateCleanupProofFailure(new HashSet<string> { "postgres" }, denials,
            true, TaskStatus.Faulted, original);
        await Assert.That(ReferenceEquals(closed.InnerException, original)
            && original.InnerExceptions.Any(item => ReferenceEquals(item, knownDenial))
            && original.InnerExceptions.Any(item => ReferenceEquals(item, unknownDenial))
            && closed.Message.StartsWith("test_resource_cleanup_proof_incomplete:budget=1:observer=faulted:", StringComparison.Ordinal)
            && closed.Message.Contains("postgres/completed-proof/identity-candidate-unproved/model-equal=1", StringComparison.Ordinal)
            && closed.Message.Contains("unknown/unknown/guard-unknown/model-equal=0", StringComparison.Ordinal)
            && !closed.Message.Contains(sentinel, StringComparison.Ordinal)).IsTrue();
        var bounded = OwnedAppHostFixture.CreateCleanupProofFailure(new HashSet<string> { "postgres" },
            Enumerable.Repeat(denials[0], 17).ToArray(), false, TaskStatus.WaitingForActivation, original);
        await Assert.That(bounded.Message.EndsWith(":omitted=1", StringComparison.Ordinal)
            && bounded.Message.Split("postgres/completed-proof/identity-candidate-unproved/model-equal=1", StringSplitOptions.None).Length == 17
            && bounded.Message.Length < 4096 && ReferenceEquals(bounded.InnerException, original)).IsTrue();

        var resource = new ContainerResource("postgres");
        var absent = OwnedAppHostFixture.ClassifyContainerInspection(resource, "observed-instance", 1, "no such container");
        var available = OwnedAppHostFixture.ClassifyContainerInspection(resource, "observed-instance", 0, "no such container");
        await Assert.That(absent.Outcome == OwnedAppHostFixture.ContainerInspectionOutcome.Absent
            && available.Outcome == OwnedAppHostFixture.ContainerInspectionOutcome.Available).IsTrue();
        var inspectionFailure = await Assert.That(() =>
        {
            _ = OwnedAppHostFixture.ClassifyContainerInspection(resource, "observed-instance", 1, "permission denied");
        }).Throws<InvalidOperationException>();
        await Assert.That(inspectionFailure!.Message).IsEqualTo("test_resource_container_identity_unknown:postgres:native-inspection");

        var consumerReadFailures = await VerifyCompleteConsumerReobservationAsync(sentinel);
        Exception bulkInspectionFailure = consumerReadFailures[0];

        string initialId = new('a', 64), extraId = new('b', 64);
        var baseline = (Containers: (IReadOnlySet<string>)new HashSet<string> { initialId },
            Volumes: (IReadOnlySet<string>)new HashSet<string> { "existing-volume" });
        var equalInventory = new OwnedAppHostFixture.CleanupInventory(0, initialId, 0, "existing-volume");
        var extraContainer = equalInventory with { Containers = initialId + "\n" + extraId };
        var originalGuard = new InvalidOperationException("test_resource_container_identity_unknown:postgres:owner-label");
        (IResource Resource, string Instance)[] exactJoin = [(resource, "observed-instance")];
        (IResource Resource, string Instance)[] wrongInstance = [(resource, "other-instance")];
        (IResource Resource, string Instance)[] wrongReference = [(new ContainerResource("postgres"), "observed-instance")];
        (string Name, OwnedAppHostFixture.CleanupInventory First, OwnedAppHostFixture.CleanupInventory Second,
            bool Nonterminal, Exception? Original, OwnedAppHostFixture.ContainerInspectionObservation? Inspection,
            (IResource Resource, string Instance)[] Joined)[] scenarios =
        [
            ("equal", equalInventory, equalInventory, false, null, absent, []),
            ("container-status", equalInventory with { ContainerExitCode = 1 }, equalInventory, false, null, absent, []),
            ("volume-status", equalInventory with { VolumeExitCode = 1 }, equalInventory, false, null, absent, []),
            ("container-format", equalInventory with { Containers = "invalid" }, equalInventory, false, null, absent, []),
            ("volume-format", equalInventory with { Volumes = "invalid/name" }, equalInventory, false, null, absent, []),
            ("container-duplicate", equalInventory with { Containers = initialId + "\n" + initialId }, equalInventory, false, null, absent, []),
            ("volume-duplicate", equalInventory with { Volumes = "existing-volume\nexisting-volume" }, equalInventory, false, null, absent, []),
            ("container-extra", extraContainer, equalInventory, false, null, absent, []),
            ("container-missing", equalInventory with { Containers = "" }, equalInventory, false, null, absent, []),
            ("volume-extra", equalInventory with { Volumes = "existing-volume\nnew-volume" }, equalInventory, false, null, absent, []),
            ("volume-missing", equalInventory with { Volumes = "" }, equalInventory, false, null, absent, []),
            ("repeat-drift", equalInventory, extraContainer, false, null, absent, []),
            ("nonterminal", equalInventory, equalInventory, true, null, absent, []),
            ("original-guard", equalInventory, equalInventory, false, originalGuard, absent, []),
            ("bulk-inspection-guard", equalInventory, equalInventory, false,
                bulkInspectionFailure ?? throw new InvalidOperationException("test_bulk_inspection_guard_missing"), absent, []),
            ("earlier-capture-guard", equalInventory, equalInventory, false, null, absent, []),
            ("available-unproved", equalInventory, equalInventory, false, null, available, []),
            ("unattempted", equalInventory, equalInventory, false, null, null, []),
            ("wrong-cached-instance", extraContainer, extraContainer, false, null, absent, wrongInstance),
            ("wrong-cached-reference", extraContainer, extraContainer, false, null, absent, wrongReference),
            ("later-join-neighbour", extraContainer, extraContainer, false, null, absent, exactJoin),
            ("proven-neighbour", extraContainer, extraContainer, false, null, available, exactJoin)
        ];
        foreach (var scenario in scenarios.Concat(consumerReadFailures.Select((failure, index) =>
            (Name: "consumer-read-" + index, First: equalInventory, Second: equalInventory,
                Nonterminal: false, Original: (Exception?)failure,
                Inspection: (OwnedAppHostFixture.ContainerInspectionObservation?)absent,
                Joined: Array.Empty<(IResource Resource, string Instance)>()))))
        {
            string runId = Guid.NewGuid().ToString("N");
            string root = Path.Combine(Path.GetTempPath(), "islamu-assurance", runId);
            Directory.CreateDirectory(root);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var marker = new FileStream(Path.Combine(root, TestingResourceIsolation.MarkerName), options))
                marker.Write(System.Text.Encoding.UTF8.GetBytes(runId));
            var unfinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var retainedProofFailures = new OwnedAppHostFixture.CleanupProofFailures();
            Exception? earlierCaptureFailure = null;
            if (scenario.Name == "earlier-capture-guard")
            {
                try { retainedProofFailures.ClassifyInspection(resource, "observed-instance", 1, "permission denied"); }
                catch (InvalidOperationException exception) { earlierCaptureFailure = exception; }
                var later = retainedProofFailures.ClassifyInspection(resource, "observed-instance", 1, "no such container");
                await Assert.That(earlierCaptureFailure is not null
                    && later.Outcome == OwnedAppHostFixture.ContainerInspectionOutcome.Absent).IsTrue();
            }
            int reads = 0;
            Task<OwnedAppHostFixture.CleanupInventory> ReadInventory(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(++reads == 1 ? scenario.First : scenario.Second);
            }
            try
            {
                Exception? releaseFailure = null;
                try
                {
                    await OwnedAppHostFixture.ReleaseCleanupRootAsync(runId, root,
                        [scenario.Nonterminal ? unfinished.Task : Task.CompletedTask],
                        scenario.Original is { } preserved ? [preserved] : [], retainedProofFailures,
                        [(resource, "observed-instance")], scenario.Inspection is { } attempted ? [attempted] : [],
                        scenario.Joined, baseline, ReadInventory, CancellationToken.None);
                }
                catch (Exception exception) { releaseFailure = exception; }
                bool rejected = scenario.Name is not ("equal" or "later-join-neighbour" or "proven-neighbour");
                if (rejected)
                {
                    if (releaseFailure is not AggregateException retained || !Directory.Exists(root))
                        throw new InvalidOperationException("test_cleanup_absence_refusal_missing:" + scenario.Name, releaseFailure);
                    await Assert.That(scenario.Original is null
                        || retained.InnerExceptions.Any(item => ReferenceEquals(item, scenario.Original))).IsTrue();
                    await Assert.That(earlierCaptureFailure is null
                        || retained.Flatten().InnerExceptions.Any(item => ReferenceEquals(item, earlierCaptureFailure))).IsTrue();
                }
                else
                {
                    if (releaseFailure is not null || Directory.Exists(root))
                        throw new InvalidOperationException("test_cleanup_absence_release_missing:" + scenario.Name, releaseFailure);
                    await Assert.That(scenario.Name == "equal" ? reads == 2 : reads == 0).IsTrue();
                }
            }
            finally
            {
                unfinished.TrySetResult();
                if (Directory.Exists(root))
                {
                    new TestingResourceIsolation(runId, root).VerifyOwnership();
                    Directory.Delete(root, recursive: true);
                }
            }
        }
    }

    private static async Task<Exception[]> VerifyCompleteConsumerReobservationAsync(string sentinel)
    {
        string own = new('a', 64), neighbour = new('b', 64), added = new('c', 64);
        const string volume = "probe-volume", mountpoint = "/native/owned-volume";
        var failures = new List<Exception>();
        object named = new { Type = "volume", Name = volume, Source = "" };
        object unrelated = new { Type = "volume", Name = "other-volume" };
        string Row(string id, params object[] mounts) => JsonSerializer.Serialize(new { Id = id, Mounts = mounts });
        string Inventory(params string[] rows) => "[" + string.Join(',', rows) + "]";

        async Task<Exception?> ExerciseAsync(string name, string[]? expectedConsumers, bool foreign,
            params object[] observations)
        {
            var pending = new Queue<object>(observations);
            bool invalidRequest = false;
            Task<string> ReadAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (!pending.TryDequeue(out var observation))
                {
                    invalidRequest = true;
                    throw new InvalidOperationException("test_consumer_control_unexpected_request");
                }
                return observation is Exception original
                    ? Task.FromException<string>(original) : Task.FromResult((string)observation);
            }
            string[]? consumers = null;
            Exception? failure = null;
            try { consumers = await OwnedAppHostFixture.ReadVolumeConsumersAsync(volume, mountpoint, ReadAsync, CancellationToken.None); }
            catch (Exception exception) { failure = exception; }
            if (invalidRequest) throw new InvalidOperationException("test_consumer_control_protocol_invalid:" + name, failure);
            if (expectedConsumers is null)
            {
                if (failure is null) throw new InvalidOperationException("test_consumer_control_refusal_missing:" + name);
                failures.Add(failure);
                return failure;
            }
            if (failure is not null) throw new InvalidOperationException("test_consumer_control_proof_missing:" + name, failure);
            var complete = consumers ?? throw new InvalidOperationException("test_consumer_control_result_missing:" + name);
            await Assert.That(complete.ToHashSet(StringComparer.Ordinal).SetEquals(expectedConsumers)).IsTrue();
            if (foreign)
            {
                var refused = await Assert.That(() => OwnedAppHostFixture.RequireExclusiveVolumeConsumer(own, complete))
                    .Throws<InvalidOperationException>();
                await Assert.That(refused!.Message).IsEqualTo("test_resource_foreign_container");
                failures.Add(refused);
            }
            return null;
        }

        await ExerciseAsync("stable", [own], false, Inventory(Row(own, named)), Inventory(Row(own, named)));
        await ExerciseAsync("empty", [], false, Inventory(), Inventory());
        foreach (object mount in new object[] { named,
            new { Type = "bind", Source = mountpoint }, new { Type = "bind", Source = "/native" },
            new { Type = "bind", Source = mountpoint + "/child" } })
        {
            string rows = Inventory(Row(own, unrelated), Row(added, mount));
            await ExerciseAsync("successful-result-new-consumer", [added], true,
                Inventory(Row(own, unrelated)), rows, rows, rows);
            await ExerciseAsync("same-membership-new-mount", [added], true,
                Inventory(Row(added, unrelated)), Inventory(Row(added, mount)));
        }
        await ExerciseAsync("transient-then-stable", [own], false,
            Inventory(Row(own, named)), Inventory(Row(neighbour, named)),
            Inventory(Row(own, named)), Inventory(Row(own, named)));
        var driftObservations = Enumerable.Range(0, OwnedAppHostFixture.VolumeConsumerInventoryAttempts)
            .SelectMany(attempt => new object[]
            {
                Inventory(Row(attempt % 2 == 0 ? own : neighbour)),
                Inventory(Row(attempt % 2 == 0 ? neighbour : added))
            }).ToArray();
        await ExerciseAsync("repeated-drift", null, false, driftObservations);
        foreach (string malformed in new[] { "{}", "[", sentinel, Inventory(Row(own), Row(own)),
            Inventory(Row("invalid")), "[{\"Id\":\"" + own + "\",\"Mounts\":[],\"Mounts\":[]}]" })
        {
            var failure = await ExerciseAsync("incomplete-inventory", null, false, malformed);
            await Assert.That(failure!.Message.Contains(sentinel, StringComparison.Ordinal)).IsFalse();
        }
        foreach (object malformed in new object[] { 42, new { Type = (string?)null }, new { Type = "unknown" },
            new { Type = "npipe", Source = "/native" }, new { Type = "volume" }, new { Type = "volume", Name = (string?)null },
            new { Type = "volume", Name = "" }, new { Type = "volume", Name = "invalid/name" }, new { Type = "bind" },
            new { Type = "bind", Source = (string?)null }, new { Type = "bind", Source = "relative" },
            new { Type = "tmpfs" }, new { Type = "tmpfs", Source = mountpoint },
            new { Type = "tmpfs", Source = "", Name = volume } })
            await ExerciseAsync("malformed-mount", null, false, Inventory(Row(own, malformed)));
        string nonconsumers = Inventory(Row(own, unrelated,
            new { Type = "bind", Source = "/native/owned-volumes" }, new { Type = "tmpfs", Source = "" }));
        await ExerciseAsync("valid-nonconsumers", [], false, nonconsumers, nonconsumers);
        var fatal = new InvalidOperationException("test_consumer_original_failure");
        var preserved = await ExerciseAsync("fatal-after-transient", null, false,
            Inventory(Row(own)), Inventory(Row(neighbour)), fatal);
        await Assert.That(preserved is AggregateException aggregate
            && aggregate.Flatten().InnerExceptions.Any(item => ReferenceEquals(item, fatal))
            && aggregate.Flatten().InnerExceptions.Any(item => item.Message ==
                "test_resource_volume_consumers_unknown:stage=inventory-bracket:reason=membership-changed")).IsTrue();
        var canceled = new OperationCanceledException("test_consumer_budget_canceled", new CancellationToken(true));
        var cancellation = await ExerciseAsync("canceled-read", null, false, canceled);
        await Assert.That(ReferenceEquals(cancellation, canceled)).IsTrue();
        return [.. failures];
    }

    [Test]
    public async Task ManagedObserverStopsAfterIndependentFinalizationFailures()
    {
        foreach (bool callbackFault in new[] { false, true })
        {
            using var startup = new CancellationTokenSource();
            using var independent = new CancellationTokenSource();
            await independent.CancelAsync();
            var callbackFailure = new InvalidOperationException("test_managed_final_callback_failure");
            var stopFailure = new InvalidOperationException("test_managed_final_stop_failure");
            using var registration = callbackFault ? startup.Token.Register(() => throw callbackFailure) : default;
            bool stopped = false, ready = false, finalizationObserved = false;
            async Task Observe(CancellationToken token)
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested && !callbackFault)
                { throw new OperationCanceledException("test_managed_independent_cancellation", independent.Token); }
            }
            var failure = await Assert.That(async () => await OwnedAppHostFixture.RunObservedStartupAsync(
                Observe,
                _ => Task.CompletedTask, _ => { ready = true; return Task.CompletedTask; },
                () =>
                {
                    if (stopped) throw new InvalidOperationException("test_managed_duplicate_stop");
                    stopped = true;
                    throw stopFailure;
                },
                (phase, reason, requested) => finalizationObserved = requested && ready && !stopped
                    && (callbackFault ? phase == "cancellation_callbacks" : phase == "observer_join"
                        && reason == "canceled_other"),
                startup)).Throws<AggregateException>();
            var causes = failure!.Flatten().InnerExceptions;
            await Assert.That(ready && stopped && finalizationObserved
                && causes.Any(item => ReferenceEquals(item, stopFailure))
                && (callbackFault ? causes.Any(item => ReferenceEquals(item, callbackFailure))
                    : causes.OfType<OperationCanceledException>().Any(item => item.CancellationToken == independent.Token))
                && causes.All(item => item.Message != "test_managed_duplicate_stop")).IsTrue();
        }
    }

    [Test]
    public async Task ManagedLaunchHintsRemainPrivateExclusiveAndUnattested()
    {
        var owner = new OwnedAppHostFixture("Split");
        CancellationTokenSource? readerLifetimeDependency = null;
        bool readerDependenciesSettled = true;
        var controlFailures = new List<Exception>();
        var selected = new ProjectResource("explore-api");
        var selectedContainer = new ContainerResource("postgres");
        var observation = new OwnedAppHostFixture.ManagedResourceLaunchObservation([selected, selectedContainer], owner.RunId, owner.Root);
        string retained = Path.Combine(Path.GetTempPath(), $"islamu-assurance-managed-launches-{owner.RunId}");
        try
        {
            await observation.CaptureAsync(selected, "owned-instance", [new("executable.pid", Environment.ProcessId)], CancellationToken.None);
            string[] hints = Directory.GetFiles(owner.Root, "managed-launch-*.json");
            await Assert.That(hints.Length == 1 && observation.Rows.Single().Inputs is null
                && observation.Rows.Single().Diagnostic == "managed_launch_inputs_unavailable:process_not_owned").IsTrue();
            string canary = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            string unknownReason = OwnedAppHostFixture.ManagedResourceLaunchObservation.FailureReason(
                new InvalidOperationException(canary));
            observation.RecordStartupFailure("readiness_wait", unknownReason, false, true, false);
            if (OperatingSystem.IsLinux())
                await Assert.That(File.GetUnixFileMode(hints[0]) == (UnixFileMode.UserRead | UnixFileMode.UserWrite)).IsTrue();
            var readerLifetime = new CancellationTokenSource();
            readerLifetimeDependency = readerLifetime;
            using var startupLifetime = new CancellationTokenSource();
            using var lifecycleDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var readerArmed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var laterIncarnation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var laterPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var initialHint = observation.Rows.Single();
            ulong laterStart = initialHint.Start == 1 ? 2UL : 1UL;
            async Task ObserveLifetimeAsync()
            {
                readerArmed.TrySetResult();
                await laterIncarnation.Task.WaitAsync(readerLifetime.Token);
                // A controlled incarnation token exercises publication; this is not a kernel PID-reuse claim.
                await observation.PublishObservedIncarnationAsync(selected, initialHint.InstanceSha256,
                    initialHint.Pid, laterStart, initialHint.Diagnostic, null, readerLifetime.Token);
                await observation.PublishObservedIncarnationAsync(selected, initialHint.InstanceSha256,
                    initialHint.Pid, laterStart, initialHint.Diagnostic, null, readerLifetime.Token);
                laterPublished.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, readerLifetime.Token);
            }
            readerDependenciesSettled = false;
            Task lifetimeReader = ObserveLifetimeAsync();
            bool readerSurvivedReadiness = false, laterCaptured = false;
            var lifecycleFailures = new List<Exception>();
            try
            {
                await OwnedAppHostFixture.RunObservedStartupAsync(token => lifetimeReader.WaitAsync(token),
                    _ => Task.CompletedTask, _ => readerArmed.Task, () => { }, (_, _, _) => { }, startupLifetime);
                readerSurvivedReadiness = startupLifetime.IsCancellationRequested && !lifetimeReader.IsCompleted;
                laterIncarnation.TrySetResult();
                await laterPublished.Task.WaitAsync(lifecycleDeadline.Token);
                laterCaptured = observation.Rows.Count == 2
                    && observation.Rows.Any(row => row.Start == laterStart)
                    && Directory.GetFiles(owner.Root, "managed-launch-*.json").Length == 2;
            }
            catch (Exception lifecycleFailure) { lifecycleFailures.Add(lifecycleFailure); }
            Task readerCancellation = readerLifetime.CancelAsync();
            using var settlementDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await OwnedAppHostFixture.JoinManagedObservationAsync(lifetimeReader, readerCancellation,
                    null, readerLifetime.Token, settlementDeadline.Token);
            }
            catch (Exception settlementFailure) { lifecycleFailures.Add(settlementFailure); }
            readerDependenciesSettled = lifetimeReader.IsCompleted && readerCancellation.IsCompleted;
            if (lifecycleFailures.Count != 0) throw new AggregateException(lifecycleFailures);
            await Assert.That(readerSurvivedReadiness && laterCaptured && lifetimeReader.IsCanceled
                && readerCancellation.IsCompletedSuccessfully).IsTrue()
                .Because("Managed publication survives readiness and settles before terminal retention.");

            var retainedStartup = new InvalidOperationException("test_managed_retained_startup_failure");
            var laterFailure = new InvalidOperationException("test_managed_later_reader_failure");
            var cancelFailure = new InvalidOperationException("test_managed_reader_cancellation_failure");
            await OwnedAppHostFixture.JoinManagedObservationAsync(Task.FromException(retainedStartup),
                Task.CompletedTask, retainedStartup, CancellationToken.None, lifecycleDeadline.Token);
            var joinedFailure = await Assert.That(() => OwnedAppHostFixture.JoinManagedObservationAsync(
                Task.FromException(new AggregateException(retainedStartup, laterFailure)),
                Task.FromException(cancelFailure), retainedStartup, CancellationToken.None,
                lifecycleDeadline.Token)).Throws<AggregateException>();
            var joinedCauses = joinedFailure!.Flatten().InnerExceptions;
            await Assert.That(joinedCauses.Count == 2 && joinedCauses.Any(error => ReferenceEquals(error, laterFailure))
                && joinedCauses.Any(error => ReferenceEquals(error, cancelFailure))).IsTrue();
            using var expiredSettlement = new CancellationTokenSource();
            await expiredSettlement.CancelAsync();
            var pendingReader = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var incomplete = await Assert.That(() => OwnedAppHostFixture.JoinManagedObservationAsync(
                pendingReader.Task, Task.CompletedTask, null, CancellationToken.None,
                expiredSettlement.Token)).Throws<OperationCanceledException>();
            await Assert.That(!pendingReader.Task.IsCompleted
                && incomplete!.CancellationToken == expiredSettlement.Token).IsTrue();
            // Compose the native parser and publication contracts without claiming actual daemon creation.
            string inspection = JsonSerializer.Serialize(new object[]
            {
                new string('a', 64), "/owned-container-instance", "sha256:" + new string('b', 64),
                new Dictionary<string, string>
                {
                    ["islamu.assurance.owner"] = owner.RunId,
                    ["islamu.assurance.resource"] = selectedContainer.Name
                },
                Array.Empty<object>(), true, 0
            });
            bool parsed = OwnedAppHostFixture.TryReadContainerIdentity([selectedContainer], selectedContainer,
                "owned-container-instance", owner.RunId, new string('b', 64), new HashSet<string>(),
                new HashSet<string>(), new HashSet<string>(), inspection, out var capturedIdentity, out string reason);
            await Assert.That(parsed).IsTrue().Because(reason);
            var containerIdentity = capturedIdentity!;
            await Task.WhenAll(observation.PublishContainerAsync(containerIdentity, CancellationToken.None),
                observation.PublishContainerAsync(containerIdentity, CancellationToken.None));
            await Assert.That(async () => await observation.PublishContainerAsync(containerIdentity with
            { Resource = new ContainerResource(selectedContainer.Name) }, CancellationToken.None)).Throws<InvalidOperationException>();
            await Assert.That(async () => await observation.PublishContainerAsync(containerIdentity with
            { Image = new string('c', 64) }, CancellationToken.None)).Throws<InvalidOperationException>();
            string containerLead = Directory.GetFiles(owner.Root, "managed-launch-container-*.json").Single();
            using (var associationDocument = JsonDocument.Parse(await File.ReadAllBytesAsync(containerLead)))
            {
                var association = associationDocument.RootElement.GetProperty("Container");
                string? instanceDigest = association.GetProperty("InstanceSha256").GetString();
                await Assert.That(observation.ContainerRows.Count == 1 && observation.Rows.Count == 2
                    && associationDocument.RootElement.EnumerateObject().Count() == 3
                    && association.EnumerateObject().Count() == 5
                    && association.GetProperty("Resource").GetString() == selectedContainer.Name
                    && association.GetProperty("ContainerId").GetString() == containerIdentity.Id
                    && association.GetProperty("ImageId").GetString() == "sha256:" + containerIdentity.Image
                    && association.GetProperty("Present").GetBoolean()
                    && instanceDigest is { Length: 64 }
                    && instanceDigest.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
                    && string.Equals(instanceDigest,
                        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(containerIdentity.Instance))),
                        StringComparison.OrdinalIgnoreCase)).IsTrue();
            }
            Task firstRetention = observation.RetainOnceAsync(CancellationToken.None);
            Task secondRetention = observation.RetainOnceAsync(CancellationToken.None);
            await Assert.That(ReferenceEquals(firstRetention, secondRetention)).IsTrue();
            await Task.WhenAll(firstRetention, secondRetention);
            await observation.PublishContainerAsync(containerIdentity, CancellationToken.None);
            await Assert.That(async () => await observation.PublishContainerAsync(containerIdentity with
            { Id = new string('d', 64) }, CancellationToken.None)).Throws<InvalidOperationException>();
            string summary = Path.Combine(retained, "managed-launches.json");
            byte[] original = await File.ReadAllBytesAsync(summary);
            var primary = new InvalidOperationException("test_managed_health_failure");
            var failure = await Assert.That(async () => await OwnedAppHostFixture.RetainManagedLaunchEvidenceAsync(
                observation, primary, CancellationToken.None)).Throws<AggregateException>();
            await Assert.That(failure!.InnerExceptions.Any(exception => ReferenceEquals(exception, primary))
                && failure.InnerExceptions.Any(exception => exception.Message == "test_managed_launch_destination_exists")).IsTrue();
            byte[] retainedBytes = await File.ReadAllBytesAsync(summary);
            await Assert.That(original.SequenceEqual(retainedBytes)).IsTrue();
            using var document = JsonDocument.Parse(original);
            await Assert.That(document.RootElement.GetProperty("LaunchInputs").GetString() == "not-attested"
                && document.RootElement.GetProperty("HostContentRoot").GetString() == "unknown"
                && document.RootElement.GetProperty("ContainerRows").GetArrayLength() == 1
                && document.RootElement.GetProperty("ExpectedResources").EnumerateArray()
                    .Select(item => item.GetString()).SequenceEqual(new[] { selected.Name })
                && document.RootElement.GetProperty("StartupFailureDiagnostic").GetString()
                    == "readiness_wait:guard_unclassified:linked=0:caller=1:fixture=0"
                && !System.Text.Encoding.UTF8.GetString(original).Contains(canary, StringComparison.Ordinal)).IsTrue();
            await observation.RetainOnceAsync(CancellationToken.None);
            byte[] repeatedRetention = await File.ReadAllBytesAsync(summary);
            await Assert.That(original.SequenceEqual(repeatedRetention)).IsTrue();

            var rejected = new OwnedAppHostFixture.ManagedResourceLaunchObservation([selected], owner.RunId, owner.Root);
            Task rejectedWrite = rejected.RetainOnceAsync(CancellationToken.None);
            var rejectedFailure = await Assert.That(async () => await rejectedWrite).Throws<InvalidOperationException>();
            Task repeatedFailure = rejected.RetainOnceAsync(CancellationToken.None);
            await Assert.That(ReferenceEquals(rejectedWrite, repeatedFailure)
                && rejectedFailure!.Message == "test_managed_launch_destination_exists").IsTrue();
            await Assert.That(async () => await repeatedFailure).Throws<InvalidOperationException>();

            var failedOwner = new OwnedAppHostFixture("Split");
            var bodyFailure = new InvalidOperationException("test_managed_completion_primary");
            string failedMarker = Path.Combine(failedOwner.Root, TestingResourceIsolation.MarkerName);
            var completionControlFailures = new List<Exception>();
            Exception? expectedDisposalFailure = null;
            try
            {
                var completionFailure = await Assert.That(() => failedOwner.CompleteManagedLaunchObservationAsync(
                    bodyFailure, CancellationToken.None)).Throws<AggregateException>();
                await Assert.That(completionFailure!.Flatten().InnerExceptions
                    .Any(error => ReferenceEquals(error, bodyFailure))).IsTrue();
                await Assert.That(() => failedOwner.StartAsync(CancellationToken.None))
                    .Throws<ObjectDisposedException>();
                File.Delete(failedMarker);
                var disposalFailure = await Assert.That(async () => await failedOwner.DisposeAsync())
                    .Throws<AggregateException>();
                expectedDisposalFailure = disposalFailure;
                await Assert.That(disposalFailure!.Flatten().InnerExceptions
                    .Any(error => ReferenceEquals(error, bodyFailure))
                    && disposalFailure.Flatten().InnerExceptions.Any(error => error is InvalidOperationException
                    { Message: "test_resource_marker_invalid" })
                    && Directory.Exists(failedOwner.Root)).IsTrue();
            }
            catch (Exception controlFailure) { completionControlFailures.Add(controlFailure); }
            finally
            {
                try { await failedOwner.DisposeAsync(); }
                catch (Exception cleanupFailure) when (ReferenceEquals(cleanupFailure, expectedDisposalFailure)) { }
                catch (Exception cleanupFailure) { completionControlFailures.Add(cleanupFailure); }
                try
                {
                    if (Directory.Exists(failedOwner.Root))
                    {
                        if (!File.Exists(failedMarker))
                        {
                            var markerOptions = new FileStreamOptions
                            { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                            if (!OperatingSystem.IsWindows())
                                markerOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                            using var marker = new FileStream(failedMarker, markerOptions);
                            marker.Write(System.Text.Encoding.UTF8.GetBytes(failedOwner.RunId));
                        }
                        new TestingResourceIsolation(failedOwner.RunId, failedOwner.Root).VerifyOwnership();
                        Directory.Delete(failedOwner.Root, recursive: true);
                    }
                }
                catch (Exception controlCleanupFailure) { completionControlFailures.Add(controlCleanupFailure); }
            }
            if (completionControlFailures.Count != 0) throw new AggregateException(completionControlFailures);

            string endpoint = "unix://" + Path.Combine(Path.GetTempPath(), "unused-direct-witness.sock");
            await Assert.That(async () => await DirectContainerCreationObservation.BeginAsync(
                "docker-wait", owner.RunId, null, endpoint, CancellationToken.None)).Throws<InvalidOperationException>();
            var direct = await DirectContainerCreationObservation.BeginAsync(
                "docker-wait", owner.RunId, owner.Root, endpoint, CancellationToken.None);
            try
            {
                await direct.RecordDockerProcessAsync(Environment.ProcessId, CancellationToken.None);
                string dockerToolPath = Directory.GetFiles(owner.Root, "managed-launch-tool-docker-*.json").Single();
                using (var toolDocument = JsonDocument.Parse(await File.ReadAllBytesAsync(dockerToolPath)))
                {
                    var tool = toolDocument.RootElement.GetProperty("Tool");
                    var actualIdentity = await OwnedAppHostFixture.ManagedResourceLaunchObservation.ReadIdentityAsync(
                        Environment.ProcessId, CancellationToken.None);
                    await Assert.That(toolDocument.RootElement.EnumerateObject().Count() == 3
                        && tool.EnumerateObject().Count() == 5 && tool.GetProperty("Role").GetString() == "docker"
                        && tool.GetProperty("CreatorPid").GetInt32() == Environment.ProcessId
                        && tool.GetProperty("Pid").GetInt32() == actualIdentity.Pid
                        && tool.GetProperty("Start").GetUInt64() == actualIdentity.Start
                        && tool.GetProperty("ExpectedExecutable").ValueKind == JsonValueKind.Null).IsTrue();
                }
                await using (var browserLead = await DirectContainerCreationObservation.RecordBrowserToolAsync(
                    owner.RunId, owner.Root, endpoint, CancellationToken.None))
                {
                    string path = Directory.GetFiles(owner.Root, "managed-launch-tool-browser-*.json").Single();
                    using var toolDocument = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
                    var tool = toolDocument.RootElement.GetProperty("Tool");
                    await Assert.That(browserLead is not null && tool.EnumerateObject().Count() == 5
                        && tool.GetProperty("Role").GetString() == "browser"
                        && tool.GetProperty("CreatorPid").GetInt32() == Environment.ProcessId
                        && tool.GetProperty("Pid").ValueKind == JsonValueKind.Null
                        && tool.GetProperty("Start").ValueKind == JsonValueKind.Null
                        && tool.GetProperty("ExpectedExecutable").ValueKind == JsonValueKind.Null).IsTrue();
                }
                string declarationPath = Directory.GetFiles(owner.Root, "direct-container-*-declaration.json").Single();
                byte[] declaration = await File.ReadAllBytesAsync(declarationPath);
                using var declarationDocument = JsonDocument.Parse(declaration);
                string creationId = declarationDocument.RootElement.GetProperty("CreationId").GetString()!;
                await Assert.That(declarationDocument.RootElement.EnumerateObject().Count() == 6
                    && declarationDocument.RootElement.GetProperty("Schema").GetInt32() == 1
                    && declarationDocument.RootElement.GetProperty("RunId").GetString() == owner.RunId
                    && Guid.TryParseExact(creationId, "N", out _) && creationId[12] == '7').IsTrue();
                await Assert.That(() => DirectContainerCreationObservation.RequireCreatedId(1, new string('a', 64)))
                    .Throws<InvalidOperationException>();
                await Assert.That(() => DirectContainerCreationObservation.RequireCreatedId(0, "ambiguous"))
                    .Throws<InvalidOperationException>();
                // This synthetic receipt exercises file custody; it is not native creation evidence.
                await direct.RecordCreatedAsync(0, new string('a', 64), CancellationToken.None);
                string createdPath = Directory.GetFiles(owner.Root, "direct-container-*-created-*.json").Single();
                byte[] created = await File.ReadAllBytesAsync(createdPath);
                using var createdDocument = JsonDocument.Parse(created);
                string? declarationDigest = createdDocument.RootElement.GetProperty("DeclarationSha256").GetString();
                await Assert.That(declarationDigest is { Length: 64 }
                    && declarationDigest.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
                    && string.Equals(declarationDigest, Convert.ToHexString(SHA256.HashData(declaration)), StringComparison.OrdinalIgnoreCase)
                    && createdDocument.RootElement.EnumerateObject().Count() == 8
                    && createdDocument.RootElement.GetProperty("CreationId").GetString() == creationId
                    && createdDocument.RootElement.GetProperty("CreatorPid").GetInt32() == Environment.ProcessId
                    && createdDocument.RootElement.GetProperty("Resource").GetString() == "docker-wait").IsTrue();
                if (OperatingSystem.IsLinux())
                    await Assert.That(File.GetUnixFileMode(declarationPath) == (UnixFileMode.UserRead | UnixFileMode.UserWrite)
                        && File.GetUnixFileMode(createdPath) == (UnixFileMode.UserRead | UnixFileMode.UserWrite)).IsTrue();
                await Assert.That(async () => await direct.RecordCreatedAsync(0, new string('b', 64), CancellationToken.None))
                    .Throws<InvalidOperationException>();
                byte[] retainedDeclaration = await File.ReadAllBytesAsync(declarationPath);
                byte[] retainedCreated = await File.ReadAllBytesAsync(createdPath);
                await Assert.That(declaration.SequenceEqual(retainedDeclaration)
                    && created.SequenceEqual(retainedCreated)).IsTrue();
            }
            finally { await direct.DisposeAsync(); }
            await direct.DisposeAsync();
            await Assert.That(async () => await direct.RecordCreatedAsync(0, new string('b', 64), CancellationToken.None))
                .Throws<InvalidOperationException>();
        }
        catch (Exception controlFailure) { controlFailures.Add(controlFailure); }
        finally
        {
            // A nonterminal controlled publisher retains its CTS/root for the finite native process boundary.
            if (readerDependenciesSettled)
            {
                try { readerLifetimeDependency?.Dispose(); }
                catch (Exception cleanupFailure) { controlFailures.Add(cleanupFailure); }
                try { if (Directory.Exists(retained)) Directory.Delete(retained, recursive: true); }
                catch (Exception cleanupFailure) { controlFailures.Add(cleanupFailure); }
                try { await owner.DisposeAsync(); }
                catch (Exception cleanupFailure) { controlFailures.Add(cleanupFailure); }
            }
        }
        if (controlFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(controlFailures[0]).Throw();
        if (controlFailures.Count > 1) throw new AggregateException(controlFailures);
    }


    private sealed class ThrowOnShapeFormatting
    {
        public override string ToString() => throw new InvalidOperationException("test_shape_value_was_formatted");
    }

    internal sealed class DirectContainerCreationObservation : IAsyncDisposable
    {
        private static readonly SemaphoreSlim Publication = new(1, 1);
        internal static string ImageReference => PostgreSqlTestImage.Reference;
        private readonly Event.Testing.AssuranceOwnershipContext context;
        private readonly string resource;
        private readonly string creationId = Guid.CreateVersion7().ToString("N");
        private FileStream? declaration;
        private FileStream? created;
        private FileStream? dockerTool;
        private string declarationSha256 = string.Empty;
        private bool disposed;

        private DirectContainerCreationObservation(Event.Testing.AssuranceOwnershipContext context, string resource)
        {
            this.context = context;
            this.resource = resource;
        }

        internal static Task<DirectContainerCreationObservation> BeginAsync(string resource, CancellationToken token) =>
            BeginAsync(resource, Environment.GetEnvironmentVariable("ISLAMU_TEST_RUN_ID"),
                Environment.GetEnvironmentVariable("ISLAMU_TEST_ROOT"), Environment.GetEnvironmentVariable("DOCKER_HOST"), token);

        internal static async Task<DirectContainerCreationObservation> BeginAsync(string resource,
            string? runId, string? root, string? dockerHost, CancellationToken token)
        {
            if (resource is not ("docker-wait" or "foreign-volume-named" or "foreign-volume-bind")
                || string.IsNullOrEmpty(TestContext.Current?.Metadata.TestDetails.Identity.TestId))
                throw new InvalidOperationException("test_creation_resource_invalid");
            var context = await Event.Testing.AssuranceOwnershipContext.ValidateAssuranceContextAsync(
                runId, root, Path.GetTempPath(), dockerHost)
                ?? throw new InvalidOperationException("test_creation_owner_required");
            await Publication.WaitAsync(token);
            try
            {
                if (Directory.EnumerateFiles(context.Root, "*-container-*-declaration.json").Take(65).Count() >= 64)
                    throw new InvalidOperationException("test_creation_observation_limit");
                var observation = new DirectContainerCreationObservation(context, resource);
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Schema = 1,
                    RunId = context.Owner,
                    CreatorPid = Environment.ProcessId,
                    CreationId = observation.creationId,
                    Resource = resource,
                    ImageReference
                });
                observation.declarationSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                observation.declaration = await observation.WriteRecordAsync("declaration", bytes, token);
                return observation;
            }
            finally { Publication.Release(); }
        }

        internal static string RequireCreatedId(int exitCode, string output)
        {
            string id = output.Trim();
            if (exitCode != 0 || id.Length != 64 || id.Any(character => character is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
                throw new InvalidOperationException("test_creation_identity_unavailable");
            return id;
        }

        internal async Task RecordCreatedAsync(int exitCode, string containerId, CancellationToken token)
        {
            containerId = RequireCreatedId(exitCode, containerId);
            await Publication.WaitAsync(token);
            try
            {
                if (disposed || declaration is null) throw new InvalidOperationException("test_creation_observation_closed");
                if (created is not null) throw new InvalidOperationException("test_creation_identity_duplicate");
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Schema = 1,
                    RunId = context.Owner,
                    CreatorPid = Environment.ProcessId,
                    CreationId = creationId,
                    Resource = resource,
                    ImageReference,
                    ContainerId = containerId,
                    DeclarationSha256 = declarationSha256
                });
                created = await WriteRecordAsync($"created-{containerId}", bytes, token);
            }
            finally { Publication.Release(); }
        }

        internal async Task RecordDockerProcessAsync(int pid, CancellationToken token)
        {
            var before = await OwnedAppHostFixture.ManagedResourceLaunchObservation.ReadIdentityAsync(pid, token);
            if (before.Start == 0 || before.State is 'Z' or 'X')
                throw new InvalidOperationException("test_tool_process_unavailable");
            await Publication.WaitAsync(token);
            try
            {
                if (disposed || dockerTool is not null) throw new InvalidOperationException("test_tool_observation_closed");
                dockerTool = await WriteToolAsync(context, "docker", pid, before.Start, null, token);
            }
            finally { Publication.Release(); }
        }

        internal static Task<FileStream?> RecordBrowserToolAsync(CancellationToken token) =>
            RecordBrowserToolAsync(Environment.GetEnvironmentVariable("ISLAMU_TEST_RUN_ID"),
                Environment.GetEnvironmentVariable("ISLAMU_TEST_ROOT"), Environment.GetEnvironmentVariable("DOCKER_HOST"), token);

        internal static async Task<FileStream?> RecordBrowserToolAsync(string? runId, string? root,
            string? dockerHost, CancellationToken token)
        {
            var context = await Event.Testing.AssuranceOwnershipContext.ValidateAssuranceContextAsync(
                runId, root, Path.GetTempPath(), dockerHost);
            if (context is null) return null;
            await Publication.WaitAsync(token);
            try { return await WriteToolAsync(context, "browser", null, null, null, token); }
            finally { Publication.Release(); }
        }

        private static Task<FileStream> WriteToolAsync(Event.Testing.AssuranceOwnershipContext context, string role,
            int? pid, ulong? start, string? executable, CancellationToken token)
        {
            if (Directory.EnumerateFiles(context.Root, "managed-launch-tool-*.json").Take(65).Count() >= 64)
                throw new InvalidOperationException("test_tool_observation_limit");
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema = 1,
                RunId = context.Owner,
                Tool = new { Role = role, CreatorPid = Environment.ProcessId, Pid = pid, Start = start, ExpectedExecutable = executable }
            });
            string name = $"managed-launch-tool-{role}-{Environment.ProcessId}-{Guid.CreateVersion7():N}.json";
            return WritePrivateRecordAsync(context, name, bytes, token);
        }

        private Task<FileStream> WriteRecordAsync(string stage, byte[] bytes, CancellationToken token) =>
            WritePrivateRecordAsync(context, $"direct-container-{resource}-{creationId}-{stage}.json", bytes, token);

        private static async Task<FileStream> WritePrivateRecordAsync(Event.Testing.AssuranceOwnershipContext context,
            string name, byte[] bytes, CancellationToken token)
        {
            if (!OperatingSystem.IsLinux() || bytes.Length is < 1 or > 8192)
                throw new InvalidOperationException("test_creation_observation_invalid");
            await VerifyRootAsync(context);
            string pending = Path.Combine(context.Root, "." + name + ".pending");
            string final = Path.Combine(context.Root, name);
            FileStream? output = null;
            try
            {
                output = new FileStream(pending, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.Read,
                    Options = FileOptions.Asynchronous | FileOptions.WriteThrough,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                });
                await output.WriteAsync(bytes, token);
                await output.FlushAsync(token);
                output.Flush(flushToDisk: true);
                output.Position = 0;
                byte[] readback = new byte[bytes.Length];
                await output.ReadExactlyAsync(readback, token);
                if (!bytes.AsSpan().SequenceEqual(readback)) throw new InvalidOperationException("test_creation_observation_invalid");
                File.Move(pending, final, overwrite: false);
                var info = new FileInfo(final);
                if (info.LinkTarget is not null || info.Length != bytes.Length
                    || (info.Attributes & FileAttributes.ReparsePoint) != 0
                    || File.GetUnixFileMode(final) != (UnixFileMode.UserRead | UnixFileMode.UserWrite))
                    throw new InvalidOperationException("test_creation_observation_invalid");
                await VerifyRootAsync(context);
                return output;
            }
            catch (Exception failure)
            {
                try { if (output is not null) await output.DisposeAsync(); }
                catch (Exception closing) { throw new AggregateException(failure, closing); }
                throw;
            }
        }

        private static async Task VerifyRootAsync(Event.Testing.AssuranceOwnershipContext context)
        {
            if (await Event.Testing.AssuranceOwnershipContext.ValidateAssuranceOwnershipAsync(
                context.Owner, context.Root, Path.GetTempPath()) != context.Owner)
                throw new InvalidOperationException("test_creation_observation_invalid");
        }

        public async ValueTask DisposeAsync()
        {
            await Publication.WaitAsync();
            try
            {
                if (disposed) return;
                disposed = true;
                var failures = new List<Exception>();
                foreach (var stream in new[] { dockerTool, created, declaration })
                {
                    try { if (stream is not null) await stream.DisposeAsync(); }
                    catch (Exception failure) { failures.Add(failure); }
                }
                if (failures.Count != 0) throw new AggregateException(failures);
            }
            finally { Publication.Release(); }
        }
    }

    [Test]
    public async Task CancelledDockerWaitReapsItsChildAndPreservesTheContainer()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var observation = await DirectContainerCreationObservation.BeginAsync("docker-wait", deadline.Token);
        string? container = null;
        var failures = new List<Exception>();
        try
        {
            Exception? toolFailure = null;
            try
            {
                var creation = await OwnedAppHostFixture.RunDockerAsync(["run", "--pull=never", "--detach", "--entrypoint", "sleep",
                    DirectContainerCreationObservation.ImageReference, "600"], deadline.Token, async pid =>
                    {
                        try { await observation.RecordDockerProcessAsync(pid, deadline.Token); }
                        catch (Exception toolObservationFailure) { toolFailure = toolObservationFailure; }
                    });
                container = DirectContainerCreationObservation.RequireCreatedId(creation.ExitCode, creation.Output);
                await observation.RecordCreatedAsync(creation.ExitCode, container, deadline.Token);
            }
            catch (Exception creationFailure) when (toolFailure is not null)
            { throw new AggregateException(toolFailure, creationFailure); }
            if (toolFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(toolFailure).Throw();
            using var cancellation = new CancellationTokenSource();
            Process? child = null;
            try
            {
                Task waiting = OwnedAppHostFixture.RunDockerAsync(["wait", container], cancellation.Token,
                    id => { child = Process.GetProcessById(id); return Task.CompletedTask; });
                cancellation.Cancel();
                await Assert.That(async () => await waiting).Throws<OperationCanceledException>();
                await Assert.That(child!.WaitForExit(0)).IsTrue();
            }
            finally { child?.Dispose(); }
            var retained = await OwnedAppHostFixture.RunDockerAsync(["inspect", "--format", "{{.State.Running}}", container], deadline.Token);
            await Assert.That(retained.ExitCode).IsEqualTo(0);
            await Assert.That(retained.Output.Trim()).IsEqualTo("true");
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            try
            {
                if (container is not null)
                {
                    var removal = await OwnedAppHostFixture.RunDockerAsync(["rm", "--force", "--volumes", container], CancellationToken.None);
                    await Assert.That(removal.ExitCode).IsEqualTo(0);
                }
            }
            catch (Exception failure) { failures.Add(failure); }
            try { await observation.DisposeAsync(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count != 0) throw new AggregateException(failures);
    }

    [Test]
    public async Task BuilderFailureRetainsTheCauseAndRemovesItsOwnedRoot()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        string? root = null;
        var failure = await Assert.That(async () => await OwnedAppHostFixture.CreateAsync("Split",
            false, "SingleTenant", null, builder =>
            {
                root = builder.Configuration["ISLAMU_TEST_ROOT"];
                throw new InvalidOperationException("assurance_builder_fault");
            }, deadline.Token)).Throws<InvalidOperationException>();
        await Assert.That(failure!.Message).IsEqualTo("assurance_builder_fault");
        await Assert.That(root).IsNotNull();
        await Assert.That(Directory.Exists(root)).IsFalse();
    }

    [Test]
    public async Task ForeignVolumeConsumerSurvivesOwnerCleanup()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await Assert.That(OwnedAppHostFixture.NativePathsOverlap("/native/data", "/native/data")).IsTrue();
        await Assert.That(OwnedAppHostFixture.NativePathsOverlap("/native", "/native/data")).IsTrue();
        await Assert.That(OwnedAppHostFixture.NativePathsOverlap("/native/data/child", "/native/data")).IsTrue();
        await Assert.That(OwnedAppHostFixture.NativePathsOverlap("/native/database", "/native/data")).IsFalse();
        foreach (bool bindMount in new[] { false, true })
        {
            var observation = await DirectContainerCreationObservation.BeginAsync(
                bindMount ? "foreign-volume-bind" : "foreign-volume-named", deadline.Token);
            OwnedAppHostFixture? owner = null;
            string? volume = null;
            string? sentinel = null;
            var failures = new List<Exception>();
            try
            {
                owner = await OwnedAppHostFixture.CreateAsync("Split", deadline.Token);
                volume = $"islamu-test-{owner.RunId}-islamu-event-postgres-data";
                var creation = await OwnedAppHostFixture.RunDockerAsync(["volume", "create", volume], deadline.Token);
                await Assert.That(creation.ExitCode).IsEqualTo(0);
                var inspected = await OwnedAppHostFixture.RunDockerAsync(
                    ["volume", "inspect", "--format", "{{.Mountpoint}}", volume], deadline.Token);
                await Assert.That(inspected.ExitCode).IsEqualTo(0);
                string mount = bindMount
                    ? $"type=bind,source={inspected.Output.Trim()},target=/sentinel"
                    : $"type=volume,source={volume},target=/sentinel";
                Exception? toolFailure = null;
                try
                {
                    var container = await OwnedAppHostFixture.RunDockerAsync(["create", "--pull=never", "--label",
                        "islamu.assurance.owner=foreign", "--mount", mount,
                        DirectContainerCreationObservation.ImageReference], deadline.Token, async pid =>
                        {
                            try { await observation.RecordDockerProcessAsync(pid, deadline.Token); }
                            catch (Exception toolObservationFailure) { toolFailure = toolObservationFailure; }
                        });
                    sentinel = DirectContainerCreationObservation.RequireCreatedId(container.ExitCode, container.Output);
                    await observation.RecordCreatedAsync(container.ExitCode, sentinel, deadline.Token);
                }
                catch (Exception creationFailure) when (toolFailure is not null)
                { throw new AggregateException(toolFailure, creationFailure); }
                if (toolFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(toolFailure).Throw();

                var failure = await Assert.That(async () => await owner.DisposeAsync()).Throws<AggregateException>();
                await Assert.That(failure!.Flatten().InnerExceptions.Any(error =>
                    error.Message == "test_resource_foreign_container")).IsTrue();
                var retained = await OwnedAppHostFixture.RunDockerAsync(["inspect", "--format",
                    "{{index .Config.Labels \"islamu.assurance.owner\"}}", sentinel], deadline.Token);
                await Assert.That(retained.ExitCode).IsEqualTo(0);
                await Assert.That(retained.Output.Trim()).IsEqualTo("foreign");
                await Assert.That(Directory.Exists(owner.Root)).IsTrue();
            }
            catch (Exception failure) { failures.Add(failure); }
            finally
            {
                try
                {
                    if (owner is not null)
                    {
                        try { await using (owner) { } }
                        catch (AggregateException) { }
                    }
                    if (sentinel is not null)
                    {
                        var removal = await OwnedAppHostFixture.RunDockerAsync(["rm", "--volumes", sentinel], CancellationToken.None);
                        await Assert.That(removal.ExitCode).IsEqualTo(0);
                    }
                    if (volume is not null)
                    {
                        var volumeRemoval = await OwnedAppHostFixture.RunDockerAsync(["volume", "rm", volume], CancellationToken.None);
                        await Assert.That(volumeRemoval.ExitCode).IsEqualTo(0);
                    }
                    if (owner is not null && Directory.Exists(owner.Root))
                    {
                        new TestingResourceIsolation(owner.RunId, owner.Root).VerifyOwnership();
                        Directory.Delete(owner.Root, recursive: true);
                    }
                }
                catch (Exception failure) { failures.Add(failure); }
                try { await observation.DisposeAsync(); }
                catch (Exception failure) { failures.Add(failure); }
            }
            if (failures.Count != 0) throw new AggregateException(failures);
        }
    }

    [Test]
    [Arguments("Split")]
    [Arguments("Standalone")]
    public async Task RealTopologyCompletesMigrationAndBecomesHealthy(string topology)
    {
        using var deadline = new CancellationTokenSource(OwnedAppHostFixture.FullTopologyTimeout);
        await using var owner = await OwnedAppHostFixture.CreateAsync(topology, deadline.Token);
        Exception? failure = null;
        try
        {
            await owner.StartAsync(deadline.Token);
            using var client = owner.CreateHttpClient(topology == "Split" ? "explore-api" : "event-standalone", "operations");
            using var response = await client.GetAsync("/health", deadline.Token);
            await Assert.That(response.IsSuccessStatusCode).IsTrue();
            using var metrics = await client.GetAsync("/metrics", deadline.Token);
            await Assert.That(metrics.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(metrics.Content.Headers.ContentType?.MediaType is
                "text/plain" or "application/openmetrics-text").IsTrue();
            string exposition = await metrics.Content.ReadAsStringAsync(deadline.Token);
            var definitions = K6LoadRunner.ParseRuntimeMetricInventory(exposition);
            await Assert.That(definitions.Count(metric => metric.Name == "dotnet_process_cpu_time_seconds_total"
                && metric.Kind == "counter" && metric.Unit == "seconds")).IsEqualTo(1);
            await Assert.That(definitions.Count(metric => metric.Name == "dotnet_process_memory_working_set_bytes"
                && metric.Kind == "gauge" && metric.Unit == "bytes")).IsEqualTo(1);
        }
        catch (Exception exception) { failure = exception; }
        using var evidenceDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await owner.CompleteManagedLaunchObservationAsync(failure, evidenceDeadline.Token);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CancelledStartupDisposesOnlyItsOwnedRoot(bool cancelWhenPostgresStarting)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var owner = await OwnedAppHostFixture.CreateAsync("Split", deadline.Token);
        string root = owner.Root;
        string[] volumes = owner.OwnedVolumeNames;
        var observed = new List<OwnedAppHostFixture.ContainerCleanupIdentity>();
        try
        {
            using var cancellation = new CancellationTokenSource();
            Task postgresState = cancelWhenPostgresStarting
                ? owner.Application.ResourceNotifications.WaitForResourceAsync(
                    "postgres", KnownResourceStates.Starting, deadline.Token)
                : owner.Application.ResourceNotifications.WaitForResourceHealthyAsync("postgres", deadline.Token);
            Task startup = owner.StartAsync(cancellation.Token);
            await postgresState;
            var postgres = await owner.WaitForOwnedContainerAsync("postgres", false, deadline.Token);
            observed.Add(postgres);
            if (!cancelWhenPostgresStarting)
            {
                var bootstrap = await owner.WaitForOwnedContainerAsync("minio-bootstrap", true, deadline.Token);
                await Assert.That(bootstrap.MountCount).IsEqualTo(0);
                observed.Add(bootstrap);
                var cerbos = await owner.WaitForOwnedContainerAsync("cerbos", false, deadline.Token);
                var implicitVolumes = cerbos.Volumes.Where(volume => volume.Implicit).ToArray();
                await Assert.That(implicitVolumes.Length).IsEqualTo(2);
                observed.Add(cerbos);
                var changed = System.Text.Json.Nodes.JsonNode.Parse(cerbos.Inspection)!.AsArray();
                var mount = changed[4]!.AsArray().Single(item =>
                    item!["Destination"]!.GetValue<string>() == implicitVolumes[0].Target)!;
                mount["Destination"] = "/undeclared-cleanup-target";
                await Assert.That(OwnedAppHostFixture.TryReadContainerIdentity(
                    [cerbos.Resource], cerbos.Resource, cerbos.Instance, owner.RunId, cerbos.Image,
                    cerbos.ImageVolumeTargets, new HashSet<string>(), new HashSet<string>(),
                    changed.ToJsonString(), out _, out string targetReason)).IsFalse();
                await Assert.That(targetReason).IsEqualTo("mount-target");
                await Assert.That(OwnedAppHostFixture.TryReadContainerIdentity(
                    [cerbos.Resource], cerbos.Resource, cerbos.Instance, owner.RunId, cerbos.Image,
                    cerbos.ImageVolumeTargets, new HashSet<string>(), new HashSet<string> { implicitVolumes[0].Name },
                    cerbos.Inspection, out _, out string originReason)).IsFalse();
                await Assert.That(originReason).IsEqualTo("preexisting-volume");
                mount["Destination"] = implicitVolumes[0].Target;
                mount["Name"] = $"changed-{owner.RunId}";
                await Assert.That(OwnedAppHostFixture.TryReadContainerIdentity(
                    [cerbos.Resource], cerbos.Resource, cerbos.Instance, owner.RunId, cerbos.Image,
                    cerbos.ImageVolumeTargets, new HashSet<string>(), new HashSet<string>(),
                    changed.ToJsonString(), out _, out string bindingReason, cerbos)).IsFalse();
                await Assert.That(bindingReason).IsEqualTo("volume-binding-changed");
            }
            await Assert.That(OwnedAppHostFixture.TryReadContainerIdentity(
                [postgres.Resource], new ContainerResource(postgres.Resource.Name), postgres.Instance,
                owner.RunId, postgres.Image, postgres.ImageVolumeTargets, new HashSet<string>(),
                new HashSet<string>(), postgres.Inspection, out _, out _)).IsFalse();
            await Assert.That(OwnedAppHostFixture.TryReadContainerIdentity(
                [postgres.Resource], postgres.Resource, "unmatched-sdk-instance", owner.RunId,
                postgres.Image, postgres.ImageVolumeTargets, new HashSet<string>(), new HashSet<string>(),
                postgres.Inspection, out _, out _)).IsFalse();
            await Assert.That(OwnedAppHostFixture.TryReadContainerIdentity(
                [postgres.Resource], postgres.Resource, postgres.Instance, owner.RunId,
                postgres.Image, postgres.ImageVolumeTargets, new HashSet<string> { postgres.Id },
                new HashSet<string>(), postgres.Inspection, out _, out _)).IsFalse();
            await Assert.That(OwnedAppHostFixture.TryReadContainerIdentity(
                [postgres.Resource], postgres.Resource, postgres.Instance, owner.RunId,
                postgres.Image, postgres.ImageVolumeTargets, new HashSet<string>(), new HashSet<string>(),
                "{}", out _, out _)).IsFalse();
            cancellation.Cancel();
            Exception? startupCancellation = null;
            try { await startup; }
            catch (Exception exception) { startupCancellation = exception; }
            if (startupCancellation is null)
                throw new InvalidOperationException("test_resource_startup_cancellation_missing");
            Exception[] causes = startupCancellation is AggregateException aggregate
                ? aggregate.Flatten().InnerExceptions.ToArray() : [startupCancellation];
            if (!cancellation.IsCancellationRequested || causes.Length == 0
                || causes.Any(cause => cause is not OperationCanceledException))
            {
                string requested = cancellation.IsCancellationRequested ? "requested" : "not-requested";
                string kinds = string.Join(",", causes.Select(cause => cause switch
                {
                    OperationCanceledException => "canceled",
                    TimeoutException => "timeout",
                    InvalidOperationException failure when failure.Message.StartsWith("test_resource_", StringComparison.Ordinal) => "guard",
                    _ => "fault"
                }));
                throw new InvalidOperationException($"test_resource_startup_cancellation_invalid:{requested}:{kinds}",
                    startupCancellation);
            }
        }
        finally
        {
            await Task.WhenAll(owner.DisposeAsync().AsTask(), owner.DisposeAsync().AsTask());
        }
        await Assert.That(owner.ExecutionSettled).IsTrue();
        await Assert.That(Directory.Exists(root)).IsFalse();
        observed.AddRange(owner.CompletedCleanupIdentities);
        foreach (var identity in observed.DistinctBy(identity => identity.Id))
        {
            var retained = await OwnedAppHostFixture.RunDockerAsync(
                ["ps", "--no-trunc", "-aq", "--filter", $"id={identity.Id}"], deadline.Token);
            await Assert.That(retained.ExitCode).IsEqualTo(0);
            await Assert.That(retained.Output.Trim()).IsEqualTo(string.Empty);
        }
        var remaining = await OwnedAppHostFixture.RunDockerAsync(
            ["ps", "--no-trunc", "-aq", "--filter", $"label=islamu.assurance.owner={owner.RunId}"], deadline.Token);
        await Assert.That(remaining.ExitCode).IsEqualTo(0);
        await Assert.That(remaining.Output.Trim()).IsEqualTo(string.Empty);
        foreach (string volume in volumes.Concat(observed.SelectMany(identity => identity.Volumes.Select(volume => volume.Name)))
            .Distinct(StringComparer.Ordinal))
        {
            var retained = await OwnedAppHostFixture.RunDockerAsync(
                ["volume", "inspect", "--format", "{{.Name}}", volume], deadline.Token);
            await Assert.That(retained.ExitCode).IsNotEqualTo(0);
            await Assert.That(retained.Error.Contains("no such volume", StringComparison.OrdinalIgnoreCase)).IsTrue();
        }
    }

    [Test]
    public async Task ConcurrentOwnersRemainHealthyWhenTheirNeighbourStops()
    {
        using var deadline = new CancellationTokenSource(OwnedAppHostFixture.FullTopologyTimeout);
        await using var first = await OwnedAppHostFixture.CreateAsync("Split", deadline.Token, configuredAdministrator: true);
        await using var second = await OwnedAppHostFixture.CreateAsync("Standalone", deadline.Token, configuredAdministrator: true);
        await Task.WhenAll(first.StartAsync(deadline.Token), second.StartAsync(deadline.Token));
        await Assert.That(first.Root).IsNotEqualTo(second.Root);
        using var firstApi = first.CreateHttpClient("explore-api");
        using var secondApi = second.CreateHttpClient("event-standalone");
        Guid firstUserId = await first.AuthenticateBootstrapAsync(firstApi, deadline.Token);
        Guid secondUserId = await second.AuthenticateBootstrapAsync(secondApi, deadline.Token);
        var firstAuthorization = firstApi.DefaultRequestHeaders.Authorization;
        var secondAuthorization = secondApi.DefaultRequestHeaders.Authorization;
        firstApi.DefaultRequestHeaders.Authorization = secondAuthorization;
        using (var foreign = await firstApi.GetAsync("/api/user", deadline.Token))
            await Assert.That(foreign.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        firstApi.DefaultRequestHeaders.Authorization = firstAuthorization;
        secondApi.DefaultRequestHeaders.Authorization = firstAuthorization;
        using (var foreign = await secondApi.GetAsync("/api/user", deadline.Token))
            await Assert.That(foreign.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        secondApi.DefaultRequestHeaders.Authorization = secondAuthorization;
        using (var own = await firstApi.GetAsync("/api/user", deadline.Token))
        {
            own.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await own.Content.ReadAsStringAsync(deadline.Token));
            await Assert.That(body.RootElement.GetProperty("id").GetGuid()).IsEqualTo(firstUserId);
        }
        await first.DisposeAsync();
        using (var own = await secondApi.GetAsync("/api/user", deadline.Token))
        {
            own.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await own.Content.ReadAsStringAsync(deadline.Token));
            await Assert.That(body.RootElement.GetProperty("id").GetGuid()).IsEqualTo(secondUserId);
        }
        using var client = second.CreateHttpClient("event-standalone", "operations");
        using var response = await client.GetAsync("/health", deadline.Token);
        await Assert.That(response.IsSuccessStatusCode).IsTrue();
        await Assert.That(Directory.Exists(second.Root)).IsTrue();
    }

}
