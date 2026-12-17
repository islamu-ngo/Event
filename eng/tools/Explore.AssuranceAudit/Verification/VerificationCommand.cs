using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Explore.AssuranceAudit.Verification;

internal static class VerificationCommand
{
    internal static int Run(string root, string[] args)
    {
        var plan = CapabilitySelection.Parse(args);
        if (plan is null)
        {
            Console.Error.WriteLine("Invalid selection or unavailable lane. Choose event-creation or api-key-issuance.");
            return 2;
        }
        string id = Environment.GetEnvironmentVariable("EVENT_VERIFY_RUN") ?? "";
        if (!Regex.IsMatch(id, @"\A[0-9]{8}-[a-f0-9-]{36}\z") || root != Environment.CurrentDirectory) return 3;
        string directory = Path.Combine(root, ".omo", "evidence", id[..8] + "-contribution-feedback-loop", id);
        try
        {
            if (!File.Exists(Path.Combine(directory, "request"))) return 3;
            string admission = VerificationAdmission.Verify(id, plan);
            if (admission != "admitted") return Finish(directory, admission, 3);
            var inputs = VerificationInputs.Capture();
            Publish(directory, "plan.json", JsonSerializer.Serialize(new { Version = 1, inputs, Lane = "pure", plan,
                Expected = plan.Projects.Select(VerificationEvidence.For), CapabilitySelection.Omissions }));
            Console.WriteLine("Pure · Release · constrained · serial build then test · TRX");
            foreach (var selection in plan.Projects)
                Console.WriteLine($"{selection.Project} {selection.Filter} minimum={selection.Minimum} {selection.Reason}");
            Console.WriteLine(CapabilitySelection.Omissions);
            if (plan.Preview) return Finish(directory, "preview", 0);

            foreach (var selection in plan.Projects)
            {
                var verdict = Verify(directory, selection, inputs);
                Console.WriteLine($"{selection.Class}: {verdict}");
                if (verdict != "passed") return Finish(directory, verdict, verdict == "failed" ? 1 : 4);
            }
            return Finish(directory, "passed", 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or InvalidDataException or JsonException or KeyNotFoundException or FormatException)
        {
            Console.Error.WriteLine("Verification interrupted; evidence incomplete.");
            return 4;
        }
    }

    private static string Verify(string directory, Selection selection, VerificationInputs inputs)
    {
        var expected = VerificationEvidence.For(selection);
        if (inputs != VerificationInputs.Capture()) return "drift";
        string[] build = ["build", selection.Project, "--configuration", "Release", "-m:1", "-nr:false",
            "--verbosity", "quiet", "-p:RestoreLockedMode=true", "--no-incremental",
            "-p:RestoreSources=" + Path.GetFullPath("vendor/secretkit/feed")];
        var before = Stopwatch.GetTimestamp();
        int buildExit = Execute("dotnet", build);
        Publish(directory, selection.Assembly + "-build.json", JsonSerializer.Serialize(new
        {
            Arguments = build[..^1].Append("-p:RestoreSources=<local>"), Exit = buildExit, Duration = Stopwatch.GetElapsedTime(before)
        }));
        if (buildExit != 0) return "build-failed";
        if (inputs != VerificationInputs.Capture()) return "drift";
        string binary = VerificationInputs.HashFile(selection.Binary);
        string results = Directory.CreateTempSubdirectory("event-verify-").FullName;
        try
        {
            using var buffer = new MemoryStream();
            string[] discovery = [selection.Binary, "--list-tests", "json", "--treenode-filter", selection.Filter,
                "--results-directory", results];
            if (Execute("dotnet", discovery, buffer) != 0 || !expected.Matches(selection, buffer.ToArray()))
                return "discovery-incomplete";
            if (inputs != VerificationInputs.Capture() || binary != VerificationInputs.HashFile(selection.Binary))
                return "drift";
            string[] test = ["test", "--project", selection.Project, "--configuration", "Release", "--no-build",
                "--verbosity", "quiet", "--", "--treenode-filter", selection.Filter, "--minimum-expected-tests",
                selection.Minimum.ToString(System.Globalization.CultureInfo.InvariantCulture), "--results-directory",
                results, "--report-trx", "--report-trx-filename", "result.trx"];
            var started = DateTimeOffset.UtcNow;
            before = Stopwatch.GetTimestamp();
            int exit = Execute("dotnet", test);
            var ended = DateTimeOffset.UtcNow;
            var duration = Stopwatch.GetElapsedTime(before);
            string verdict = expected.Inspect(selection, results, started, ended, out var digest);
            if (exit != 0 && verdict != "failed") verdict = "runner-incomplete";
            if (inputs != VerificationInputs.Capture() || binary != VerificationInputs.HashFile(selection.Binary))
                verdict = "drift";
            Publish(directory, selection.Assembly + "-test.json", JsonSerializer.Serialize(new
            {
                Version = 1, binary, started, ended, duration, exit, digest, verdict,
                Executed = verdict is "passed" or "failed" ? selection.Minimum : (int?)null,
                Arguments = test.Select(value => value == results ? "<private>" : value)
            }));
            return verdict;
        }
        finally
        {
            Directory.Delete(results, recursive: true);
        }
    }

    internal static string Git(params string[] args)
    {
        using var buffer = new MemoryStream();
        if (Execute("git", args, buffer) != 0) throw new InvalidDataException();
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static int Execute(string executable, string[] arguments, MemoryStream? capture = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new InvalidOperationException();
        var output = Drain(child.StandardOutput.BaseStream, capture);
        var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null);
        child.WaitForExit();
        Task.WhenAll(output, errors).GetAwaiter().GetResult();
        return child.ExitCode;
    }

    private static async Task Drain(Stream source, MemoryStream? capture)
    {
        byte[] chunk = new byte[16384];
        int size;
        while ((size = await source.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            if (capture?.Length <= 4_194_304) capture.Write(chunk, 0, size);
        if (capture?.Length > 4_194_304) throw new InvalidDataException();
    }

    internal static void Publish(string directory, string name, string content)
    {
        string target = Path.Combine(directory, name);
        string temp = target + "." + Guid.NewGuid().ToString("N");
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(content + "\n"));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, target, overwrite: name == "state");
    }

    private static int Finish(string directory, string state, int exit)
    {
        Publish(directory, "state", state);
        Console.WriteLine(state);
        return exit;
    }
}
