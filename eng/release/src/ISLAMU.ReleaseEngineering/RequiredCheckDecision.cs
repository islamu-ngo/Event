using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ISLAMU.ReleaseEngineering;

/// <summary>
/// Decides the required <c>Build &amp; Test</c> check from the result of every lane job it depends on.
/// </summary>
/// <remarks>
/// GitHub reports a skipped job as success, even when that job is a required check, and a failed step hides every
/// step after it. The always-running aggregate job therefore hands this command its <c>needs</c> context and the
/// lanes the caller enabled. The check passes only when every lane succeeded, or was skipped because the caller
/// disabled it. A failed, cancelled or unexpectedly skipped lane fails the check, and so does any input this
/// command cannot read with certainty.
/// </remarks>
public static partial class RequiredCheckDecision
{
    public const string Command = "decide-required-check";
    public const string Usage = Command + " <needs-json-file> <enabled-lanes> [--summary <path>]";

    /// <summary>Every lane succeeded or was skipped because the caller disabled it.</summary>
    public const int Passed = 0;

    /// <summary>At least one lane failed, was cancelled, or was skipped while its lane was enabled.</summary>
    public const int LaneFailed = 1;

    /// <summary>The needs context or the enabled-lane list could not be read with certainty.</summary>
    public const int InputRejected = 2;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static int Run(string[] args, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        if (!TryReadArguments(args, out string needsPath, out string enabledLanes, out string? summaryPath))
        {
            output.WriteLine($"usage: release-engine {Usage}");
            return Program.UsageError;
        }

        RequiredCheckVerdict verdict;
        try
        {
            verdict = Decide(File.ReadAllText(needsPath, StrictUtf8), enabledLanes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or DecoderFallbackException)
        {
            verdict = RequiredCheckVerdict.Rejected([$"needs file: cannot be read ({exception.GetType().Name})"]);
        }

        WriteDecision(verdict, output);
        if (summaryPath is not null)
        {
            File.AppendAllText(summaryPath, Summarize(verdict), StrictUtf8);
        }

        return verdict.ExitCode;
    }

    /// <summary>Decides the check from the serialized <c>needs</c> context and a comma-separated enabled-lane list.</summary>
    public static RequiredCheckVerdict Decide(string needsJson, string enabledLanes)
    {
        ArgumentNullException.ThrowIfNull(needsJson);
        ArgumentNullException.ThrowIfNull(enabledLanes);

        var errors = new List<string>();
        SortedDictionary<string, string> results = ReadResults(needsJson, errors);
        HashSet<string> enabled = ReadEnabledLanes(enabledLanes, results, errors);
        if (errors.Count > 0)
        {
            return RequiredCheckVerdict.Rejected(errors);
        }

        LaneVerdict[] lanes = results
            .Select(pair => Judge(pair.Key, pair.Value, enabled.Contains(pair.Key)))
            .ToArray();
        return new RequiredCheckVerdict(lanes, []);
    }

    private static LaneVerdict Judge(string lane, string result, bool enabled) => result switch
    {
        "success" => LaneVerdict.Create(lane, result, enabled, passing: true, "succeeded"),
        "failure" => LaneVerdict.Create(lane, result, enabled, passing: false, "failed"),
        "cancelled" => LaneVerdict.Create(lane, result, enabled, passing: false, "was cancelled"),
        _ when enabled => LaneVerdict.Create(lane, result, enabled, passing: false, "skipped while its lane is enabled"),
        _ => LaneVerdict.Create(lane, result, enabled, passing: true, "skipped because the caller disabled this lane"),
    };

    private static SortedDictionary<string, string> ReadResults(string needsJson, List<string> errors)
    {
        var results = new SortedDictionary<string, string>(StringComparer.Ordinal);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(needsJson);
        }
        catch (JsonException)
        {
            errors.Add("needs JSON: is not valid JSON");
            return results;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                errors.Add("needs JSON: must be an object keyed by job id");
                return results;
            }

            foreach (JsonProperty job in document.RootElement.EnumerateObject())
            {
                if (!LaneIdPattern().IsMatch(job.Name))
                {
                    errors.Add($"needs JSON: job id '{Printable(job.Name)}' is not a lowercase job id");
                    continue;
                }

                if (results.ContainsKey(job.Name))
                {
                    errors.Add($"{job.Name}: is listed more than once");
                    continue;
                }

                string? result = job.Value.ValueKind == JsonValueKind.Object
                    && job.Value.TryGetProperty("result", out JsonElement value)
                    && value.ValueKind == JsonValueKind.String
                        ? value.GetString()
                        : null;
                if (result is not ("success" or "failure" or "cancelled" or "skipped"))
                {
                    errors.Add($"{job.Name}: result is not one of success, failure, cancelled or skipped");
                    continue;
                }

                results[job.Name] = result;
            }
        }

        if (results.Count == 0 && errors.Count == 0)
        {
            errors.Add("needs JSON: names no lane job; the required check cannot pass without deciding a lane");
        }

        return results;
    }

    private static HashSet<string> ReadEnabledLanes(string enabledLanes, SortedDictionary<string, string> results, List<string> errors)
    {
        var enabled = new HashSet<string>(StringComparer.Ordinal);
        if (enabledLanes.Length == 0)
        {
            errors.Add("enabled lanes: none given; the caller always enables at least the fast lane");
            return enabled;
        }

        foreach (string lane in enabledLanes.Split(','))
        {
            if (!LaneIdPattern().IsMatch(lane))
            {
                errors.Add($"enabled lanes: '{Printable(lane)}' is not a lowercase job id");
            }
            else if (!enabled.Add(lane))
            {
                errors.Add($"enabled lanes: '{lane}' is listed more than once");
            }
            else if (results.Count > 0 && !results.ContainsKey(lane))
            {
                errors.Add($"enabled lanes: '{lane}' is not a job the required check depends on");
            }
        }

        return enabled;
    }

    private static void WriteDecision(RequiredCheckVerdict verdict, TextWriter output)
    {
        foreach (string error in verdict.InputErrors)
        {
            output.WriteLine($"input_error: {error}");
        }

        foreach (LaneVerdict lane in verdict.Lanes)
        {
            output.WriteLine($"{(lane.Passing ? "pass" : "fail")}: {lane.Lane}: {lane.Reason}");
        }

        output.WriteLine(verdict.IsPassing ? "required-check=pass" : "required-check=fail");
    }

    private static string Summarize(RequiredCheckVerdict verdict)
    {
        var summary = new StringBuilder();
        summary.Append("## Required check: Build & Test\n\n");
        if (verdict.InputErrors.Count > 0)
        {
            summary.Append("**Verdict: fail.** Input rejected; the check fails closed:\n\n");
            foreach (string error in verdict.InputErrors)
            {
                summary.Append("- ").Append(error).Append('\n');
            }

            return summary.Append('\n').ToString();
        }

        summary.Append("| Lane | Enabled | Result | Verdict | Reason |\n|---|---|---|---|---|\n");
        foreach (LaneVerdict lane in verdict.Lanes)
        {
            summary.Append("| ").Append(lane.Lane)
                .Append(" | ").Append(lane.Enabled ? "yes" : "no")
                .Append(" | ").Append(lane.Result)
                .Append(" | ").Append(lane.Passing ? "pass" : "fail")
                .Append(" | ").Append(lane.Reason)
                .Append(" |\n");
        }

        string[] failing = verdict.Lanes.Where(lane => !lane.Passing).Select(lane => lane.Lane).ToArray();
        summary.Append('\n').Append(failing.Length == 0
            ? "**Verdict: pass.** Every enabled lane succeeded.\n"
            : $"**Verdict: fail.** Failing lanes: {string.Join(", ", failing)}\n");
        return summary.Append('\n').ToString();
    }

    private static bool TryReadArguments(
        string[] args, out string needsPath, out string enabledLanes, out string? summaryPath)
    {
        needsPath = string.Empty;
        enabledLanes = string.Empty;
        summaryPath = null;
        bool shapeIsValid = args.Length == 3
            || (args.Length == 5 && string.Equals(args[3], "--summary", StringComparison.Ordinal) && args[4].Length > 0);
        if (!shapeIsValid || !string.Equals(args[0], Command, StringComparison.Ordinal))
        {
            return false;
        }

        needsPath = args[1];
        enabledLanes = args[2];
        summaryPath = args.Length == 5 ? args[4] : null;
        return true;
    }

    /// <summary>Keeps rejected identifiers from writing control characters or workflow commands to the log.</summary>
    private static string Printable(string value) =>
        new(value.Take(64).Select(character => char.IsControl(character) || character == ':' ? '?' : character).ToArray());

    [GeneratedRegex("^[a-z][a-z0-9-]{0,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex LaneIdPattern();
}

/// <summary>The decision over every lane job, or the reasons the input was rejected.</summary>
public sealed record RequiredCheckVerdict(IReadOnlyList<LaneVerdict> Lanes, IReadOnlyList<string> InputErrors)
{
    public bool IsPassing => InputErrors.Count == 0 && Lanes.Count > 0 && Lanes.All(lane => lane.Passing);

    public int ExitCode => InputErrors.Count > 0
        ? RequiredCheckDecision.InputRejected
        : IsPassing ? RequiredCheckDecision.Passed : RequiredCheckDecision.LaneFailed;

    public static RequiredCheckVerdict Rejected(IReadOnlyList<string> errors) => new([], errors);
}

/// <summary>One lane job's result and whether it lets the required check pass.</summary>
public sealed record LaneVerdict
{
    public required string Lane { get; init; }

    public required string Result { get; init; }

    public required bool Enabled { get; init; }

    public required bool Passing { get; init; }

    public required string Reason { get; init; }

    internal static LaneVerdict Create(string lane, string result, bool enabled, bool passing, string reason) =>
        new() { Lane = lane, Result = result, Enabled = enabled, Passing = passing, Reason = reason };
}
