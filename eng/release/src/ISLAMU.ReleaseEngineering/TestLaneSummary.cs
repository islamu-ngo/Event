using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace ISLAMU.ReleaseEngineering;

/// <summary>
/// Writes one evidence row per test lane of a workflow job: the step outcome; the executed, passed and failed
/// counts and the duration from the lane's TRX file; the declared <c>--minimum-expected-tests</c> floor; and whether
/// the TRX file exists.
/// </summary>
/// <remarks>
/// The floor and TRX file name are read from the workflow's own <c>dotnet test</c> commands, so the summary cannot
/// drift from the commands it describes. This is evidence only: <see cref="RequiredCheckDecision"/> decides the check.
/// </remarks>
public static partial class TestLaneSummary
{
    public const string Command = "summarize-test-lanes";
    public const string Usage = Command + " <workflow-file> <job-id> <steps-json-file> <results-root> [--summary <path>]";

    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static int Run(string[] args, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        bool shapeIsValid = args.Length == 5
            || (args.Length == 7 && string.Equals(args[5], "--summary", StringComparison.Ordinal) && args[6].Length > 0);
        if (!shapeIsValid || !string.Equals(args[0], Command, StringComparison.Ordinal))
        {
            output.WriteLine($"usage: release-engine {Usage}");
            return Program.UsageError;
        }

        string jobId = args[2];
        IReadOnlyList<TestLane> lanes;
        try
        {
            lanes = ReadLanes(File.ReadAllText(args[1]), jobId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or YamlException or InvalidDataException)
        {
            output.WriteLine($"input_error: workflow: {exception.Message}");
            return RequiredCheckDecision.InputRejected;
        }

        string markdown = Render(jobId, lanes, ReadOutcomes(args[3]), args[4]);
        output.Write(markdown);
        if (args.Length == 7)
        {
            File.AppendAllText(args[6], markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return Program.Success;
    }

    private static List<TestLane> ReadLanes(string workflow, string jobId)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(workflow));
        var root = yaml.Documents.Single().RootNode as YamlMappingNode;
        YamlSequenceNode? steps = root?.Children.TryGetValue(new YamlScalarNode("jobs"), out YamlNode? jobs) == true
            && jobs is YamlMappingNode jobMap
            && jobMap.Children.TryGetValue(new YamlScalarNode(jobId), out YamlNode? job)
            && job is YamlMappingNode jobNode
            && jobNode.Children.TryGetValue(new YamlScalarNode("steps"), out YamlNode? stepNode)
                ? stepNode as YamlSequenceNode
                : null;
        if (steps is null)
        {
            throw new InvalidDataException($"job '{jobId}' has no steps");
        }

        var lanes = new List<TestLane>();
        foreach (YamlMappingNode step in steps.Children.OfType<YamlMappingNode>())
        {
            string run = (Scalar(step, "run") ?? string.Empty).Replace("\\\n", " ", StringComparison.Ordinal);
            if (!TestInvocationPattern().IsMatch(run))
            {
                continue;
            }

            Match floor = FloorPattern().Match(run);
            Match trx = TrxPattern().Match(run);
            lanes.Add(new TestLane(
                Scalar(step, "name") ?? Scalar(step, "id") ?? "unnamed step",
                Scalar(step, "id"),
                floor.Success ? int.Parse(floor.Groups["floor"].Value, CultureInfo.InvariantCulture) : null,
                trx.Success ? trx.Groups["name"].Value : null));
        }

        return lanes;
    }

    /// <summary>Reads each step id's outcome from <c>toJSON(steps)</c>; <see langword="null"/> when unreadable.</summary>
    private static Dictionary<string, string>? ReadOutcomes(string stepsJsonPath)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(stepsJsonPath));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var outcomes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty step in document.RootElement.EnumerateObject())
            {
                if (step.Value.ValueKind == JsonValueKind.Object
                    && step.Value.TryGetProperty("outcome", out JsonElement outcome)
                    && outcome.ValueKind == JsonValueKind.String)
                {
                    outcomes[step.Name] = outcome.GetString()!;
                }
            }

            return outcomes;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            return null;
        }
    }

    private static string Render(string jobId, IReadOnlyList<TestLane> lanes, Dictionary<string, string>? outcomes, string resultsRoot)
    {
        var markdown = new StringBuilder();
        markdown.Append("## Test lanes: ").Append(jobId).Append("\n\n");
        markdown.Append("| Lane | Step outcome | Executed | Passed | Failed | Floor | Duration | TRX |\n");
        markdown.Append("|---|---|---|---|---|---|---|---|\n");
        foreach (TestLane lane in lanes)
        {
            string outcome = outcomes is null ? "unknown"
                : lane.StepId is not null && outcomes.TryGetValue(lane.StepId, out string? value) ? value
                : "not run";
            TrxResult? result = lane.TrxFileName is null ? null : FindTrx(resultsRoot, lane.TrxFileName);
            string executed = result is null ? "—"
                : lane.Floor is int floor && result.Executed < floor ? $"{result.Executed} (below floor)"
                : result.Executed.ToString(CultureInfo.InvariantCulture);
            markdown.Append("| ").Append(lane.Name)
                .Append(" | ").Append(outcome)
                .Append(" | ").Append(executed)
                .Append(" | ").Append(result?.Passed.ToString(CultureInfo.InvariantCulture) ?? "—")
                .Append(" | ").Append(result?.Failed.ToString(CultureInfo.InvariantCulture) ?? "—")
                .Append(" | ").Append(lane.Floor?.ToString(CultureInfo.InvariantCulture) ?? "none")
                .Append(" | ").Append(result?.Duration is TimeSpan duration ? $"{Math.Round(duration.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s" : "—")
                .Append(" | ").Append(lane.TrxFileName is null ? "not declared" : result is null ? "missing" : "present")
                .Append(" |\n");
        }

        return markdown.Append('\n').ToString();
    }

    private static TrxResult? FindTrx(string resultsRoot, string fileName)
    {
        string? path;
        try
        {
            path = Directory.EnumerateFiles(resultsRoot, fileName, new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MatchType = MatchType.Simple,
                MatchCasing = MatchCasing.CaseSensitive,
            }).Order(StringComparer.Ordinal).FirstOrDefault();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        if (path is null)
        {
            return null;
        }

        try
        {
            using XmlReader reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            XDocument document = XDocument.Load(reader);
            XNamespace ns = TrxNamespace;
            XElement? counters = document.Root?.Element(ns + "ResultSummary")?.Element(ns + "Counters");
            XElement? times = document.Root?.Element(ns + "Times");
            if (counters is null)
            {
                return null;
            }

            return new TrxResult(
                Count(counters, "executed"),
                Count(counters, "passed"),
                Count(counters, "failed"),
                Duration(times));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }
    }

    private static int Count(XElement counters, string name) =>
        int.TryParse((string?)counters.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 0;

    private static TimeSpan? Duration(XElement? times) =>
        DateTimeOffset.TryParse((string?)times?.Attribute("start"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset start)
        && DateTimeOffset.TryParse((string?)times?.Attribute("finish"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset finish)
            ? finish - start
            : null;

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value) && value is YamlScalarNode scalar ? scalar.Value : null;

    [GeneratedRegex(@"(?<![\w./-])dotnet\s+test\b", RegexOptions.CultureInvariant)]
    private static partial Regex TestInvocationPattern();

    [GeneratedRegex(@"--minimum-expected-tests\s+(?<floor>[0-9]{1,9})\b", RegexOptions.CultureInvariant)]
    private static partial Regex FloorPattern();

    [GeneratedRegex(@"--report-trx-filename\s+""?(?<name>[A-Za-z0-9._-]+\.trx)""?", RegexOptions.CultureInvariant)]
    private static partial Regex TrxPattern();

    private sealed record TestLane(string Name, string? StepId, int? Floor, string? TrxFileName);

    private sealed record TrxResult(int Executed, int Passed, int Failed, TimeSpan? Duration);
}
