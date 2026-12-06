using System.Text.Json;
using Explore.ApiContractInventory;

namespace Explore.GeneratedContracts.Tests;

/// <summary>Proves the problem registry fails closed and that the committed registry is generated from the contract.</summary>
public sealed class ProblemCodeRegistryTests
{
    [Test]
    [Arguments("""{"paths":{}}""")]
    [Arguments("""{"x-problem-codes":[],"x-problem-types":[{"name":"NotFound","type":"https://example.test"}]}""")]
    [Arguments("""{"x-problem-codes":["resource_not_found"]}""")]
    public async Task ADocumentWithoutTheCatalogueFailsClosed(string openApi)
    {
        using JsonDocument document = JsonDocument.Parse(openApi);

        await Assert.That(() => ProblemCodeRegistryExporter.Export(document)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task TheCommittedRegistryIsGeneratedFromTheFullContract()
    {
        using JsonDocument full = ContractDocuments.Load(ContractDocuments.FirstParty);
        string committed = await File.ReadAllTextAsync(ContractDocuments.PathOf("api-problem-codes.v1.json"));

        await Assert.That(committed).IsEqualTo(ProblemCodeRegistryExporter.Export(full))
            .Because("regenerate with Explore.ApiContractInventory after changing the problem catalogue");

        using JsonDocument registry = JsonDocument.Parse(committed);
        await Assert.That(registry.RootElement.GetProperty("mediaType").GetString()).IsEqualTo("application/problem+json");
        await Assert.That(registry.RootElement.GetProperty("codes").EnumerateArray()
            .Select(code => code.GetString()).Contains("validation_failed")).IsTrue();
    }
}
