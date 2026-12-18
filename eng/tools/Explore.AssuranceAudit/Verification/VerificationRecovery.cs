using System.Diagnostics;
using System.Text.Json;

namespace Explore.AssuranceAudit.Verification;

// One append-only attempt per step. A missing completion cannot turn a start back into pending.
internal sealed class VerificationRecovery(string directory, string planHash)
{
    private const string Passed = "passed";
    private const string Interrupted = "interrupted";
    private const string State = "state";
    private const string CleanupComplete = "complete";

    internal static string Plan(string id, CapabilitySelection plan, VerificationInputs inputs) =>
        JsonSerializer.Serialize(new
        {
            Version = 1,
            id,
            Root = VerificationInputs.Digest(Environment.CurrentDirectory),
            inputs,
            Lane = "pure",
            plan,
            Expected = plan.Projects.Select(VerificationEvidence.For),
            CapabilitySelection.Omissions
        });

    internal void Seal()
    {
        var files = Enumerable.Range(0, 6).SelectMany(i => new[]
            { $"step-{i}.starting", $"step-{i}.running", $"step-{i}.done" }).Prepend("plan.json");
        string projection = string.Concat(files.Select(f => VerificationInputs.HashFile(Path.Combine(directory, f)) + "\n"));
        string seal = VerificationInputs.Digest(projection);
        string path = Path.Combine(directory, "seal");
        if (!File.Exists(path)) VerificationCommand.Publish(directory, "seal", seal);
        else if (new FileInfo(path) is { LinkTarget: not null } or { Length: not 65 } ||
            File.ReadAllText(path) != seal + "\n") throw new InvalidDataException();
    }

    internal static string Scope(string directory)
    {
        var plan = Read<JsonElement>(Path.Combine(directory, "plan.json"));
        return plan.GetProperty("plan").GetProperty("Scope").GetString() ?? throw new InvalidDataException();
    }

    private sealed record Start(string PlanHash, int Step, Guid Nonce, DateTimeOffset At)
    {
        public required string[] Arguments { get; init; }
    }

    private sealed record Witness(Guid Nonce, int Pid, DateTime? Started, int? ObservedExit);
    private sealed record Completion
    {
        public required string StartHash { get; init; }
        public required string Verdict { get; init; }
        public required string Binary { get; init; }
        public required string? Digest { get; init; }
        public required DateTimeOffset End { get; init; }
        public required TimeSpan Duration { get; init; }
        public required int Exit { get; init; }
        public required int? Executed { get; init; }
        public required string Cleanup { get; init; }
    }

    internal static int Next(IReadOnlyList<string> states, int expectedGeneration, int currentGeneration,
        bool sameInputs, bool liveOwner, bool cleanupComplete)
    {
        if (expectedGeneration != currentGeneration || !sameInputs || liveOwner || !cleanupComplete) return -1;
        int next = 0;
        while (next < states.Count && states[next] == Passed) next++;
        return next < states.Count && states.Skip(next).All(s => s == "pending") ? next : -1;
    }

    internal string Status(int index, out string? binary)
    {
        binary = null;
        string prefix = Path.Combine(directory, $"step-{index}");
        string start = prefix + ".starting";
        string finish = prefix + ".done";
        if (!File.Exists(start))
            return File.Exists(finish) || File.Exists(prefix + ".running") ? Interrupted : "pending";
        var attempt = Read<Start>(start);
        if (attempt.PlanHash != planHash || attempt.Step != index || !File.Exists(finish)) return Interrupted;
        var result = Read<Completion>(finish);
        if (result.StartHash != VerificationInputs.HashFile(start) || result.End < attempt.At ||
            result.Cleanup != CleanupComplete || attempt.Nonce == Guid.Empty ||
            result.Verdict == Passed && (result.Exit != 0 || !Confirmed(prefix, attempt.Nonce)))
            return Interrupted;
        binary = result.Binary;
        return result.Verdict;
    }

    private static bool Confirmed(string prefix, Guid nonce)
    {
        var witness = Read<Witness>(prefix + ".running");
        return witness.Nonce == nonce && witness.Pid > 0 &&
            (witness is { Started: not null, ObservedExit: null } or { Started: null, ObservedExit: 0 });
    }

    private static T Read<T>(string file)
    {
        var info = new FileInfo(file);
        if (info.LinkTarget != null || info.Length is <= 0 or > 16384) throw new InvalidDataException();
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(file)) ?? throw new InvalidDataException();
    }

    internal string? BuildDigest(int step) => Read<Completion>(Path.Combine(directory, $"step-{step}.done")).Digest;

    internal int Recover(int generation, Selection[] projects)
    {
        string statePath = Path.Combine(directory, State);
        if (new FileInfo(statePath) is { LinkTarget: not null } or { Length: > 64 }) return -1;
        string state = File.ReadAllText(statePath);
        if (state == $"starting-{generation}\n")
        {
            ReconcileInterrupted(generation);
            return -1;
        }
        if (state != $"ready-{generation}\n") return -1;
        string[] states = new string[projects.Length * 3];
        for (int i = 0; i < states.Length; i++)
        {
            states[i] = Status(i, out string? binary);
            if (states[i] != Passed) continue;
            var selection = projects[i / 3];
            var result = Read<Completion>(Path.Combine(directory, $"step-{i}.done"));
            if (binary != VerificationInputs.HashFile(selection.Binary) ||
                !VerificationEvidence.For(selection).Confirms(i % 3, selection.Minimum, result.Digest, result.Executed)) return -1;
        }
        // All six receipts can be settled without repeating any child.
        if (generation == states.Length && states.All(s => s == Passed)) return generation;
        return Next(states, generation, states.Count(s => s != "pending"),
            sameInputs: true, liveOwner: false, cleanupComplete: true);
    }

    private void ReconcileInterrupted(int generation)
    {
        var start = Read<Start>(Path.Combine(directory, $"step-{generation}.starting"));
        if (start.PlanHash != planHash || start.Step != generation || start.Nonce == Guid.Empty) return;
        string scratch = Path.Combine(directory, $"results-{start.Nonce:N}");
        if (Directory.Exists(scratch))
        {
            if (new DirectoryInfo(scratch).LinkTarget != null) return;
            Directory.Delete(scratch, recursive: true);
        }
        VerificationCommand.Publish(directory, State, Interrupted);
    }

    internal sealed class Attempt(string directory, int step, Guid nonce, DateTimeOffset started)
    {
        private readonly long _clock = Stopwatch.GetTimestamp();
        internal DateTimeOffset Started => started;
        internal string Results => Path.Combine(directory, $"results-{nonce:N}");

        internal void Running(Process child)
        {
            DateTime? startTime = null;
            try
            {
                if (!child.HasExited) startTime = child.StartTime.ToUniversalTime();
            }
            catch (Exception error) when ((error is InvalidOperationException or System.ComponentModel.Win32Exception)
                && child.HasExited)
            {
                // Linux may reap the child between HasExited and StartTime. Its exit is still observable.
            }
            var witness = new Witness(nonce, child.Id, startTime, startTime is null ? child.ExitCode : null);
            VerificationCommand.Publish(directory, $"step-{step}.running",
                JsonSerializer.Serialize(witness));
        }

        internal string CompleteTests(string? candidate, int exit, string binary, string? digest, int? count,
            Func<bool> isCurrent)
        {
            // Evidence is provisional until the post-run capture succeeds. If it throws,
            // the journal must not advance, even if the original inputs are later restored.
            string verdict = Interrupted;
            string cleanup;
            try
            {
                if (candidate is not null) verdict = isCurrent() ? candidate : "drift";
            }
            finally
            {
                cleanup = CleanResults();
                Complete(verdict, exit, binary, digest, verdict is Passed or "failed" ? count : null, cleanup);
            }
            return cleanup == CleanupComplete ? verdict : cleanup;
        }

        private string CleanResults()
        {
            try { Directory.Delete(Results, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "cleanup-failed"; }
            return CleanupComplete;
        }

        internal void Complete(string verdict, int exit, string binary, string? digest = null, int? executed = null,
            string cleanup = CleanupComplete)
        {
            string start = Path.Combine(directory, $"step-{step}.starting");
            var result = new Completion
            {
                StartHash = VerificationInputs.HashFile(start),
                Verdict = verdict,
                Binary = binary,
                Digest = digest,
                End = DateTimeOffset.UtcNow,
                Duration = Stopwatch.GetElapsedTime(_clock),
                Exit = exit,
                Executed = executed,
                Cleanup = cleanup
            };
            VerificationCommand.Publish(directory, $"step-{step}.done", JsonSerializer.Serialize(result));
            if (verdict == Passed && cleanup == CleanupComplete)
                VerificationCommand.Publish(directory, State, $"ready-{step + 1}");
        }
    }

    internal Attempt Begin(int step, string[] arguments)
    {
        var attempt = new Start(planHash, step, Guid.NewGuid(), DateTimeOffset.UtcNow) { Arguments = arguments };
        VerificationCommand.Publish(directory, $"step-{step}.starting", JsonSerializer.Serialize(attempt));
        VerificationCommand.Publish(directory, State, $"starting-{step}");
        return new(directory, step, attempt.Nonce, attempt.At);
    }
}
