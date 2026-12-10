namespace ISLAMU.ReleaseEngineering.Tests;

/// <summary>
/// The lane summary is the evidence a reviewer reads when the required check fails: every <c>dotnet test</c> step
/// of the job gets one row with its outcome, executed count, declared floor, duration and whether its TRX exists.
/// </summary>
public sealed class TestLaneSummaryTests
{
    private const string Workflow = """
        name: fixture
        on: workflow_call
        jobs:
          lanes:
            runs-on: ubuntu-latest
            steps:
              - name: Build
                id: build
                run: dotnet build --configuration Release
              - name: Unit Tests — Domain
                id: test_domain
                run: dotnet test --project tests/Domain.csproj --no-build -- --report-trx --report-trx-filename Domain.trx --minimum-expected-tests 3
              - name: Harness Tests
                id: test_harness
                run: |
                  dotnet test --project tests/Harness.csproj \
                    --no-build -- --minimum-expected-tests 5 \
                    --report-trx --report-trx-filename Harness.trx
              - name: Unfloored Tests
                id: test_unfloored
                run: dotnet test --project tests/Unfloored.csproj --no-build
          other:
            runs-on: ubuntu-latest
            steps:
              - name: Other Tests
                id: test_other
                run: dotnet test --project tests/Other.csproj --no-build -- --minimum-expected-tests 1
        """;

    [Test]
    public async Task EveryTestStepOfTheJobGetsOneRowWithCountsFloorAndDuration()
    {
        using var fixture = new SummaryFixture();
        fixture.WriteTrx("bin/TestResults/Domain.trx", executed: 3, passed: 3, failed: 0, seconds: 12);
        fixture.WriteSteps("""{"build":{"outcome":"success"},"test_domain":{"outcome":"success"},"test_harness":{"outcome":"failure"}}""");

        Result result = fixture.Run("lanes");

        await Assert.That(result.ExitCode).IsEqualTo(Program.Success);
        await Assert.That(result.Output).Contains("| Unit Tests — Domain | success | 3 | 3 | 0 | 3 | 12 s | present |");
        await Assert.That(result.Output).Contains("| Harness Tests | failure | — | — | — | 5 | — | missing |");
        await Assert.That(result.Output).Contains("| Unfloored Tests | not run | — | — | — | none | — | not declared |");
        await Assert.That(result.Output).DoesNotContain("Other Tests");
        await Assert.That(result.Output).DoesNotContain("| Build |");
    }

    [Test]
    public async Task LaneThatRanFewerTestsThanItsFloorIsFlagged()
    {
        using var fixture = new SummaryFixture();
        fixture.WriteTrx("TestResults/Harness.trx", executed: 2, passed: 2, failed: 0, seconds: 1);
        fixture.WriteSteps("""{"test_harness":{"outcome":"failure"}}""");

        Result result = fixture.Run("lanes");

        await Assert.That(result.Output).Contains("| Harness Tests | failure | 2 (below floor) | 2 | 0 | 5 | 1 s | present |");
    }

    [Test]
    public async Task SummaryIsAppendedToTheStepSummaryFile()
    {
        using var fixture = new SummaryFixture();
        fixture.WriteSteps("{}");
        string summary = fixture.PathOf("summary.md");
        await File.WriteAllTextAsync(summary, "## Earlier step\n");

        Result result = fixture.Run("lanes", summary);

        string text = await File.ReadAllTextAsync(summary);
        await Assert.That(result.ExitCode).IsEqualTo(Program.Success);
        await Assert.That(text).StartsWith("## Earlier step\n## Test lanes: lanes");
    }

    [Test]
    public async Task UnreadableStepOutcomesStillProduceEveryRow()
    {
        using var fixture = new SummaryFixture();
        fixture.WriteSteps("not json");

        Result result = fixture.Run("lanes");

        await Assert.That(result.ExitCode).IsEqualTo(Program.Success);
        await Assert.That(result.Output).Contains("| Unit Tests — Domain | unknown |");
    }

    [Test]
    public async Task UnknownJobIsRejected()
    {
        using var fixture = new SummaryFixture();
        fixture.WriteSteps("{}");

        Result result = fixture.Run("missing-job");

        await Assert.That(result.ExitCode).IsEqualTo(RequiredCheckDecision.InputRejected);
        await Assert.That(result.Output).Contains("input_error: workflow: job 'missing-job' has no steps");
    }

    [Test]
    public async Task WrongArgumentShapeIsAUsageError()
    {
        using var output = new StringWriter();

        int code = Program.Run([TestLaneSummary.Command, "workflow.yml", "lanes"], output);

        await Assert.That(code).IsEqualTo(Program.UsageError);
        await Assert.That(output.ToString()).Contains("usage: release-engine summarize-test-lanes");
    }

    private sealed record Result(int ExitCode, string Output);

    private sealed class SummaryFixture : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), $"lane-summary-{Guid.NewGuid():N}");

        public SummaryFixture()
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(PathOf("workflow.yml"), Workflow);
        }

        public string PathOf(string relative) => Path.Combine(root, relative);

        public void WriteSteps(string json) => File.WriteAllText(PathOf("steps.json"), json);

        public void WriteTrx(string relative, int executed, int passed, int failed, int seconds)
        {
            string path = PathOf(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"""
                <?xml version="1.0" encoding="utf-8"?>
                <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
                  <Times creation="2026-12-06T10:00:00Z" start="2026-12-06T10:00:00Z" finish="2026-12-06T10:00:{seconds:00}Z" />
                  <ResultSummary outcome="Completed">
                    <Counters total="{executed}" executed="{executed}" passed="{passed}" failed="{failed}" />
                  </ResultSummary>
                </TestRun>
                """);
        }

        public Result Run(string job, string? summary = null)
        {
            string[] arguments = summary is null
                ? [TestLaneSummary.Command, PathOf("workflow.yml"), job, PathOf("steps.json"), root]
                : [TestLaneSummary.Command, PathOf("workflow.yml"), job, PathOf("steps.json"), root, "--summary", summary];
            using var output = new StringWriter();
            int code = Program.Run(arguments, output);
            return new Result(code, output.ToString());
        }

        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
