using System.Text;
using System.Xml.Linq;
using Explore.AssuranceAudit.Verification;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationEvidenceTests
{
    private const string AssemblyName = "Event.EvidenceFixture.Tests";
    private const string AssemblyPath = "/fixture/output/Event.EvidenceFixture.Tests.dll";
    private const string OtherAssemblyPath = "/fixture/output/Event.Unselected.Tests.dll";
    private const string ClassName = "Event.EvidenceFixture.Tests.ReadinessTests";
    private const string MethodName = "ChecksReadiness";
    private const string FirstId = "00000000-0000-4000-8000-000000000001";
    private const string SecondId = "00000000-0000-4000-8000-000000000002";
    private const string SubstituteId = "00000000-0000-4000-8000-000000000003";
    private const string FirstExecution = "00000000-0000-4000-8000-000000000011";
    private const string SecondExecution = "00000000-0000-4000-8000-000000000012";
    private const string Canary = "synthetic-trx-output-canary-do-not-echo";
    private static readonly XNamespace Trx = CompleteReport().Elements().Single().Name.Namespace;
    private static readonly XName Result = Trx + "UnitTestResult";
    private static readonly XName Summary = Trx + "ResultSummary";
    private const string Incomplete = "incomplete";
    private const string Passed = "passed";
    private static readonly DateTimeOffset Started = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Ended = Started.AddMinutes(1);
    private static readonly IReadOnlyDictionary<Guid, string> Expected = new Dictionary<Guid, string>
    {
        [Guid.Parse(FirstId)] = ClassName + "." + MethodName,
        [Guid.Parse(SecondId)] = ClassName + "." + MethodName
    };

    [Test]
    public async Task CompleteReportAcceptsDistinctDataRowIdsForTheSameMethod()
    {
        await Assert.That(Read(CompleteReport())).IsEqualTo(Passed);
    }

    /// <summary>EVENT-6909: matching local names do not establish native TRX identity.</summary>
    [Test]
    public async Task ForeignRootNamespaceCannotCertifyPassingCases()
    {
        var report = CompleteReport();
        var root = report.Elements().Single();
        root.Name = XNamespace.Get("urn:other-runner") + "TestRun";
        root.SetAttributeValue("xmlns", "urn:other-runner");
        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task EqualCountSubstitutionDoesNotProveTheSelectedCasesRan()
    {
        var report = CompleteReport();
        report.Descendants(Result).Last().SetAttributeValue("testId", SubstituteId);
        report.Descendants(Trx + "UnitTest").Last().SetAttributeValue("id", SubstituteId);
        report.Descendants(Trx + "TestEntry").Last().SetAttributeValue("testId", SubstituteId);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task CompleteAssertionFailureReturnsOnlyTheFailedVerdict()
    {
        var report = CompleteReport();
        var result = report.Descendants(Result).Last();
        result.SetAttributeValue("outcome", "Failed");
        result.Add(new XElement(Trx + "Output",
            new XElement(Trx + "StdOut", Canary),
            new XElement(Trx + "StdErr", Canary),
            new XElement(Trx + "ErrorInfo",
                new XElement(Trx + "Message", "Assertion failed: " + Canary),
                new XElement(Trx + "StackTrace", Canary))));
        report.Descendants(Summary).Single().SetAttributeValue("outcome", "Failed");
        var counters = report.Descendants(Trx + "Counters").Single();
        counters.SetAttributeValue(Passed, 1);
        counters.SetAttributeValue("failed", 1);

        await Assert.That(Read(report)).IsEqualTo("failed");
    }

    [Test]
    [Arguments("NotExecuted", "notExecuted", "1")]
    [Arguments("Error", "error", "2")]
    public async Task SkipOrRunnerErrorIsNotEvidenceOfAnAssertionFailure(
        string outcome, string counter, string executed)
    {
        var report = CompleteReport();
        report.Descendants(Result).Last().SetAttributeValue("outcome", outcome);
        report.Descendants(Summary).Single().SetAttributeValue("outcome", "Failed");
        var counters = report.Descendants(Trx + "Counters").Single();
        counters.SetAttributeValue(Passed, 1);
        counters.SetAttributeValue("executed", executed);
        counters.SetAttributeValue(counter, 1);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task RunLevelErrorCannotBeHiddenByPassingCaseCounters()
    {
        var report = CompleteReport();
        report.Descendants(Summary).Single().Add(
            new XElement(Trx + "RunInfos",
                new XElement(Trx + "RunInfo",
                    new XAttribute("computerName", "fixture-workstation"),
                    new XAttribute("outcome", "Error"),
                    new XAttribute("timestamp", "2026-12-17T12:00:25.0000000+00:00"),
                    new XElement(Trx + "Text", Canary))));

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    [Arguments("total", "3")]
    [Arguments("executed", "1")]
    [Arguments("passed", "0")]
    [Arguments("failed", "-1")]
    [Arguments("total", "9223372036854775808")]
    [Arguments("passed", "two")]
    public async Task InconsistentOrMalformedCountersInvalidatePassingRows(string counter, string value)
    {
        var report = CompleteReport();
        report.Descendants(Trx + "Counters").Single().SetAttributeValue(counter, value);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    [Arguments("start", "not-a-timestamp")]
    [Arguments("start", "2026-12-17T11:00:00.0000000+00:00")]
    [Arguments("finish", "2026-12-17T12:00:00.0000000+00:00")]
    [Arguments("finish", "2026-12-17T13:00:00.0000000+00:00")]
    public async Task RunTimestampsMustDescribeAnOrderedRunInsideTheInvocation(string attribute, string value)
    {
        var report = CompleteReport();
        report.Descendants(Trx + "Times").Single().SetAttributeValue(attribute, value);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    [Arguments("UnitTestResult", "testId")]
    [Arguments("UnitTest", "id")]
    [Arguments("TestEntry", "testId")]
    public async Task DuplicateIdentitiesAreIncompleteEvenWhenTheElementCountMatches(string element, string idAttribute)
    {
        var report = CompleteReport();
        report.Descendants(Trx + element).Last().SetAttributeValue(idAttribute, FirstId);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    [Arguments("UnitTestResult")]
    [Arguments("UnitTest")]
    [Arguments("TestEntry")]
    public async Task MissingIdentityRecordIsIncomplete(string element)
    {
        var report = CompleteReport();
        report.Descendants(Trx + element).Last().Remove();

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    [Arguments("UnitTest", "storage")]
    [Arguments("TestMethod", "codeBase")]
    public async Task MatchingIdsAndMethodNamesFromAnotherAssemblyAreIncomplete(string element, string attribute)
    {
        var report = CompleteReport();
        report.Descendants(Trx + element).Last().SetAttributeValue(attribute, OtherAssemblyPath);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task SameNamedAssemblyInAnotherDirectoryIsNotTheSelectedBinary()
    {
        var report = CompleteReport();
        foreach (var attribute in report.Descendants().Attributes().Where(a => a.Name == "storage" || a.Name == "codeBase"))
            attribute.Value = "/other/" + AssemblyName + ".dll";
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(report.ToString()));
        await Assert.That(TrxEvidenceReader.Read(input, AssemblyPath, Expected, Started, Ended)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task MatchingIdsFromAnotherMethodAreIncomplete()
    {
        var report = CompleteReport();
        report.Descendants(Trx + "TestMethod").Last().SetAttributeValue("name", "UnselectedMethod");

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task SwappedDataRowExecutionIdsCannotPassByMatchingIndependentIdSets()
    {
        var report = CompleteReport();
        var results = report.Descendants(Result).ToArray();
        results[0].SetAttributeValue("executionId", SecondExecution);
        results[1].SetAttributeValue("executionId", FirstExecution);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task PassingRowsWithoutAFinalSummaryAreIncomplete()
    {
        var report = CompleteReport();
        report.Descendants(Summary).Single().Remove();

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task TruncatedReportIsIncomplete()
    {
        string report = CompleteReport().ToString(SaveOptions.DisableFormatting);

        await Assert.That(Read(report[..^"</TestRun>".Length])).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task DtdIsRejectedEvenWhenNoEntityIsExpanded()
    {
        string report = "<!DOCTYPE TestRun [<!ENTITY unused 'synthetic'>]>" +
            CompleteReport().ToString(SaveOptions.DisableFormatting);

        await Assert.That(Read(report)).IsEqualTo(Incomplete);
    }

    [Test]
    public async Task OversizedWellFormedReportIsIncompleteEvenWhenTheEvidencePrecedesThePadding()
    {
        const int paddingBlocks = 32 * 1024;
        var padding = Encoding.UTF8.GetBytes(new string('x', 1024));
        using var report = new MemoryStream((paddingBlocks + 8) * padding.Length);
        await report.WriteAsync(Encoding.UTF8.GetBytes(CompleteReport().ToString(SaveOptions.DisableFormatting)));
        report.Write("<!--"u8);
        for (int i = 0; i < paddingBlocks; i++)
        {
            await report.WriteAsync(padding);
        }

        report.Write("-->"u8);
        report.Position = 0;

        await Assert.That(TrxEvidenceReader.Read(report, AssemblyPath, Expected, Started, Ended))
            .IsEqualTo(Incomplete);
    }

    [Test]
    public async Task PassingOutputCanaryIsNeitherInterpretedAsEvidenceNorReturned()
    {
        var report = CompleteReport();
        report.Descendants(Result).First().Add(
            new XElement(Trx + "Output",
                new XElement(Trx + "StdOut", Canary + " <UnitTestResult outcome=\"Failed\" />"),
                new XElement(Trx + "StdErr", Canary)));

        await Assert.That(Read(report)).IsEqualTo(Passed);
    }

    private static string Read(XDocument report) => Read(report.ToString(SaveOptions.DisableFormatting));

    private static string Read(string report)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(report), writable: false);
        return TrxEvidenceReader.Read(input, AssemblyPath, Expected, Started, Ended);
    }

    private static XDocument CompleteReport() => XDocument.Parse($"""
        <TestRun id="00000000-0000-4000-8000-000000000021" name="synthetic run" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Times creation="2026-12-17T12:00:01.0000000+00:00" queuing="2026-12-17T12:00:01.0000000+00:00"
                 start="2026-12-17T12:00:02.0000000+00:00" finish="2026-12-17T12:00:30.0000000+00:00" />
          <Results>
            <UnitTestResult executionId="{FirstExecution}" testId="{FirstId}" testName="{MethodName}(row: 1)"
                            computerName="fixture-workstation" duration="00:00:01.0000000"
                            startTime="2026-12-17T12:00:10.0000000+00:00" endTime="2026-12-17T12:00:11.0000000+00:00"
                            testType="13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b" outcome="Passed"
                            testListId="8c84fa94-04c1-424b-9868-57a2d4851a1d" relativeResultsDirectory="{FirstExecution}" />
            <UnitTestResult executionId="{SecondExecution}" testId="{SecondId}" testName="{MethodName}(row: 2)"
                            computerName="fixture-workstation" duration="00:00:01.0000000"
                            startTime="2026-12-17T12:00:12.0000000+00:00" endTime="2026-12-17T12:00:13.0000000+00:00"
                            testType="13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b" outcome="Passed"
                            testListId="8c84fa94-04c1-424b-9868-57a2d4851a1d" relativeResultsDirectory="{SecondExecution}" />
          </Results>
          <TestDefinitions>
            <UnitTest name="{MethodName}(row: 1)" storage="{AssemblyPath}" id="{FirstId}">
              <Execution id="{FirstExecution}" />
              <TestMethod codeBase="{AssemblyPath}" adapterTypeName="executor://tunit" className="{ClassName}" name="{MethodName}" />
            </UnitTest>
            <UnitTest name="{MethodName}(row: 2)" storage="{AssemblyPath}" id="{SecondId}">
              <Execution id="{SecondExecution}" />
              <TestMethod codeBase="{AssemblyPath}" adapterTypeName="executor://tunit" className="{ClassName}" name="{MethodName}" />
            </UnitTest>
          </TestDefinitions>
          <TestEntries>
            <TestEntry testId="{FirstId}" executionId="{FirstExecution}" testListId="8c84fa94-04c1-424b-9868-57a2d4851a1d" />
            <TestEntry testId="{SecondId}" executionId="{SecondExecution}" testListId="8c84fa94-04c1-424b-9868-57a2d4851a1d" />
          </TestEntries>
          <TestLists>
            <TestList name="Results Not in a List" id="8c84fa94-04c1-424b-9868-57a2d4851a1d" />
          </TestLists>
          <ResultSummary outcome="Completed">
            <Counters total="2" executed="2" passed="2" failed="0" error="0" timeout="0" aborted="0"
                      inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="0"
                      disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
          </ResultSummary>
        </TestRun>
        """);
}
