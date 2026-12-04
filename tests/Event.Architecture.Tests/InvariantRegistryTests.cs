namespace Event.Architecture.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Proves that every enforced or ratcheted invariant in <c>.agents/contract/invariants.json</c> names a gate that
/// actually exists: architecture-test references resolve by reflection to a <c>[Test]</c> method in this assembly,
/// and CI references resolve to a required gate in <c>eng/enforcement/ci-gates.json</c> (whose workflow wiring
/// <see cref="EnforcementParityTests"/> proves).
/// </summary>
[Category("Governance")]
public sealed class InvariantRegistryTests
{
    private const string RegistryPath = ".agents/contract/invariants.json";

    [Test]
    public async Task EveryEnforcedGateResolves()
    {
        string[] violations = InvariantGateResolution.Validate(Read(RegistryPath), Read("eng/enforcement/ci-gates.json"));
        foreach (string violation in violations)
        {
            Console.Error.WriteLine(violation);
        }

        await Assert.That(violations).IsEmpty();
        await Assert.That(JsonNode.Parse(Read(RegistryPath))!["invariants"]!.AsArray().Count).IsEqualTo(56);
    }

    [Test]
    public async Task UnresolvableGateFails()
    {
        JsonNode registry = JsonNode.Parse(Read(RegistryPath))!;
        JsonNode enforced = registry["invariants"]!.AsArray()
            .First(node => node!["gate"]?["kind"]?.GetValue<string>() == "architecture_test")!;
        string id = enforced["id"]!.GetValue<string>();
        enforced["gate"]!["ref"] = "EnforcementParityTests/MethodThatDoesNotExist";

        JsonNode ciRegistry = JsonNode.Parse(Read(RegistryPath))!;
        JsonNode ciEnforced = ciRegistry["invariants"]!.AsArray()
            .First(node => node!["gate"]?["kind"]?.GetValue<string>() == "ci_step")!;
        ciEnforced["gate"]!["gate_id"] = "gate-that-does-not-exist";

        await Assert.That(InvariantGateResolution.Validate(registry.ToJsonString(), Read("eng/enforcement/ci-gates.json")))
            .Contains($"{id}: architecture test 'EnforcementParityTests/MethodThatDoesNotExist' does not resolve to a [Test] method");
        await Assert.That(InvariantGateResolution.Validate(ciRegistry.ToJsonString(), Read("eng/enforcement/ci-gates.json"))
            .Any(violation => violation.Contains("'gate-that-does-not-exist' is not a required gate in ci-gates.json", StringComparison.Ordinal)))
            .IsTrue();
    }

    private static string Read(string repositoryPath) =>
        File.ReadAllText(ContextSystemHelpers.RepoPath(repositoryPath.Split('/')));
}

/// <summary>Resolves registry gate references against compiled tests and the CI gate inventory.</summary>
internal static class InvariantGateResolution
{
    public static string[] Validate(string registryJson, string ciGatesJson)
    {
        var violations = new List<string>();
        using JsonDocument registry = JsonDocument.Parse(registryJson);
        using JsonDocument ciGates = JsonDocument.Parse(ciGatesJson);
        var requiredGates = ciGates.RootElement.GetProperty("gates").EnumerateArray()
            .Where(gate => gate.TryGetProperty("required", out JsonElement required) && required.ValueKind == JsonValueKind.True)
            .Select(gate => gate.GetProperty("id").GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (JsonElement invariant in registry.RootElement.GetProperty("invariants").EnumerateArray())
        {
            string id = invariant.GetProperty("id").GetString()!;
            string status = invariant.GetProperty("status").GetString()!;
            if (status is not ("enforced" or "ratcheted"))
            {
                continue;
            }

            if (!invariant.TryGetProperty("gate", out JsonElement gate))
            {
                violations.Add($"{id}: {status} invariant has no gate");
                continue;
            }

            string kind = gate.GetProperty("kind").GetString()!;
            switch (kind)
            {
                case "architecture_test":
                    string reference = gate.GetProperty("ref").GetString()!;
                    if (!EnforcementParity.ArchitectureTestResolves(reference))
                    {
                        violations.Add($"{id}: architecture test '{reference}' does not resolve to a [Test] method");
                    }

                    break;
                case "ci_step" or "lint" or "external_test":
                    string gateId = gate.GetProperty("gate_id").GetString()!;
                    if (!requiredGates.Contains(gateId))
                    {
                        violations.Add($"{id}: CI gate '{gateId}' is not a required gate in ci-gates.json");
                    }

                    break;
                case "analyzer":
                    // Reachability of analyzer diagnostics is proven by EnforcementParityTests over .editorconfig.
                    break;
                default:
                    violations.Add($"{id}: unknown gate kind '{kind}'");
                    break;
            }
        }

        return violations.ToArray();
    }
}
