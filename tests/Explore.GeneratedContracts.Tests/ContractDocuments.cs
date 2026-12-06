using System.Text.Json;

namespace Explore.GeneratedContracts.Tests;

/// <summary>Locates the committed, generated contract artifacts under <c>schemas/</c>.</summary>
internal static class ContractDocuments
{
    public const string FirstParty = "openapi_islamu-event.json";
    public const string Public = "openapi_public-v0.1.json";
    public const string Operator = "openapi_operator-v0.1.json";
    public const string SupportCatalogue = "api-support-catalogue.v1.json";

    public static string PathOf(string fileName) => Path.Combine(RepositoryRoot.Value, "schemas", fileName);

    public static JsonDocument Load(string fileName) => JsonDocument.Parse(File.ReadAllBytes(PathOf(fileName)));

    private static readonly Lazy<string> RepositoryRoot = new(() =>
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))
                && File.Exists(Path.Combine(directory.FullName, "schemas", FirstParty)))
                return directory.FullName;
        }

        throw new InvalidOperationException("Could not locate the repository root containing schemas/" + FirstParty + ".");
    });
}
