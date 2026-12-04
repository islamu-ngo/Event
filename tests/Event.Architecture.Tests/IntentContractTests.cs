namespace Event.Architecture.Tests;

using System.Text.Json;
using YamlDotNet.RepresentationModel;

/// <summary>
/// Proves the intent catalogue is a valid, resolvable routing contract: every intent carries the schema's required
/// fields and enum values, a surface class and registered invariant ids; <c>wire</c>, <c>seam</c> and <c>build</c>
/// intents demand a preflight, an advanced model tier and adversarial review; ids and triggers are unique; and every
/// referenced document, rule, skill, test project and related intent exists.
/// </summary>
[Category("Governance")]
public sealed class IntentContractTests
{
    private const string IntentsPath = ".agents/contract/intents.yaml";

    [Test]
    public async Task CommittedIntentCatalogueIsValidAndResolvable()
    {
        string[] violations = IntentContract.Validate(Read(IntentsPath), IntentContract.RepositoryFacts.Load());
        foreach (string violation in violations)
        {
            Console.Error.WriteLine(violation);
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task ContractViolationsAreReported()
    {
        string intents = Read(IntentsPath);
        IntentContract.RepositoryFacts facts = IntentContract.RepositoryFacts.Load();

        await AssertReports(Remove(intents, "add-get-endpoint", "    surface_class: wire\n"), facts, "add-get-endpoint: missing required field 'surface_class'");
        await AssertReports(Replace(intents, "add-get-endpoint", "INV-AUTH-001, INV-HAL-002", "INV-GHOST-001, INV-HAL-002"), facts, "add-get-endpoint: invariant INV-GHOST-001 is not registered");
        await AssertReports(ReplacePreflight(intents, "add-get-endpoint"), facts, "add-get-endpoint: wire intents require a non-empty preflight");
        await AssertReports(Replace(intents, "add-cqrs-handler", "      - cqrs-guidelines\n", "      - no-such-skill\n"), facts, "add-cqrs-handler: skill 'no-such-skill' does not exist");
        await AssertReports(Replace(intents, "add-write-endpoint", "  - id: add-write-endpoint\n", "  - id: add-get-endpoint\n"), facts, "duplicate intent id 'add-get-endpoint'");
        await AssertReports(Replace(intents, "add-get-endpoint", "      review_protocol: adversarial_invariant_check\n", "      review_protocol: lightweight_self_check\n"), facts, "add-get-endpoint: wire intents require adversarial review");
    }

    private static async Task AssertReports(string intents, IntentContract.RepositoryFacts facts, string expected)
    {
        string[] violations = IntentContract.Validate(intents, facts);
        await Assert.That(violations.Any(violation => violation.Contains(expected, StringComparison.Ordinal))).IsTrue()
            .Because($"expected \"{expected}\" but got: {string.Join(" | ", violations)}");
    }

    private static string Section(string intents, string id, out int start, out int end)
    {
        start = intents.IndexOf($"  - id: {id}\n", StringComparison.Ordinal);
        end = intents.IndexOf("\n  - id: ", start + 1, StringComparison.Ordinal);
        end = end < 0 ? intents.Length : end;
        return intents[start..end];
    }

    private static string Replace(string intents, string id, string oldValue, string newValue)
    {
        string section = Section(intents, id, out int start, out int end);
        if (!section.Contains(oldValue, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Fixture anchor missing in {id}: {oldValue}");
        }

        return string.Concat(intents.AsSpan(0, start), section.Replace(oldValue, newValue, StringComparison.Ordinal), intents.AsSpan(end));
    }

    private static string Remove(string intents, string id, string line) => Replace(intents, id, line, string.Empty);

    private static string ReplacePreflight(string intents, string id)
    {
        string section = Section(intents, id, out int start, out int end);
        int from = section.IndexOf("    preflight:\n", StringComparison.Ordinal);
        int to = section.IndexOf("    criticality:\n", StringComparison.Ordinal);
        string replaced = string.Concat(section.AsSpan(0, from), "    preflight: []\n", section.AsSpan(to));
        return string.Concat(intents.AsSpan(0, start), replaced, intents.AsSpan(end));
    }

    private static string Read(string repositoryPath) =>
        File.ReadAllText(ContextSystemHelpers.RepoPath(repositoryPath.Split('/'))).ReplaceLineEndings("\n");
}

/// <summary>Validator for <c>.agents/contract/intents.yaml</c> against its schema and the repository.</summary>
internal static class IntentContract
{
    private static readonly string[] StructuralClasses = ["wire", "seam", "build"];
    private static readonly string[] AdversarialProtocols = ["adversarial_invariant_check", "anonymized_epistemic_mad"];

    /// <summary>Repository facts the catalogue is resolved against.</summary>
    internal sealed record RepositoryFacts(
        JsonElement IntentSchema,
        IReadOnlySet<string> InvariantIds,
        IReadOnlySet<string> Skills,
        IReadOnlySet<string> TestProjects,
        Func<string, bool> PathExists)
    {
        public static RepositoryFacts Load()
        {
            string Root(params string[] segments) => ContextSystemHelpers.RepoPath(segments);
            using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(Root(".agents", "contract", "schema.json")));
            using JsonDocument registry = JsonDocument.Parse(File.ReadAllText(Root(".agents", "contract", "invariants.json")));
            return new RepositoryFacts(
                schema.RootElement.GetProperty("$defs").GetProperty("intent").Clone(),
                registry.RootElement.GetProperty("invariants").EnumerateArray().Select(entry => entry.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal),
                Directory.EnumerateDirectories(Root(".agents", "skills"))
                    .Where(directory => File.Exists(Path.Combine(directory, "SKILL.md")))
                    .Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.Ordinal),
                new[] { Root("tests"), Root("eng") }
                    .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories))
                    .Select(Path.GetFileNameWithoutExtension).OfType<string>().ToHashSet(StringComparer.Ordinal),
                path => File.Exists(Root(path.Split('/'))) || Directory.Exists(Root(path.Split('/'))));
        }
    }

    public static string[] Validate(string yamlText, RepositoryFacts facts)
    {
        var violations = new List<string>();
        var yaml = new YamlStream();
        yaml.Load(new StringReader(yamlText));
        var intents = ((YamlSequenceNode)((YamlMappingNode)yaml.Documents.Single().RootNode).Children[new YamlScalarNode("intents")])
            .Children.OfType<YamlMappingNode>().ToArray();

        JsonElement properties = facts.IntentSchema.GetProperty("properties");
        string[] required = facts.IntentSchema.GetProperty("required").EnumerateArray().Select(value => value.GetString()!).ToArray();
        JsonElement criticalityProperties = properties.GetProperty("criticality").GetProperty("properties");
        var ids = intents.Select(intent => Scalar(intent, "id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var triggerOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (YamlMappingNode intent in intents)
        {
            string id = Scalar(intent, "id") ?? "<missing id>";
            if (!seenIds.Add(id))
            {
                violations.Add($"duplicate intent id '{id}'");
            }

            foreach (string field in required.Where(field => !intent.Children.ContainsKey(new YamlScalarNode(field))))
            {
                violations.Add($"{id}: missing required field '{field}'");
            }

            foreach (string key in intent.Children.Keys.OfType<YamlScalarNode>().Select(key => key.Value!).Where(key => !properties.TryGetProperty(key, out _)))
            {
                violations.Add($"{id}: unknown field '{key}' (the schema is closed)");
            }

            CheckEnum(id, "surface_class", Scalar(intent, "surface_class"), properties, violations);
            CheckEnum(id, "category", Scalar(intent, "category"), properties, violations);
            if (intent.Children.TryGetValue(new YamlScalarNode("criticality"), out YamlNode? criticalityNode) && criticalityNode is YamlMappingNode criticality)
            {
                foreach (JsonProperty property in criticalityProperties.EnumerateObject().Where(property => property.Value.TryGetProperty("enum", out _)))
                {
                    CheckEnum(id, $"criticality.{property.Name}", Scalar(criticality, property.Name), criticalityProperties, violations, property.Name);
                }
            }

            string[] invariants = Sequence(intent, "invariant_ids");
            foreach (string invariant in invariants.Where(invariant => !facts.InvariantIds.Contains(invariant)))
            {
                violations.Add($"{id}: invariant {invariant} is not registered");
            }

            string? surfaceClass = Scalar(intent, "surface_class");
            if (surfaceClass is not null && StructuralClasses.Contains(surfaceClass))
            {
                if (Sequence(intent, "preflight").Length == 0)
                {
                    violations.Add($"{id}: {surfaceClass} intents require a non-empty preflight");
                }

                YamlMappingNode? crit = intent.Children.TryGetValue(new YamlScalarNode("criticality"), out YamlNode? node) ? node as YamlMappingNode : null;
                if (crit is null || !AdversarialProtocols.Contains(Scalar(crit, "review_protocol")))
                {
                    violations.Add($"{id}: {surfaceClass} intents require adversarial review");
                }

                if (crit is null || Scalar(crit, "required_model_tier") != "advanced")
                {
                    violations.Add($"{id}: {surfaceClass} intents require the advanced model tier");
                }
            }

            foreach (string trigger in Sequence(intent, "triggers"))
            {
                if (triggerOwners.TryGetValue(trigger, out string? owner) && owner != id)
                {
                    violations.Add($"{id}: trigger '{trigger}' collides with intent '{owner}'");
                }

                triggerOwners[trigger] = id;
            }

            foreach (string document in Sequence(intent, "must_read_docs").Concat(Sequence(intent, "docs_to_update")).Concat(Sequence(intent, "load_rules")).Where(path => !facts.PathExists(path)))
            {
                violations.Add($"{id}: referenced path '{document}' does not exist");
            }

            foreach (string skill in Sequence(intent, "load_skills").Where(skill => !facts.Skills.Contains(skill)))
            {
                violations.Add($"{id}: skill '{skill}' does not exist");
            }

            foreach (string project in Sequence(intent, "minimum_tests").Where(project => !facts.TestProjects.Contains(project)))
            {
                violations.Add($"{id}: test project '{project}' does not exist");
            }

            foreach (string related in Sequence(intent, "related_intents").Where(related => !ids.Contains(related)))
            {
                violations.Add($"{id}: related intent '{related}' does not exist");
            }
        }

        return violations.ToArray();
    }

    private static void CheckEnum(string id, string label, string? value, JsonElement properties, List<string> violations, string? property = null)
    {
        if (value is null || !properties.TryGetProperty(property ?? label, out JsonElement definition) || !definition.TryGetProperty("enum", out JsonElement allowed))
        {
            return;
        }

        if (!allowed.EnumerateArray().Any(option => option.GetString() == value))
        {
            violations.Add($"{id}: {label} '{value}' is not an allowed value");
        }
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value) && value is YamlScalarNode scalar ? scalar.Value : null;

    private static string[] Sequence(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value) && value is YamlSequenceNode sequence
            ? sequence.Children.OfType<YamlScalarNode>().Select(item => item.Value!).ToArray()
            : [];
}
