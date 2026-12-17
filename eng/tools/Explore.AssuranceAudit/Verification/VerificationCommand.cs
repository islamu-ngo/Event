using System.Diagnostics;
using System.Text.Json;

namespace Explore.AssuranceAudit.Verification;

internal static class VerificationCommand
{
    private const string Passed = "passed";
    private const string Drift = "drift";

    internal static bool ValidId(string value) =>
        value.Length == 45 && value[8] == '-' && value[..8].All(char.IsAsciiDigit) &&
        Guid.TryParseExact(value.AsSpan(9), "D", out var guid) && value[9..] == guid.ToString("D");

    internal static int Run(string root, string[] args)
    {
        try
        {
            return args is ["doctor"] ? VerificationDoctor.Report() : RunSelection(root, args);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or InvalidDataException or JsonException or KeyNotFoundException or FormatException)
        {
            Console.Error.WriteLine("Verification unavailable or interrupted; evidence incomplete. Check the SDK, checkout and recorded owner.");
            return 4;
        }
    }

    private static int RunSelection(string root, string[] args)
    {
        bool resume = args is ["resume", _];
        if (!resume && CapabilitySelection.Parse(args) is null)
        {
            Console.Error.WriteLine("Invalid selection. Only pure event-creation and api-key-issuance checks are available.");
            return 2;
        }
        string id = Environment.GetEnvironmentVariable("EVENT_VERIFY_RUN") ?? "";
        string target = resume ? args[1] : id;
        if (!ValidId(id) || !ValidId(target) || root != Environment.CurrentDirectory) return 3;
        string Location(string run) => Path.Combine(root, ".omo", "evidence", run[..8] + "-contribution-feedback-loop", run);
        string directory = Location(target);
        string request = Location(id);
        if (!File.Exists(Path.Combine(request, "request"))) return 3;
        var plan = CapabilitySelection.Parse(resume ? ["scope", VerificationRecovery.Scope(directory)] : args);
        if (plan is null) return Finish(request, "refused", 2);
        string admission = VerificationAdmission.Verify(id, plan);
        if (admission != "admitted") return Finish(request, admission, 3);
        var inputs = VerificationInputs.Capture();
        string manifest = VerificationRecovery.Plan(target, plan, inputs);
        string hash = VerificationInputs.Digest(manifest + "\n");
        var journal = new VerificationRecovery(directory, hash);
        int next = 0;
        if (resume)
        {
            next = Resume(directory, hash, plan, inputs, journal);
            if (next < 0) return Finish(request, "refused", 4);
            Publish(request, "state", "resumed");
        }
        else Publish(directory, "plan.json", manifest);
        return RunPlan(directory, plan, inputs, journal, next, resume);
    }

    private static int Resume(string directory, string hash, CapabilitySelection plan, VerificationInputs inputs,
        VerificationRecovery journal)
    {
        if (hash != VerificationInputs.HashFile(Path.Combine(directory, "plan.json")) ||
            !int.TryParse(Environment.GetEnvironmentVariable("EVENT_VERIFY_GENERATION"),
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int seen))
            return -1;
        int next = journal.Recover(seen, plan.Projects);
        return next >= 0 && CompletedProjectsMatch(plan, inputs, journal, next / 3) ? next : -1;
    }

    private static int RunPlan(string directory, CapabilitySelection plan, VerificationInputs inputs,
        VerificationRecovery journal, int next, bool resume)
    {
        Console.WriteLine("Pure · Release · constrained · serial build then test · TRX");
        foreach (var selection in plan.Projects)
            Console.WriteLine($"{selection.Project} {selection.Filter} minimum={selection.Minimum} {selection.Reason}");
        Console.WriteLine(CapabilitySelection.Omissions);
        if (plan.Preview) return Finish(directory, "preview", 0);

        if (!resume) Publish(directory, "state", "ready-0");
        for (int project = next / 3; project < plan.Projects.Length; project++)
        {
            var selection = plan.Projects[project];
            var verdict = Verify(journal, selection, inputs, project * 3, next);
            Console.WriteLine($"{selection.Class}: {verdict}");
            if (verdict != Passed) return Finish(directory, verdict, verdict == "failed" ? 1 : 4);
        }
        if (inputs != VerificationInputs.Capture() || journal.Recover(6, plan.Projects) != 6 ||
            !CompletedProjectsMatch(plan, inputs, journal, plan.Projects.Length) || inputs != VerificationInputs.Capture())
            return Finish(directory, "incomplete", 4);
        journal.Seal();
        return Finish(directory, Passed, 0);
    }

    private static bool CompletedProjectsMatch(CapabilitySelection plan, VerificationInputs inputs,
        VerificationRecovery journal, int count) =>
        plan.Projects.Take(count).Select((project, index) => new VerificationBuildPlan(project, inputs)
            .OutputsMatch(journal.BuildDigest(index * 3), reevaluate: true)).All(matches => matches);

    private static string Verify(VerificationRecovery journal, Selection selection, VerificationInputs inputs, int step, int next)
    {
        if (inputs != VerificationInputs.Capture()) return Drift;
        var build = new VerificationBuildPlan(selection, inputs);
        if (next <= step)
        {
            string result = build.Prepare(journal, step);
            if (result != Passed) return result;
        }
        else if (!build.OutputsMatch(journal.BuildDigest(step), reevaluate: true)) return Drift;
        string binary = VerificationInputs.HashFile(selection.Binary);
        if (next <= step + 1)
        {
            string[] discovery = [selection.Binary, "--list-tests", "json", "--treenode-filter", selection.Filter,
                "--results-directory", "<private>"];
            string result = RunTests(journal, selection, inputs, binary, step + 1, discovery, discover: true);
            if (result != Passed) return result;
        }
        string[] test = ["test", "--project", selection.Project, "--configuration", "Release", "--no-build",
            "--verbosity", "quiet", "--", "--treenode-filter", selection.Filter, "--minimum-expected-tests",
            selection.Minimum.ToString(System.Globalization.CultureInfo.InvariantCulture), "--results-directory",
            "<private>", "--report-trx", "--report-trx-filename", "result.trx"];
        return RunTests(journal, selection, inputs, binary, step + 2, test, discover: false);
    }

    private static string RunTests(VerificationRecovery journal, Selection selection, VerificationInputs inputs,
        string binary, int step, string[] arguments, bool discover)
    {
        var build = new VerificationBuildPlan(selection, inputs);
        string? proof = journal.BuildDigest(step - step % 3);
        bool IsCurrent() => inputs == VerificationInputs.Capture() && build.OutputsMatch(proof) &&
            binary == VerificationInputs.HashFile(selection.Binary);
        if (!IsCurrent()) return Drift;
        var expected = VerificationEvidence.For(selection);
        var attempt = journal.Begin(step, arguments);
        string results = attempt.Results;
        if (Path.Exists(results)) throw new InvalidDataException();
        Directory.CreateDirectory(results);
        string verdict = "interrupted";
        string? digest = null;
        string cleanup = "complete";
        int exit = -1;
        try
        {
            using var buffer = discover ? new MemoryStream() : null;
            arguments[Array.IndexOf(arguments, "<private>")] = results;
            exit = Execute("dotnet", arguments, buffer, attempt);
            if (buffer is not null)
            {
                verdict = exit == 0 && expected.Matches(selection, buffer.ToArray()) ? Passed : "discovery-incomplete";
                digest = expected.Discovery;
            }
            else
            {
                verdict = expected.Inspect(selection, results, attempt.Started, DateTimeOffset.UtcNow, out digest);
                if (exit != 0 && verdict != "failed") verdict = "runner-incomplete";
            }
            if (!IsCurrent()) verdict = Drift;
        }
        finally
        {
            cleanup = CleanResults(results);
            attempt.Complete(verdict, exit, binary, digest,
                !discover && verdict is Passed or "failed" ? selection.Minimum : null, cleanup);
        }
        return cleanup == "complete" ? verdict : cleanup;
    }

    private static string CleanResults(string results)
    {
        try { Directory.Delete(results, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "cleanup-failed"; }
        return "complete";
    }

    internal static string Git(params string[] args)
    {
        using var buffer = new MemoryStream();
        if (Execute("git", args, buffer) != 0) throw new InvalidDataException();
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    internal static int Execute(string executable, string[] arguments, MemoryStream? capture = null,
        VerificationRecovery.Attempt? attempt = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new InvalidOperationException();
        var output = Drain(child.StandardOutput.BaseStream, capture, arguments[0] == "msbuild" ? 16_777_216 : 4_194_304);
        var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try { attempt?.Running(child); }
        finally
        {
            child.WaitForExit();
            Task.WhenAll(output, errors).GetAwaiter().GetResult();
        }
        return child.ExitCode;
    }

    private static async Task Drain(Stream source, MemoryStream? capture, int limit)
    {
        byte[] chunk = new byte[16384];
        int size;
        while ((size = await source.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            if (capture is not null && capture.Length <= limit)
                await capture.WriteAsync(chunk.AsMemory(0, size)).ConfigureAwait(false);
        if (capture?.Length > limit) throw new InvalidDataException();
    }

    internal static void Publish(string directory, string name, string content, bool replace = false)
    {
        string target = Path.Combine(directory, name);
        string temp = target + "." + Guid.NewGuid().ToString("N");
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(content + "\n"));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: name == "state" || replace);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    private static int Finish(string directory, string state, int exit)
    {
        Publish(directory, "state", state);
        Console.WriteLine(state);
        return exit;
    }
}
