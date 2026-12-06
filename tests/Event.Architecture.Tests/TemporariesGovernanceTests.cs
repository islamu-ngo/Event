namespace Event.Architecture.Tests;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Proves that every architectural temporary in <c>eng/enforcement/temporaries.json</c> has an owner, a reason,
/// a removal condition, a valid kind, an existing path and an expiry that has not passed. An expired entry fails
/// even when nothing changed, so a "temporary" can never silently become permanent.
/// </summary>
[Category("Governance")]
public sealed class TemporariesGovernanceTests
{
    private const string LedgerPath = "eng/enforcement/temporaries.json";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Test]
    public async Task CommittedTemporariesAreOwnedLiveAndPresent()
    {
        string ledger = ReadLedger();
        string[] violations = TemporariesLedger.Validate(ledger, Today, RepositoryPathExists);
        foreach (string violation in violations)
        {
            Console.Error.WriteLine(violation);
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task ExpiredTemporaryFailsEvenWhenUnchanged()
    {
        JsonNode ledger = JsonNode.Parse(SyntheticLedger())!;
        ledger["temporaries"]![0]!["expires_on"] = Today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        await AssertAnyContains(
            TemporariesLedger.Validate(ledger.ToJsonString(), Today, RepositoryPathExists), "expired on");
    }

    [Test]
    public async Task SyntheticLedgerIsValid()
    {
        await Assert.That(TemporariesLedger.Validate(SyntheticLedger(), Today, RepositoryPathExists)).IsEmpty()
            .Because("each malformed-entry case must fail for the single mutation it applies");
    }

    [Test]
    public async Task MalformedEntriesFail()
    {
        string ledger = SyntheticLedger();

        await AssertAnyContains(Mutate(ledger, entry => entry["id"] = JsonNode.Parse(ledger)!["temporaries"]![1]!["id"]!.GetValue<string>()),
            "is declared more than once");
        await AssertAnyContains(Mutate(ledger, entry => entry.AsObject().Remove("owner")), "is missing 'owner'");
        await AssertAnyContains(Mutate(ledger, entry => entry.AsObject().Remove("removal_condition")), "is missing 'removal_condition'");
        await AssertAnyContains(Mutate(ledger, entry => entry["kind"] = "forever"), "has unknown kind 'forever'");
        await AssertAnyContains(Mutate(ledger, entry => entry["expires_on"] = "31/03/2027"), "malformed expires_on");
        await AssertAnyContains(Mutate(ledger, entry => entry["id"] = "temporary-1"), "does not match TMP-<AREA>-<NNN>");
        await AssertAnyContains(Mutate(ledger, entry => entry["path"] = "src/Removed/Shim.cs"),
            "points at 'src/Removed/Shim.cs', which no longer exists");
    }

    private static string[] Mutate(string ledger, Action<JsonNode> mutation)
    {
        JsonNode document = JsonNode.Parse(ledger)!;
        mutation(document["temporaries"]![0]!);
        return TemporariesLedger.Validate(document.ToJsonString(), Today, RepositoryPathExists);
    }

    private static async Task AssertAnyContains(string[] violations, string expected)
    {
        await Assert.That(violations.Any(violation => violation.Contains(expected, StringComparison.Ordinal)))
            .IsTrue()
            .Because($"expected a violation containing \"{expected}\" but got: {string.Join(" | ", violations)}");
    }

    /// <summary>
    /// A valid two-entry ledger independent of live debt, so retiring the last real temporary never weakens the
    /// validator's own tests.
    /// </summary>
    private static string SyntheticLedger()
    {
        JsonNode document = JsonNode.Parse(ReadLedger())!;
        document["temporaries"] = new JsonArray(
            SyntheticEntry("TMP-SYNTHETIC-001", LedgerPath),
            SyntheticEntry("TMP-SYNTHETIC-002", "AGENTS.md"));
        return document.ToJsonString();
    }

    private static JsonObject SyntheticEntry(string id, string path) => new()
    {
        ["id"] = id,
        ["kind"] = "adapter",
        ["path"] = path,
        ["owner"] = "maintainers",
        ["reason"] = "Synthetic validator fixture.",
        ["removal_condition"] = "Never committed; exists only inside this test.",
        ["invariant"] = "INV-GOV-004",
        ["expires_on"] = Today.AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
    };

    private static string ReadLedger() =>
        File.ReadAllText(ContextSystemHelpers.RepoPath(LedgerPath.Split('/')));

    private static bool RepositoryPathExists(string repositoryPath)
    {
        string fullPath = ContextSystemHelpers.RepoPath(repositoryPath.Split('/'));
        return File.Exists(fullPath) || Directory.Exists(fullPath);
    }
}

/// <summary>Pure validator for the temporaries ledger; returns one actionable message per violation.</summary>
internal static class TemporariesLedger
{
    private static readonly string[] RequiredFields = ["id", "kind", "path", "owner", "reason", "removal_condition", "expires_on"];

    public static string[] Validate(string ledgerJson, DateOnly today, Func<string, bool> pathExists)
    {
        var violations = new List<string>();
        using JsonDocument document = JsonDocument.Parse(ledgerJson);
        JsonElement root = document.RootElement;
        var kinds = root.GetProperty("kinds").EnumerateArray().Select(kind => kind.GetString()!).ToHashSet(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (JsonElement entry in root.GetProperty("temporaries").EnumerateArray())
        {
            string Field(string name) => entry.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!.Trim()
                : string.Empty;

            string id = Field("id");
            foreach (string name in RequiredFields.Where(name => Field(name).Length == 0))
            {
                violations.Add($"temporary '{id}' is missing '{name}'");
            }

            if (id.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(id, "^TMP-[A-Z]+-[0-9]{3}$"))
            {
                violations.Add($"temporary '{id}' does not match TMP-<AREA>-<NNN>");
            }

            if (id.Length > 0 && !ids.Add(id))
            {
                violations.Add($"temporary '{id}' is declared more than once");
            }

            string kind = Field("kind");
            if (kind.Length > 0 && !kinds.Contains(kind))
            {
                violations.Add($"temporary '{id}' has unknown kind '{kind}'; allowed: {string.Join(", ", kinds.Order(StringComparer.Ordinal))}");
            }

            string expires = Field("expires_on");
            if (expires.Length > 0)
            {
                if (!DateOnly.TryParseExact(expires, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly expiresOn))
                {
                    violations.Add($"temporary '{id}' has a malformed expires_on '{expires}' (expected yyyy-MM-dd)");
                }
                else if (expiresOn < today)
                {
                    violations.Add($"temporary '{id}' expired on {expires}; remove the temporary ({Field("removal_condition")}) or record a renewed decision. Owner: {Field("owner")}");
                }
            }

            string path = Field("path");
            if (path.Length > 0 && !pathExists(path))
            {
                violations.Add($"temporary '{id}' points at '{path}', which no longer exists; delete the entry together with the temporary");
            }
        }

        return violations.ToArray();
    }
}
