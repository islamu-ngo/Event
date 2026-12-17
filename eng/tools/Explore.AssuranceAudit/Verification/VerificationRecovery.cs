using System.Diagnostics;
using System.Text.Json;

namespace Explore.AssuranceAudit.Verification;

// One append-only attempt per step. A missing completion cannot turn a start back into pending.
internal sealed class VerificationRecovery(string directory, string planHash)
{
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

    private sealed record Start(string Plan, int Step, Guid Nonce, DateTimeOffset At)
    {
        public required string[] Arguments { get; init; }
    }

    private sealed record Witness(Guid Nonce, int Pid, DateTime Started);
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
        while (next < states.Count && states[next] == "passed") next++;
        return next < states.Count && states.Skip(next).All(s => s == "pending") ? next : -1;
    }

    internal string Status(int index, out string? binary)
    {
        binary = null;
        string prefix = Path.Combine(directory, $"step-{index}");
        string start = prefix + ".starting";
        string finish = prefix + ".done";
        if (!File.Exists(start))
            return File.Exists(finish) || File.Exists(prefix + ".running") ? "interrupted" : "pending";
        var attempt = Read<Start>(start);
        if (attempt.Plan != planHash || attempt.Step != index || !File.Exists(finish)) return "interrupted";
        var result = Read<Completion>(finish);
        if (result.StartHash != VerificationInputs.HashFile(start) || result.End < attempt.At ||
            result.Cleanup != "complete" || attempt.Nonce == Guid.Empty ||
            result.Verdict == "passed" && (result.Exit != 0 ||
                Read<Witness>(prefix + ".running").Nonce != attempt.Nonce))
            return "interrupted";
        binary = result.Binary;
        return result.Verdict;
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
        string statePath = Path.Combine(directory, "state");
        if (new FileInfo(statePath) is { LinkTarget: not null } or { Length: > 64 }) return -1;
        string state = File.ReadAllText(statePath);
        if (state == $"starting-{generation}\n")
        {
            var start = Read<Start>(Path.Combine(directory, $"step-{generation}.starting"));
            if (start.Plan != planHash || start.Step != generation || start.Nonce == Guid.Empty) return -1;
            string scratch = Path.Combine(directory, $"results-{start.Nonce:N}");
            if (Directory.Exists(scratch))
            {
                if (new DirectoryInfo(scratch).LinkTarget != null) return -1;
                Directory.Delete(scratch, recursive: true);
            }
            VerificationCommand.Publish(directory, "state", "interrupted");
            return -1;
        }
        if (state != $"ready-{generation}\n") return -1;
        string[] states = new string[projects.Length * 3];
        for (int i = 0; i < states.Length; i++)
        {
            states[i] = Status(i, out string? binary);
            if (states[i] != "passed") continue;
            var selection = projects[i / 3];
            var result = Read<Completion>(Path.Combine(directory, $"step-{i}.done"));
            if (binary != VerificationInputs.HashFile(selection.Binary) ||
                !VerificationEvidence.For(selection).Confirms(i % 3, selection.Minimum, result.Digest, result.Executed)) return -1;
        }
        // All six receipts can be settled without repeating any child.
        if (generation == states.Length && states.All(s => s == "passed")) return generation;
        return Next(states, generation, states.Count(s => s != "pending"),
            sameInputs: true, liveOwner: false, cleanupComplete: true);
    }

    internal sealed class Attempt(string directory, int step, Guid nonce, DateTimeOffset started)
    {
        private readonly long _clock = Stopwatch.GetTimestamp();
        internal DateTimeOffset Started => started;
        internal string Results => Path.Combine(directory, $"results-{nonce:N}");

        internal void Running(Process child)
        {
            VerificationCommand.Publish(directory, $"step-{step}.running",
                JsonSerializer.Serialize(new Witness(nonce, child.Id, child.StartTime.ToUniversalTime())));
        }

        internal void Complete(string verdict, int exit, string binary, string? digest = null, int? executed = null,
            string cleanup = "complete")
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
            if (verdict == "passed" && cleanup == "complete")
                VerificationCommand.Publish(directory, "state", $"ready-{step + 1}");
        }
    }

    internal Attempt Begin(int step, string[] arguments)
    {
        var attempt = new Start(planHash, step, Guid.NewGuid(), DateTimeOffset.UtcNow) { Arguments = arguments };
        VerificationCommand.Publish(directory, $"step-{step}.starting", JsonSerializer.Serialize(attempt));
        VerificationCommand.Publish(directory, "state", $"starting-{step}");
        return new(directory, step, attempt.Nonce, attempt.At);
    }
}
