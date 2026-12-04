namespace Event.Architecture.Tests;

using System.Text.Json;
using Explore.AssuranceAudit.Governance;

/// <summary>
/// Proves every path rule declares what it applies and what fails when it is broken: its name matches the file,
/// every <c>invariant_ids</c> entry is registered, and every <c>gates</c> entry is a real architecture-test class, a
/// declared CI gate or the explicit <c>review</c> marker. Line budgets and frontmatter typing are proven by
/// <see cref="ContextSurfaceTests"/>; twin freshness by <see cref="GovernanceViewsTests"/>.
/// </summary>
[Category("Governance")]
public sealed class PathRuleContractTests
{
    private const string RulesDirectory = ".agents/rules";

    [Test]
    public async Task EveryRuleNamesRegisteredInvariantsAndResolvableGates()
    {
        string[] violations = PathRuleContract.Validate(new GovernanceRepository(ContextSystemHelpers.RepoRoot), KnownTestClasses());
        foreach (string violation in violations)
        {
            Console.Error.WriteLine(violation);
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task MissingGatesUnknownIdsOrUnresolvableGatesFail()
    {
        using var repository = new GovernanceTestRepository();
        repository.Write(InvariantRegistry.DefaultPath, """
                { "schema_version": 1, "invariants": [ { "id": "INV-ALPHA-001" } ] }
                """)
            .Write(InvariantRegistry.CiGatesPath, """{ "gates": [ { "id": "census-check", "required": true } ] }""")
            .Write($"{RulesDirectory}/README.md", "---\ndoc_type: reference\n---\n")
            .Write($"{RulesDirectory}/good.md", Rule("good", "[EnforcementParityTests, census-check, review]", "[INV-ALPHA-001]"))
            .Write($"{RulesDirectory}/no-gates.md", Rule("no-gates", "[]", "[INV-ALPHA-001]"))
            .Write($"{RulesDirectory}/ghost-id.md", Rule("ghost-id", "[review]", "[INV-GHOST-001]"))
            .Write($"{RulesDirectory}/ghost-gate.md", Rule("ghost-gate", "[NotATestClass]", "[INV-ALPHA-001]"))
            .Write($"{RulesDirectory}/wrong-name.md", Rule("other-name", "[review]", "[INV-ALPHA-001]"));

        string[] violations = PathRuleContract.Validate(repository.Repository, KnownTestClasses());

        await Assert.That(violations.Any(violation => violation.StartsWith(".agents/rules/good.md", StringComparison.Ordinal))).IsFalse();
        await Assert.That(violations).Contains(".agents/rules/no-gates.md: gates must name at least one gate or 'review'");
        await Assert.That(violations).Contains(".agents/rules/ghost-id.md: invariant INV-GHOST-001 is not registered");
        await Assert.That(violations).Contains(".agents/rules/ghost-gate.md: gate 'NotATestClass' is neither an architecture-test class, a required CI gate nor 'review'");
        await Assert.That(violations).Contains(".agents/rules/wrong-name.md: name 'other-name' must match the file name");
    }

    private static string Rule(string name, string gates, string ids) =>
        $"---\nname: {name}\ndoc_type: procedure\ngates: {gates}\ninvariant_ids: {ids}\n---\n\n# Rule\n";

    private static IReadOnlySet<string> KnownTestClasses() =>
        typeof(PathRuleContractTests).Assembly.GetTypes()
            .Where(type => type.GetMethods().Any(method => method.GetCustomAttributes(typeof(TestAttribute), inherit: false).Length > 0))
            .Select(type => type.Name)
            .ToHashSet(StringComparer.Ordinal);
}

/// <summary>Pure validator for path-rule frontmatter contracts.</summary>
internal static class PathRuleContract
{
    private static readonly string[] Excluded = ["README.md", "_schema.md"];

    public static string[] Validate(GovernanceRepository repository, IReadOnlySet<string> testClasses)
    {
        var violations = new List<string>();
        using JsonDocument registry = JsonDocument.Parse(repository.ReadText(InvariantRegistry.DefaultPath));
        using JsonDocument ciGates = JsonDocument.Parse(repository.ReadText(InvariantRegistry.CiGatesPath));
        var invariantIds = registry.RootElement.GetProperty("invariants").EnumerateArray()
            .Select(invariant => invariant.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        var gateIds = ciGates.RootElement.GetProperty("gates").EnumerateArray()
            .Where(gate => gate.TryGetProperty("required", out JsonElement required) && required.ValueKind == JsonValueKind.True)
            .Select(gate => gate.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);

        foreach (string path in repository.Files(".agents/rules", "*.md").Where(path => !Excluded.Contains(Path.GetFileName(path))))
        {
            string text = repository.ReadText(path);
            int end = text.StartsWith("---\n", StringComparison.Ordinal) ? text.IndexOf("\n---\n", 3, StringComparison.Ordinal) : -1;
            Dictionary<string, string>? frontmatter = end < 0 ? null : ContextValidator.ParseFlatFrontmatter(text[4..end]);
            if (frontmatter is null)
            {
                violations.Add($"{path}: frontmatter is missing or malformed");
                continue;
            }

            string expectedName = Path.GetFileNameWithoutExtension(path);
            if (frontmatter.GetValueOrDefault("name") != expectedName)
            {
                violations.Add($"{path}: name '{frontmatter.GetValueOrDefault("name")}' must match the file name");
            }

            string[] gates = InlineList(frontmatter.GetValueOrDefault("gates"));
            if (gates.Length == 0)
            {
                violations.Add($"{path}: gates must name at least one gate or 'review'");
            }

            foreach (string gate in gates.Where(gate => gate != "review" && !gateIds.Contains(gate) && !testClasses.Contains(gate)))
            {
                violations.Add($"{path}: gate '{gate}' is neither an architecture-test class, a required CI gate nor 'review'");
            }

            string[] ids = InlineList(frontmatter.GetValueOrDefault("invariant_ids"));
            if (ids.Length == 0)
            {
                violations.Add($"{path}: invariant_ids must name the invariants the rule applies");
            }

            foreach (string id in ids.Where(id => !invariantIds.Contains(id)))
            {
                violations.Add($"{path}: invariant {id} is not registered");
            }
        }

        return violations.ToArray();
    }

    private static string[] InlineList(string? value) =>
        value is null || !value.StartsWith('[') || !value.EndsWith(']')
            ? []
            : value[1..^1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
