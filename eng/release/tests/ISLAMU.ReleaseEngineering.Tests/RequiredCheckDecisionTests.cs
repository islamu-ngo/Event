using System.Text.Json.Nodes;

namespace ISLAMU.ReleaseEngineering.Tests;

/// <summary>
/// The required <c>Build &amp; Test</c> check is decided from every lane job's result. GitHub reports a skipped
/// job as success, so these tests pin the only ways the check may pass: every lane succeeded, or a lane was
/// skipped because the caller disabled it. Every other outcome, and every malformed input, fails closed.
/// </summary>
public sealed class RequiredCheckDecisionTests
{
    private const string FastLane = "fast-tests";
    private const string IntegrationLane = "integration-tests";
    private const string ProviderLane = "database-provider-matrix";
    private const string EveryLane = FastLane + "," + IntegrationLane + "," + ProviderLane;

    [Test]
    public async Task EveryEnabledLaneSucceedingPassesTheRequiredCheck()
    {
        Decision decision = await Decide(
            Needs((FastLane, "success"), (IntegrationLane, "success"), (ProviderLane, "success")), EveryLane);

        await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.Passed);
        await Assert.That(decision.Output).EndsWith("required-check=pass" + Environment.NewLine);
    }

    [Test]
    [Arguments("failure", "failed")]
    [Arguments("cancelled", "was cancelled")]
    public async Task FailedOrCancelledLaneFailsTheRequiredCheck(string result, string reason)
    {
        Decision decision = await Decide(
            Needs((FastLane, "success"), (IntegrationLane, result), (ProviderLane, "success")), EveryLane);

        await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.LaneFailed);
        await Assert.That(decision.Output).Contains($"fail: {IntegrationLane}: {reason}");
        await Assert.That(decision.Output).EndsWith("required-check=fail" + Environment.NewLine);
    }

    [Test]
    public async Task SkippedLaneThatTheCallerEnabledFailsTheRequiredCheck()
    {
        Decision decision = await Decide(
            Needs((FastLane, "success"), (IntegrationLane, "skipped"), (ProviderLane, "skipped")), EveryLane);

        await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.LaneFailed);
        await Assert.That(decision.Output).Contains($"fail: {IntegrationLane}: skipped while its lane is enabled");
        await Assert.That(decision.Output).Contains($"fail: {ProviderLane}: skipped while its lane is enabled");
    }

    [Test]
    public async Task SkippedLaneThatTheCallerDisabledPasses()
    {
        Decision decision = await Decide(
            Needs((FastLane, "success"), (IntegrationLane, "skipped"), (ProviderLane, "skipped")), FastLane);

        await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.Passed);
        await Assert.That(decision.Output).Contains($"pass: {IntegrationLane}: skipped because the caller disabled this lane");
    }

    [Test]
    [Arguments("not json")]
    [Arguments("[]")]
    [Arguments("{}")]
    [Arguments("{\"fast-tests\":\"success\"}")]
    [Arguments("{\"fast-tests\":{}}")]
    [Arguments("{\"fast-tests\":{\"result\":1}}")]
    [Arguments("{\"fast-tests\":{\"result\":\"neutral\"}}")]
    [Arguments("{\"fast-tests\":{\"result\":\"success\"},\"fast-tests\":{\"result\":\"success\"}}")]
    [Arguments("{\"Fast Tests\":{\"result\":\"success\"}}")]
    public async Task MalformedNeedsFailClosed(string needsJson)
    {
        Decision decision = await Decide(needsJson, FastLane);

        await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.InputRejected);
        await Assert.That(decision.Output).Contains("input_error: ");
        await Assert.That(decision.Output).EndsWith("required-check=fail" + Environment.NewLine);
    }

    [Test]
    [Arguments("")]
    [Arguments("fast-tests,missing-lane")]
    [Arguments("fast-tests,,integration-tests")]
    [Arguments("fast-tests,fast-tests")]
    [Arguments("Fast Tests")]
    public async Task EnabledLanesThatDoNotNameDistinctNeedsFailClosed(string enabledLanes)
    {
        Decision decision = await Decide(
            Needs((FastLane, "success"), (IntegrationLane, "success"), (ProviderLane, "success")), enabledLanes);

        await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.InputRejected);
        await Assert.That(decision.Output).EndsWith("required-check=fail" + Environment.NewLine);
    }

    [Test]
    public async Task UnreadableNeedsFileFailsClosed()
    {
        using var output = new StringWriter();

        int code = RequiredCheckDecision.Run(
            [RequiredCheckDecision.Command, Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json"), FastLane],
            output);

        await Assert.That(code).IsEqualTo(RequiredCheckDecision.InputRejected);
        await Assert.That(output.ToString()).EndsWith("required-check=fail" + Environment.NewLine);
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(4)]
    [Arguments(6)]
    public async Task WrongArgumentShapeIsAUsageError(int argumentCount)
    {
        string[] arguments = [RequiredCheckDecision.Command, "needs.json", FastLane, "--summary", "summary.md", "extra"];
        using var output = new StringWriter();

        int code = RequiredCheckDecision.Run(arguments[..argumentCount], output);

        await Assert.That(code).IsEqualTo(Program.UsageError);
        await Assert.That(output.ToString()).Contains("usage: release-engine decide-required-check");
    }

    [Test]
    public async Task UnknownOptionIsAUsageError()
    {
        using var output = new StringWriter();

        int code = RequiredCheckDecision.Run([RequiredCheckDecision.Command, "needs.json", FastLane, "--report", "summary.md"], output);

        await Assert.That(code).IsEqualTo(Program.UsageError);
    }

    [Test]
    public async Task SummaryAppendsOneRowPerLaneAndNamesEveryFailingLane()
    {
        string directory = CreateDirectory();
        try
        {
            string summary = Path.Combine(directory, "summary.md");
            await File.WriteAllTextAsync(summary, "## Earlier step" + Environment.NewLine);

            Decision decision = await Decide(
                Needs((FastLane, "failure"), (IntegrationLane, "skipped"), (ProviderLane, "success")), EveryLane, summary);

            string text = await File.ReadAllTextAsync(summary);
            await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.LaneFailed);
            await Assert.That(text).StartsWith("## Earlier step");
            await Assert.That(text).Contains($"| {FastLane} | yes | failure | fail | failed |");
            await Assert.That(text).Contains($"| {IntegrationLane} | yes | skipped | fail | skipped while its lane is enabled |");
            await Assert.That(text).Contains($"| {ProviderLane} | yes | success | pass | succeeded |");
            await Assert.That(text).Contains($"Failing lanes: {FastLane}, {IntegrationLane}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task SummaryRecordsWhyMalformedInputFailedClosed()
    {
        string directory = CreateDirectory();
        try
        {
            string summary = Path.Combine(directory, "summary.md");

            Decision decision = await Decide("[]", FastLane, summary);

            string text = await File.ReadAllTextAsync(summary);
            await Assert.That(decision.ExitCode).IsEqualTo(RequiredCheckDecision.InputRejected);
            await Assert.That(text).Contains("Input rejected");
            await Assert.That(text).Contains("needs JSON: must be an object keyed by job id");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task LaneOutputIsOrdinalAndDeterministic()
    {
        Decision decision = await Decide(
            Needs((IntegrationLane, "success"), (FastLane, "success"), (ProviderLane, "success")), EveryLane);

        await Assert.That(decision.Output).IsEqualTo(string.Join(
            Environment.NewLine,
            $"pass: {ProviderLane}: succeeded",
            $"pass: {FastLane}: succeeded",
            $"pass: {IntegrationLane}: succeeded",
            "required-check=pass",
            string.Empty));
    }

    [Test]
    public async Task ProgramDispatchesTheDecisionCommand()
    {
        string directory = CreateDirectory();
        try
        {
            string needs = Path.Combine(directory, "needs.json");
            await File.WriteAllTextAsync(needs, Needs((FastLane, "cancelled")));
            using var output = new StringWriter();

            int code = Program.Run([RequiredCheckDecision.Command, needs, FastLane], output);

            await Assert.That(code).IsEqualTo(RequiredCheckDecision.LaneFailed);
            await Assert.That(output.ToString()).Contains($"fail: {FastLane}: was cancelled");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<Decision> Decide(string needsJson, string enabledLanes, string? summaryPath = null)
    {
        string directory = CreateDirectory();
        try
        {
            string needs = Path.Combine(directory, "needs.json");
            await File.WriteAllTextAsync(needs, needsJson);
            string[] arguments = summaryPath is null
                ? [RequiredCheckDecision.Command, needs, enabledLanes]
                : [RequiredCheckDecision.Command, needs, enabledLanes, "--summary", summaryPath];
            using var output = new StringWriter();

            int code = RequiredCheckDecision.Run(arguments, output);

            return new Decision(code, output.ToString());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string Needs(params (string Lane, string Result)[] lanes)
    {
        var needs = new JsonObject();
        foreach ((string lane, string result) in lanes)
        {
            needs[lane] = new JsonObject { ["result"] = result, ["outputs"] = new JsonObject() };
        }

        return needs.ToJsonString();
    }

    private static string CreateDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"required-check-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed record Decision(int ExitCode, string Output);
}
