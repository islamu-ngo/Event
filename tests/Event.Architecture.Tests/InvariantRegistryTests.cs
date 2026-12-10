namespace Event.Architecture.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;
using Explore.AssuranceAudit.Governance;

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
        await Assert.That(JsonNode.Parse(Read(RegistryPath))!["invariants"]!.AsArray().Count).IsEqualTo(60);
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

    [Test]
    public async Task EveryRetiredRuleMapsToARegisteredInvariantAndEveryInvariantIsReachable()
    {
        string[] violations = RetiredRuleCoverage.Validate(Read(RegistryPath), Read(RetiredRuleMapPath), CitationSources());
        foreach (string violation in violations)
        {
            Console.Error.WriteLine(violation);
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task DroppedMappingUnknownIdOrUncitedInvariantFails()
    {
        JsonNode map = JsonNode.Parse(Read(RetiredRuleMapPath))!;
        map["agents_critical_rules"]!.AsArray().RemoveAt(17);
        JsonNode unknown = JsonNode.Parse(Read(RetiredRuleMapPath))!;
        unknown["quick_reference_rules"]![0]!["invariants"] = new JsonArray("INV-GHOST-001");
        Dictionary<string, string> withoutConstitution = CitationSources().ToDictionary(
            source => source.Key, source => source.Value.Replace("INV-ERROR-001", "error mapping", StringComparison.Ordinal), StringComparer.Ordinal);

        await Assert.That(RetiredRuleCoverage.Validate(Read(RegistryPath), map.ToJsonString(), CitationSources()))
            .Contains("AGENTS critical rule 18 has no retired-rule mapping");
        await Assert.That(RetiredRuleCoverage.Validate(Read(RegistryPath), unknown.ToJsonString(), CitationSources()))
            .Contains("Quick Reference rule 1 maps to unknown invariant INV-GHOST-001");
        await Assert.That(RetiredRuleCoverage.Validate(Read(RegistryPath), Read(RetiredRuleMapPath), withoutConstitution))
            .Contains("INV-ERROR-001 is not cited by AGENTS.md or a path rule and records no deferral or owning programme");
    }

    private const string FixtureRegistry = """
        {
          "schema_version": 1,
          "invariants": [
            {
              "id": "INV-ALPHA-001", "title": "Alpha is enforced", "statement": "Alpha never happens in any tenant.",
              "polarity": "must_not", "surface_class": "wire", "area": "alpha", "owner": "platform-api", "status": "enforced",
              "gate": { "kind": "ci_step", "gate_id": "required-gate" }, "sources": ["NEW"]
            },
            {
              "id": "INV-BETA-001", "title": "Beta is planned", "statement": "Beta always holds for every tenant.",
              "polarity": "must", "surface_class": "local", "area": "beta", "owner": "maintainers", "status": "planned",
              "target": { "by": "programme:api-improvement", "description": "Delivered with the API programme." }, "sources": ["QR#1"]
            }
          ]
        }
        """;

    [Test]
    public async Task RegistryIsStructurallyValidAndReferencesResolve()
    {
        var repository = new GovernanceRepository(ContextSystemHelpers.RepoRoot);
        var (invariants, findings) = InvariantRegistry.Parse(repository.ReadText(RegistryPath));
        GovernanceFinding[] all = [.. findings, .. InvariantRegistry.ValidateReferences(invariants, repository)];
        foreach (GovernanceFinding finding in all)
        {
            Console.Error.WriteLine(finding);
        }

        await Assert.That(all).IsEmpty();
    }

    [Test]
    [Arguments("duplicate_id", "INV-BETA-001", "id", "INV-ALPHA-001")]
    [Arguments("unknown_surface_class", "INV-ALPHA-001", "surface_class", "everywhere")]
    [Arguments("missing_field", "INV-ALPHA-001", "owner", "")]
    [Arguments("unknown_status", "INV-ALPHA-001", "status", "hoped")]
    [Arguments("invalid_id", "INV-ALPHA-001", "id", "RULE-18")]
    public async Task StructuralViolationsAreReported(string expectedCode, string invariantId, string field, string value)
    {
        JsonNode registry = JsonNode.Parse(FixtureRegistry)!;
        registry["invariants"]!.AsArray().Single(node => node!["id"]!.GetValue<string>() == invariantId)![field] = value;

        await Assert.That(InvariantRegistry.Parse(registry.ToJsonString()).Findings.Select(finding => finding.Code)).Contains(expectedCode);
    }

    [Test]
    public async Task EnforcedWithoutGateAndPlannedWithoutTargetAreReported()
    {
        JsonNode registry = JsonNode.Parse(FixtureRegistry)!;
        registry["invariants"]![0]!.AsObject().Remove("gate");
        registry["invariants"]![1]!.AsObject().Remove("target");
        string[] findings = InvariantRegistry.Parse(registry.ToJsonString()).Findings.Select(finding => finding.ToString()).ToArray();

        await Assert.That(findings.Any(finding => finding.StartsWith("enforced_without_gate: INV-ALPHA-001", StringComparison.Ordinal))).IsTrue();
        await Assert.That(findings.Any(finding => finding.StartsWith("planned_without_target: INV-BETA-001", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task GateOutsideTheRequiredWorkflowOrUndeclaredIsReported()
    {
        using var repository = new GovernanceTestRepository();
        repository.Write(InvariantRegistry.PolicyPath, """{ "required_workflow": ".github/workflows/_build-test.yml" }""")
            .Write(InvariantRegistry.CiGatesPath, """
                { "gates": [
                    { "id": "required-gate", "workflow": ".github/workflows/_build-test.yml", "required": true },
                    { "id": "optional-gate", "workflow": ".github/workflows/agent-context.yml", "required": true } ] }
                """);
        JsonNode registry = JsonNode.Parse(FixtureRegistry)!;
        var (valid, _) = InvariantRegistry.Parse(registry.ToJsonString());
        await Assert.That(InvariantRegistry.ValidateReferences(valid, repository.Repository)).IsEmpty();

        registry["invariants"]![0]!["gate"]!["gate_id"] = "optional-gate";
        var (optional, _) = InvariantRegistry.Parse(registry.ToJsonString());
        await Assert.That(InvariantRegistry.ValidateReferences(optional, repository.Repository).Select(finding => finding.Code))
            .Contains("gate_outside_required_workflow");

        registry["invariants"]![0]!["gate"]!["gate_id"] = "never-declared";
        var (undeclared, _) = InvariantRegistry.Parse(registry.ToJsonString());
        await Assert.That(InvariantRegistry.ValidateReferences(undeclared, repository.Repository).Select(finding => finding.Code))
            .Contains("unknown_ci_gate");
    }

    [Test]
    public async Task UnsortedOrMalformedRegistryIsReported()
    {
        JsonNode registry = JsonNode.Parse(FixtureRegistry)!;
        JsonArray entries = registry["invariants"]!.AsArray();
        JsonNode first = entries[0]!;
        entries.RemoveAt(0);
        entries.Add(first);

        await Assert.That(InvariantRegistry.Parse(registry.ToJsonString()).Findings.Select(finding => finding.Code)).Contains("unsorted_registry");
        await Assert.That(InvariantRegistry.Parse("{ \"invariants\": [ ").Findings.Select(finding => finding.Code)).Contains("invalid_registry_json");
    }

    [Test]
    public async Task SchemaEnumsMatchTheValidator()
    {
        JsonNode properties = JsonNode.Parse(Read("schemas/invariants.schema.json"))!["$defs"]!["invariant"]!["properties"]!;

        await Assert.That(Enum(properties["status"]!)).IsEquivalentTo(InvariantRegistry.Statuses);
        await Assert.That(Enum(properties["surface_class"]!)).IsEquivalentTo(InvariantRegistry.SurfaceClasses);
        await Assert.That(Enum(properties["polarity"]!)).IsEquivalentTo(InvariantRegistry.Polarities);

        static string[] Enum(JsonNode node) => node["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray();
    }

    private const string RetiredRuleMapPath = "eng/enforcement/retired-rule-map.json";

    private static Dictionary<string, string> CitationSources()
    {
        var sources = new Dictionary<string, string>(StringComparer.Ordinal) { ["AGENTS.md"] = Read("AGENTS.md") };
        foreach (string rule in Directory.EnumerateFiles(ContextSystemHelpers.RepoPath(".agents", "rules"), "*.md").Order(StringComparer.Ordinal))
        {
            sources[$".agents/rules/{Path.GetFileName(rule)}"] = File.ReadAllText(rule);
        }

        return sources;
    }

    private static string Read(string repositoryPath) =>
        File.ReadAllText(ContextSystemHelpers.RepoPath(repositoryPath.Split('/')));
}

/// <summary>
/// Proves the shrink of AGENTS.md and the Quick Reference deleted no rule: every former positional rule maps to a
/// registered invariant, and every invariant is cited by the constitution or a path rule, or records why not.
/// </summary>
internal static class RetiredRuleCoverage
{
    public static string[] Validate(string registryJson, string retiredRuleMapJson, IReadOnlyDictionary<string, string> citationSources)
    {
        var violations = new List<string>();
        using JsonDocument registry = JsonDocument.Parse(registryJson);
        using JsonDocument map = JsonDocument.Parse(retiredRuleMapJson);
        var invariants = registry.RootElement.GetProperty("invariants").EnumerateArray()
            .ToDictionary(invariant => invariant.GetProperty("id").GetString()!, invariant => invariant.Clone(), StringComparer.Ordinal);

        CheckSection(map.RootElement, "agents_critical_rules", "AGENTS critical rule", 21, invariants, violations);
        CheckSection(map.RootElement, "quick_reference_rules", "Quick Reference rule", 39, invariants, violations);

        if (System.Text.RegularExpressions.Regex.IsMatch(citationSources["AGENTS.md"], @"Rule #[0-9]"))
        {
            violations.Add("AGENTS.md cites a positional rule number; cite INV ids instead");
        }

        foreach ((string id, JsonElement invariant) in invariants)
        {
            bool cited = citationSources.Values.Any(text => text.Contains(id, StringComparison.Ordinal));
            bool deferred = invariant.TryGetProperty("deferral", out _)
                || (invariant.TryGetProperty("target", out JsonElement target)
                    && target.GetProperty("by").GetString()!.StartsWith("programme:", StringComparison.Ordinal));
            if (!cited && !deferred)
            {
                violations.Add($"{id} is not cited by AGENTS.md or a path rule and records no deferral or owning programme");
            }
        }

        return violations.ToArray();
    }

    private static void CheckSection(
        JsonElement map, string section, string label, int expectedCount, Dictionary<string, JsonElement> invariants, List<string> violations)
    {
        var numbers = new HashSet<int>();
        foreach (JsonElement rule in map.GetProperty(section).EnumerateArray())
        {
            int number = rule.GetProperty("number").GetInt32();
            numbers.Add(number);
            JsonElement[] ids = rule.GetProperty("invariants").EnumerateArray().ToArray();
            if (ids.Length == 0)
            {
                violations.Add($"{label} {number} maps to no invariant");
            }

            foreach (string id in ids.Select(value => value.GetString()!).Where(id => !invariants.ContainsKey(id)))
            {
                violations.Add($"{label} {number} maps to unknown invariant {id}");
            }
        }

        foreach (int missing in Enumerable.Range(1, expectedCount).Where(number => !numbers.Contains(number)))
        {
            violations.Add($"{label} {missing} has no retired-rule mapping");
        }
    }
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
