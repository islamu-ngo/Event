using System.Text.Json;
using Explore.ApiContractInventory;

namespace Explore.GeneratedContracts.Tests;

/// <summary>
/// Worst-break guard for the audience-scoped documents: the public and operator documents publish exactly the
/// supported operations of their audience, never a private or preview operation, and stay self-contained.
/// </summary>
public sealed class OpenApiAudienceIsolationTests
{
    [Test]
    [Arguments(ContractDocuments.Public, "public")]
    [Arguments(ContractDocuments.Operator, "operator")]
    public async Task ScopedDocumentPublishesExactlyTheSupportedOperationsOfItsAudience(string document, string audience)
    {
        using JsonDocument full = ContractDocuments.Load(ContractDocuments.FirstParty);
        using JsonDocument scoped = ContractDocuments.Load(document);

        string[] expected = OperationSupportCatalogue.Read(full)
            .Where(entry => entry.Audience == audience && entry.Support is "core" or "optional")
            .Select(Key).Order(StringComparer.Ordinal).ToArray();
        string[] actual = OperationSupportCatalogue.Read(scoped).Select(Key).Order(StringComparer.Ordinal).ToArray();

        await Assert.That(expected.Length).IsGreaterThan(0);
        await Assert.That(actual).IsEquivalentTo(expected)
            .Because($"{document} must contain every supported {audience} operation and nothing else");
    }

    [Test]
    [Arguments(ContractDocuments.Public)]
    [Arguments(ContractDocuments.Operator)]
    public async Task ScopedDocumentsNeverLeakPrivateOrPreviewOperations(string document)
    {
        using JsonDocument scoped = ContractDocuments.Load(document);

        string[] leaked = OperationSupportCatalogue.Read(scoped)
            .Where(entry => entry.Support is not ("core" or "optional"))
            .Select(Key).ToArray();

        await Assert.That(leaked).IsEmpty();
    }

    [Test]
    public async Task PublicDocumentExcludesFirstPartyAndOperatorSurfaces()
    {
        using JsonDocument scoped = ContractDocuments.Load(ContractDocuments.Public);
        string[] paths = scoped.RootElement.GetProperty("paths").EnumerateObject().Select(path => path.Name).ToArray();

        string[] forbidden = paths.Where(path =>
                path == "/api/a/t"
                || path.StartsWith("/api/admin/", StringComparison.Ordinal)
                || path.StartsWith("/api/support-access", StringComparison.Ordinal)
                || path.StartsWith("/api/instance/", StringComparison.Ordinal)
                || path.StartsWith("/api/ui-shell", StringComparison.Ordinal))
            .ToArray();

        await Assert.That(forbidden).IsEmpty()
            .Because("analytics relays, BFF helpers and operator administration are never part of the public SDK surface");
    }

    [Test]
    public async Task PublicDocumentIsSubstantiallySmallerThanTheFullContract()
    {
        long full = new FileInfo(ContractDocuments.PathOf(ContractDocuments.FirstParty)).Length;
        long publicDocument = new FileInfo(ContractDocuments.PathOf(ContractDocuments.Public)).Length;

        await Assert.That(publicDocument * 2).IsLessThan(full)
            .Because("third-party SDKs are generated from the lean public document, not the first-party contract");
    }

    [Test]
    [Arguments(ContractDocuments.FirstParty)]
    [Arguments(ContractDocuments.Public)]
    [Arguments(ContractDocuments.Operator)]
    public async Task EveryDocumentResolvesAllComponentReferences(string document)
    {
        using JsonDocument contract = ContractDocuments.Load(document);
        HashSet<string> components = contract.RootElement.GetProperty("components").GetProperty("schemas")
            .EnumerateObject().Select(schema => schema.Name).ToHashSet(StringComparer.Ordinal);
        HashSet<string> securitySchemes = contract.RootElement.GetProperty("components").GetProperty("securitySchemes")
            .EnumerateObject().Select(scheme => scheme.Name).ToHashSet(StringComparer.Ordinal);

        string[] dangling = EnumerateReferences(contract.RootElement)
            .Where(reference => reference.StartsWith("#/components/schemas/", StringComparison.Ordinal))
            .Select(reference => reference["#/components/schemas/".Length..])
            .Where(name => !components.Contains(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        string[] undefinedSchemes = EnumerateSecurityRequirementNames(contract.RootElement)
            .Where(name => !securitySchemes.Contains(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        await Assert.That(dangling).IsEmpty().Because(string.Join(", ", dangling.Take(20)));
        await Assert.That(undefinedSchemes).IsEmpty().Because(string.Join(", ", undefinedSchemes));
    }

    private static string Key(OperationSupportEntry entry) => $"{entry.Method} {entry.Path} {entry.OperationId}";

    private static IEnumerable<string> EnumerateReferences(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name == "$ref" && property.Value.ValueKind == JsonValueKind.String)
                    yield return property.Value.GetString()!;
                foreach (string nested in EnumerateReferences(property.Value))
                    yield return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
                foreach (string nested in EnumerateReferences(item))
                    yield return nested;
        }
    }

    private static IEnumerable<string> EnumerateSecurityRequirementNames(JsonElement root)
    {
        foreach (JsonProperty path in root.GetProperty("paths").EnumerateObject())
            foreach (JsonProperty operation in path.Value.EnumerateObject())
            {
                if (operation.Value.ValueKind != JsonValueKind.Object
                    || !operation.Value.TryGetProperty("security", out JsonElement security))
                    continue;
                foreach (JsonElement requirement in security.EnumerateArray())
                    foreach (JsonProperty scheme in requirement.EnumerateObject())
                        yield return scheme.Name;
            }
    }
}
