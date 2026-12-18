using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Explore.AssuranceAudit.Verification;

internal static class TrxEvidenceReader
{
    private const int MaxReportCharacters = 8 * 1024 * 1024;
    private const string Incomplete = "incomplete";
    // XML namespace identifier, not a network endpoint. Changing its scheme rejects native TRX.
    private static readonly XName TestRun = XName.Get("{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}TestRun");
    private static readonly XNamespace Trx = TestRun.Namespace;

    internal static string Read(
        Stream input, string assembly, IReadOnlyDictionary<Guid, string> expected,
        DateTimeOffset started, DateTimeOffset ended) =>
        ReadValidated(input, assembly, expected.Count, started, ended,
            actual => actual.All(pair =>
                expected.TryGetValue(pair.Key, out string? name) &&
                string.Equals(name, pair.Value, StringComparison.Ordinal)));

    internal static string ReadFrozen(
        Stream input, string assembly, string expectedDigest, int minimum,
        DateTimeOffset started, DateTimeOffset ended) =>
        ReadValidated(input, assembly, minimum, started, ended,
            actual => string.Equals(Digest(actual), expectedDigest, StringComparison.Ordinal));

    private static string ReadValidated(
        Stream input, string assembly, int expectedCount, DateTimeOffset started, DateTimeOffset ended,
        Func<IReadOnlyDictionary<Guid, string>, bool> matches)
    {
        if (!input.CanRead || string.IsNullOrWhiteSpace(assembly) || expectedCount <= 0 || started > ended)
        {
            return Incomplete;
        }

        try
        {
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxReportCharacters,
                IgnoreComments = true
            });
            var root = XDocument.Load(reader).Root;
            if (root is null || root.Name != TestRun ||
                SingleChild(root, "Times") is not { } times ||
                !TryTimestamp(times, "start", out var runStart) ||
                !TryTimestamp(times, "finish", out var runFinish) ||
                runStart < started || runFinish > ended || runStart > runFinish ||
                SingleChild(root, "TestDefinitions") is not { } definitions ||
                SingleChild(root, "TestEntries") is not { } entries ||
                SingleChild(root, "Results") is not { } results ||
                SingleChild(root, "ResultSummary") is not { } summary)
            {
                return Incomplete;
            }

            var methods = new Dictionary<Guid, string>();
            var executions = new Dictionary<Guid, Guid>();
            if (!ReadDefinitions(definitions, assembly, expectedCount, methods, executions) ||
                !HasExactExecutions(entries, "TestEntry", executions) ||
                !HasExactExecutions(results, "UnitTestResult", executions) ||
                HasRunError(summary))
            {
                return Incomplete;
            }

            if (CountFailures(results, runStart, runFinish) is not int failed) return Incomplete;
            string? outcome = (string?)summary.Attribute("outcome");
            if ((failed == 0 ? outcome is not ("Completed" or "Passed") : outcome != "Failed") ||
                !HasExactCounters(summary, expectedCount, failed) || !matches(methods))
            {
                return Incomplete;
            }

            return failed == 0 ? "passed" : "failed";
        }
        catch (Exception exception) when (
            exception is XmlException or IOException or FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            return Incomplete;
        }
    }

    private static bool ReadDefinitions(XElement definitions, string assembly, int expectedCount,
        Dictionary<Guid, string> methods, Dictionary<Guid, Guid> executions)
    {
        var executionIds = new HashSet<Guid>();
        foreach (var definition in definitions.Elements())
        {
            if (methods.Count >= expectedCount ||
                definition.Name != Trx + "UnitTest" ||
                !TryId(definition, "id", out var testId) ||
                SingleChild(definition, "Execution") is not { } execution ||
                !TryId(execution, "id", out var executionId) ||
                !executions.TryAdd(testId, executionId) || !executionIds.Add(executionId) ||
                SingleChild(definition, "TestMethod") is not { } method ||
                !MatchesAssembly(definition, "storage", assembly, StringComparison.OrdinalIgnoreCase) ||
                !MatchesAssembly(method, "codeBase", assembly, StringComparison.Ordinal) ||
                (string?)method.Attribute("className") is not { } className || !IsIdentityPart(className) ||
                (string?)method.Attribute("name") is not { } methodName || !IsIdentityPart(methodName))
                return false;

            methods.Add(testId, className + "." + methodName);
        }
        return methods.Count == expectedCount;
    }

    private static int? CountFailures(XElement results, DateTimeOffset runStart, DateTimeOffset runFinish)
    {
        int failed = 0;
        foreach (var result in results.Elements())
        {
            if (!TryTimestamp(result, "startTime", out var caseStart) ||
                !TryTimestamp(result, "endTime", out var caseEnd) ||
                caseStart < runStart || caseEnd > runFinish || caseStart > caseEnd ||
                result.Element(Trx + "InnerResults") is not null)
                return null;

            switch ((string?)result.Attribute("outcome"))
            {
                case "Passed": break;
                case "Failed": failed++; break;
                default: return null;
            }
        }
        return failed;
    }

    private static XElement? SingleChild(XElement parent, string name)
    {
        using var children = parent.Elements(Trx + name).GetEnumerator();
        if (!children.MoveNext())
        {
            return null;
        }

        var child = children.Current;
        return children.MoveNext() ? null : child;
    }

    private static bool TryId(XElement element, string attribute, out Guid id) =>
        Guid.TryParseExact((string?)element.Attribute(attribute), "D", out id) && id != Guid.Empty;

    private static bool TryTimestamp(XElement element, string attribute, out DateTimeOffset timestamp)
    {
        timestamp = default;
        string? value = (string?)element.Attribute(attribute);
        if (value is null || value.Length < 20 || value[10] != 'T' ||
            (!value.EndsWith('Z') && (!(value[^6] is '+' or '-') || value[^3] != ':')))
        {
            return false;
        }

        timestamp = XmlConvert.ToDateTimeOffset(value);
        return true;
    }

    private static bool MatchesAssembly(XElement element, string attribute, string assembly, StringComparison comparison)
    {
        if ((string?)element.Attribute(attribute) is not { } path)
        {
            return false;
        }

        return Path.IsPathFullyQualified(assembly) && string.Equals(path, assembly, comparison);
    }

    private static bool IsIdentityPart(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.AsSpan().IndexOfAny('|', '\r', '\n') < 0;

    private static bool HasExactExecutions(
        XElement section, string name, IReadOnlyDictionary<Guid, Guid> executions)
    {
        var seen = new HashSet<Guid>();
        foreach (var row in section.Elements())
        {
            if (row.Name != Trx + name ||
                !TryId(row, "testId", out var testId) ||
                !TryId(row, "executionId", out var actual) ||
                !executions.TryGetValue(testId, out var expected) || actual != expected ||
                !seen.Add(testId))
            {
                return false;
            }
        }

        return seen.Count == executions.Count;
    }

    private static bool HasRunError(XElement summary) =>
        summary.Elements(Trx + "RunInfos").SelectMany(infos => infos.Elements())
            .Any(info => info.Name != Trx + "RunInfo" || (string?)info.Attribute("outcome") != "Informational");

    private static bool HasExactCounters(XElement summary, int count, int failed) =>
        SingleChild(summary, "Counters") is { } counters &&
        CounterEquals(counters.Attribute("total"), count) &&
        CounterEquals(counters.Attribute("executed"), count) &&
        CounterEquals(counters.Attribute("passed"), count - failed) &&
        CounterEquals(counters.Attribute("failed"), failed) &&
        counters.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration &&
            attribute.Name != "total" && attribute.Name != "executed" &&
            attribute.Name != "passed" && attribute.Name != "failed")
            .All(attribute => CounterEquals(attribute, 0));

    private static bool CounterEquals(XAttribute? attribute, int expected) =>
        int.TryParse(attribute?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int actual) &&
        actual == expected;

    private static string Digest(IReadOnlyDictionary<Guid, string> methods)
    {
        string canonical = string.Concat(methods.Select(pair => $"{pair.Key:D}|{pair.Value}\n")
            .Order(StringComparer.Ordinal));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
