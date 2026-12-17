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
            Publish(directory, "plan.json", JsonSerializer.Serialize(new { Version = 1, Profile = "constrained", Lane = "pure", plan, CapabilitySelection.Omissions }));
            Console.WriteLine("Pure · Release · constrained · serial build then test · TRX");
            foreach (var selection in plan.Projects)
                Console.WriteLine($"{selection.Project} {selection.Filter} minimum={selection.Minimum} {selection.Reason}");
            Console.WriteLine(CapabilitySelection.Omissions);
            if (plan.Preview) return Finish(directory, "preview", 0);

            foreach (var selection in plan.Projects)
            {
                string results = Path.Combine(directory, selection.Assembly);
                Directory.CreateDirectory(results);
                if (Execute(["build", selection.Project, "--configuration", "Release", "-m:1", "-nr:false",
                    "--verbosity", "quiet", "-p:RestoreLockedMode=true"]) != 0)
                    return Finish(directory, "build-failed", 1);
                if (Execute(["test", "--project", selection.Project, "--configuration", "Release", "--no-build",
                    "--verbosity", "quiet", "--", "--treenode-filter", selection.Filter, "--minimum-expected-tests",
                    selection.Minimum.ToString(System.Globalization.CultureInfo.InvariantCulture), "--results-directory",
                    results, "--report-trx", "--report-trx-filename", "result.trx"]) != 0)
                    return Finish(directory, "runner-failed", 1);
            }
            return Finish(directory, "process-completed-unverified", 4);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine("Verification interrupted; evidence incomplete.");
            return 4;
        }
    }

    private static int Execute(string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new InvalidOperationException();
        var output = child.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null);
        child.WaitForExit();
        Task.WhenAll(output, errors).GetAwaiter().GetResult();
        return child.ExitCode;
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
