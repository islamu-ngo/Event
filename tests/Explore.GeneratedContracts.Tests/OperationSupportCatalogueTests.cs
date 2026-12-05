using System.Text.Json;
using Explore.ApiContractInventory;

namespace Explore.GeneratedContracts.Tests;

/// <summary>
/// Proves the operation support catalogue fails closed on incomplete declarations and that the committed external
/// catalogue is exactly the non-private projection of the full contract.
/// </summary>
public sealed class OperationSupportCatalogueTests
{
    private static readonly OperationSupportEntry Valid = new(
        "GetEventById", "GET", "/api/event/{id}", "core", "public", "platform-api", "0.1", "Event");

    [Test]
    public async Task ACompleteDeclarationHasNoViolations()
    {
        await Assert.That(OperationSupportCatalogue.Validate([Valid])).IsEmpty();
    }

    [Test]
    [Arguments(null, "public", "platform-api", "0.1", "x-api-support")]
    [Arguments("supported", "public", "platform-api", "0.1", "x-api-support")]
    [Arguments("core", null, "platform-api", "0.1", "x-api-audience")]
    [Arguments("core", "everyone", "platform-api", "0.1", "x-api-audience")]
    [Arguments("core", "public", null, "0.1", "x-api-owner")]
    [Arguments("core", "public", "someone", "0.1", "x-api-owner")]
    [Arguments("core", "public", "platform-api", null, "x-api-since")]
    [Arguments("private", "public", "platform-api", "0.1", "private operation serves first-party clients only")]
    public async Task AnIncompleteOrInvalidDeclarationFailsClosed(
        string? support, string? audience, string? owner, string? since, string expectedViolation)
    {
        OperationSupportEntry entry = Valid with { Support = support, Audience = audience, Owner = owner, Since = since };

        IReadOnlyList<string> violations = OperationSupportCatalogue.Validate([entry]);

        await Assert.That(violations.Any(violation => violation.Contains(expectedViolation, StringComparison.Ordinal))).IsTrue()
            .Because("got: " + string.Join(" | ", violations));
    }

    [Test]
    public async Task DuplicateOperationIdsAndMissingOperationIdsFailClosed()
    {
        IReadOnlyList<string> violations = OperationSupportCatalogue.Validate(
        [
            Valid,
            Valid with { Path = "/api/events/{id}" },
            Valid with { OperationId = null, Path = "/api/events" }
        ]);

        await Assert.That(violations.Any(violation => violation.Contains("declared by 2 operations", StringComparison.Ordinal))).IsTrue();
        await Assert.That(violations.Any(violation => violation.Contains("missing operationId", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task TheExportNeverPublishesPrivateOperations()
    {
        string export = OperationSupportCatalogue.Export(
        [
            Valid,
            Valid with { OperationId = "RelayAnalyticsEvent", Path = "/api/a/t", Method = "POST", Support = "private", Audience = "first-party" }
        ]);

        using JsonDocument document = JsonDocument.Parse(export);
        string[] operationIds = document.RootElement.GetProperty("operations").EnumerateArray()
            .Select(operation => operation.GetProperty("operationId").GetString()!).ToArray();
        await Assert.That(operationIds).IsEquivalentTo(["GetEventById"]);
    }

    [Test]
    public async Task TheCommittedFullContractDeclaresSupportForEveryOperation()
    {
        using JsonDocument full = ContractDocuments.Load(ContractDocuments.FirstParty);

        IReadOnlyList<string> violations = OperationSupportCatalogue.Validate(OperationSupportCatalogue.Read(full));

        await Assert.That(violations).IsEmpty()
            .Because(string.Join(Environment.NewLine, violations.Take(20)));
    }

    [Test]
    public async Task TheCommittedCatalogueIsTheNonPrivateProjectionOfTheFullContract()
    {
        using JsonDocument full = ContractDocuments.Load(ContractDocuments.FirstParty);
        string expected = OperationSupportCatalogue.Export(OperationSupportCatalogue.Read(full));
        string committed = await File.ReadAllTextAsync(ContractDocuments.PathOf(ContractDocuments.SupportCatalogue));

        await Assert.That(committed).IsEqualTo(expected)
            .Because("regenerate with Explore.ApiContractInventory after changing any [ApiSupport] declaration");

        using JsonDocument catalogue = JsonDocument.Parse(committed);
        string[] supports = catalogue.RootElement.GetProperty("operations").EnumerateArray()
            .Select(operation => operation.GetProperty("support").GetString()!).Distinct().ToArray();
        await Assert.That(supports.Contains("private")).IsFalse();
    }
}
