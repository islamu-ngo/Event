namespace Event.Architecture.Tests;

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using YamlDotNet.RepresentationModel;

/// <summary>
/// Proves that the required CI workflow executes the analyzer families and governance gates declared in
/// <c>eng/enforcement/</c>: every code-building job is covered or carries an owned, unexpired exemption;
/// every declared gate runs unconditionally inside the required workflow without <c>continue-on-error</c>;
/// every <c>.editorconfig</c> error rule is reachable by an executing analyzer family; the required check is one
/// always-running job that needs every gating test lane; registered quarantines leave every gating lane and run in
/// exactly one reporting lane the required check does not need; post-build conditions read the declared analyzer
/// build; and every test lane declares a minimum test count.
/// </summary>
[Category("Governance")]
public sealed class EnforcementParityTests
{
    /// <summary>Unique tail of the analyzed solution build; mutations insert MSBuild overrides before it.</summary>
    private const string AnalyzedBuildTail = "2>&1 | tee artifacts/build/fast-build.log";

    /// <summary>The one gate condition that runs a step after the analyzed build even when an earlier step failed.</summary>
    private const string PostBuildCondition = "${{ !cancelled() && steps.build.outcome == 'success' }}";

    /// <summary>The required aggregate's dependency list; mutations drop or add a job.</summary>
    private const string AggregateNeeds =
        "    needs:\n      - analyzed-build\n      - static-checks\n      - unit-tests\n      - infrastructure-tests\n"
        + "      - setup-live-tests\n      - blazor-tests\n      - standalone-tests\n      - integration-tests\n"
        + "      - database-provider-matrix\n";

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Test]
    public async Task RequiredCallerEnablesIntegrationLanes()
    {
        string caller = File.ReadAllText(ContextSystemHelpers.RepoPath(".github", "workflows", "test.yml"));
        await Assert.That(EnforcementParity.IntegrationCallerViolation(caller)).IsNull();
    }

    [Test]
    public async Task RequiredCallerRejectsExplicitlyDisabledIntegrationLanes()
    {
        const string caller = """
            jobs:
              run-tests:
                uses: ./.github/workflows/_build-test.yml
                with:
                  run-fast-tests: ${{ needs.detect-build-test-changes.outputs.run-tests == 'true' }}
                  run-integration-tests: false
            """;

        await Assert.That(EnforcementParity.IntegrationCallerViolation(caller))
            .IsEqualTo("test.yml job 'run-tests' must enable integration tests whenever fast tests are selected.");
    }

    [Test]
    public async Task RequiredWorkflowExecutesDeclaredAnalyzerFamiliesAndGates()
    {
        string[] violations = EnforcementParity.Validate(EnforcementInputs.LoadCommitted(), Today);
        foreach (string violation in violations)
        {
            Console.Error.WriteLine(violation);
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task ImageResolverCannotCompileUnderNonCompilingJobClassification()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string mutated = ReplaceOnce(
            inputs.RequiredWorkflow,
            "      - name: Read PostgreSQL Image Pin",
            "      - name: Compile in the image resolver\n"
                + "        run: dotnet build --configuration Release\n"
                + "      - name: Read PostgreSQL Image Pin");

        string[] violations = EnforcementParity.Validate(inputs with { RequiredWorkflow = mutated }, Today);

        await Assert.That(violations)
            .Contains("job 'resolve-test-images' compiles code but policy.json declares builds_code: false");
    }

    [Test]
    public async Task AnalyzerDisablingFlagOnTheRequiredBuildFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string mutated = ReplaceOnce(inputs.RequiredWorkflow, AnalyzedBuildTail, "-p:RunAnalyzers=false " + AnalyzedBuildTail);

        string[] violations = EnforcementParity.Validate(inputs with { RequiredWorkflow = mutated }, Today);

        await AssertAnyContains(violations, "job 'analyzed-build' step 'Build' disables analyzer family 'package'");
        await AssertAnyContains(violations, "is not executed by any declared analyzer gate");
    }

    [Test]
    public async Task GateDeclaredOnlyInAnOptionalWorkflowFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string movedGate = ReplaceOnce(
            inputs.CiGates,
            "\"workflow\": \".github/workflows/_build-test.yml\",\n      \"job\": \"analyzed-build\",\n      \"step\": \"Governance Gates\"",
            "\"workflow\": \".github/workflows/agent-context.yml\",\n      \"job\": \"analyzed-build\",\n      \"step\": \"Governance Gates\"");
        string removedStep = ReplaceOnce(inputs.RequiredWorkflow, "- name: Governance Gates", "- name: Governance Feedback");

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { CiGates = movedGate }, Today),
            "gate 'governance-architecture-tests' is declared in '.github/workflows/agent-context.yml'");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = removedStep }, Today),
            "gate 'governance-architecture-tests' has no step 'Governance Gates' in job 'analyzed-build'");

        const string FastFeedbackPath = ".github/workflows/agent-context.yml";
        await Assert.That(inputs.FastFeedbackWorkflows.ContainsKey(FastFeedbackPath)).IsTrue();
        var optionalOnly = new Dictionary<string, string>(inputs.FastFeedbackWorkflows, StringComparer.Ordinal)
        {
            [FastFeedbackPath] = inputs.FastFeedbackWorkflows[FastFeedbackPath] + """

                      - name: Optional Only Audit
                        run: dotnet run --project eng/tools/Explore.AssuranceAudit/Explore.AssuranceAudit.csproj -- . --census json

                """,
        };
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { FastFeedbackWorkflows = optionalOnly }, Today),
            "step 'Optional Only Audit' matches no required gate in ci-gates.json");
    }

    [Test]
    public async Task GateGuardedByANarrowerLaneOrContinueOnErrorFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        const string GovernanceStep = "- name: Governance Gates\n        id: test_governance\n        if: ";
        string narrowed = ReplaceOnce(
            inputs.RequiredWorkflow,
            GovernanceStep + PostBuildCondition,
            GovernanceStep + "${{ !cancelled() && steps.build.outcome == 'success' && inputs.run-architecture-tests }}");
        string tolerated = ReplaceOnce(
            inputs.RequiredWorkflow,
            GovernanceStep + PostBuildCondition,
            GovernanceStep + PostBuildCondition + "\n        continue-on-error: true");

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = narrowed }, Today),
            "gate 'governance-architecture-tests' step condition");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = tolerated }, Today),
            "sets continue-on-error");
    }

    [Test]
    public async Task ExpiredOrUnusedExemptionFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        JsonArray committed = JsonNode.Parse(inputs.Exemptions)!.AsArray();
        await Assert.That(committed.Count).IsGreaterThan(0)
            .Because("the lane, integration and provider-matrix jobs carry declared exemptions");

        JsonArray expired = JsonNode.Parse(inputs.Exemptions)!.AsArray();
        expired[0]!["expires_on"] = Today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        JsonArray unused = JsonNode.Parse(inputs.Exemptions)!.AsArray();
        unused.Add(new JsonObject
        {
            ["workflow"] = ".github/workflows/_build-test.yml",
            ["job"] = "static-checks",
            ["step"] = "Linting Check",
            ["families"] = new JsonArray("sdk"),
            ["owner"] = "platform-build",
            ["reason"] = "fixture",
            ["compensating_coverage"] = "fixture",
            ["expires_on"] = "2099-01-01",
        });

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { Exemptions = expired.ToJsonString() }, Today), "expired on");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { Exemptions = unused.ToJsonString() }, Today),
            "exemption for job 'static-checks' step 'Linting Check' is unused");
    }

    [Test]
    public async Task UnreachableEditorconfigErrorRuleFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string orphan = inputs.EditorConfig + "\ndotnet_diagnostic.XX9999.severity = error\n";
        string sdkOff = ReplaceOnce(inputs.RequiredWorkflow, AnalyzedBuildTail, "-p:EnableNETAnalyzers=false " + AnalyzedBuildTail);

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { EditorConfig = orphan }, Today),
            "error rule 'XX9999' belongs to no declared analyzer family");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = sdkOff }, Today),
            "error rule 'CA1001' requires analyzer family 'sdk'");
    }

    [Test]
    public async Task NamingRuleIsClassifiedSeparatelyFromDiagnostics()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string withoutDeclaration = ReplaceOnce(
            inputs.Policy,
            "\"rule\": \"interface_should_be_begins_with_i\"",
            "\"rule\": \"some_other_rule\"");
        string brokenCoverage = ReplaceOnce(
            inputs.Policy,
            "NamingConventionTests/Interfaces_ShouldStartWith_I",
            "NamingConventionTests/MissingMethod");

        string[] undeclared = EnforcementParity.Validate(inputs with { Policy = withoutDeclaration }, Today);
        await AssertAnyContains(undeclared, "naming rule 'interface_should_be_begins_with_i' is error but no gate sets EnforceCodeStyleInBuild=true");
        await Assert.That(undeclared.Any(v => v.Contains("belongs to no declared analyzer family", StringComparison.Ordinal))).IsFalse();
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { Policy = brokenCoverage }, Today),
            "compensating coverage 'NamingConventionTests/MissingMethod' does not resolve");
    }

    [Test]
    public async Task PolicyDefaultsMatchDirectoryBuildProps()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string drifted = ReplaceOnce(
            inputs.BuildProps, "<EnableNETAnalyzers>true</EnableNETAnalyzers>", "<EnableNETAnalyzers>false</EnableNETAnalyzers>");

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { BuildProps = drifted }, Today),
            "repository default 'EnableNETAnalyzers' is 'false' in Directory.Build.props but 'true' in policy.json");
    }

    [Test]
    public async Task RequiredAggregateRunsAlways()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        const string Declared = "    name: Build & Test\n    if: ${{ always() }}\n";
        string cancellable = ReplaceOnce(inputs.RequiredWorkflow, Declared, "    name: Build & Test\n    if: ${{ !cancelled() }}\n");
        string tolerated = ReplaceOnce(inputs.RequiredWorkflow, Declared, Declared + "    continue-on-error: true\n");
        string renamed = ReplaceOnce(inputs.RequiredWorkflow, "    name: Build & Test\n", "    name: Required Check\n");
        string duplicated = ReplaceOnce(inputs.RequiredWorkflow, "    name: Unit and Contract Tests\n", "    name: Build & Test\n");

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = cancellable }, Today),
            "required check job 'required-check' runs on '${{ !cancelled() }}' instead of 'always()'");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = tolerated }, Today),
            "job 'required-check' in '.github/workflows/_build-test.yml' sets continue-on-error");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = renamed }, Today),
            "required check 'Build & Test' must be exactly one job of the required workflow; found 0");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = duplicated }, Today),
            "required check 'Build & Test' must be exactly one job of the required workflow; found 2");
    }

    [Test]
    public async Task RequiredAggregateNeedsEveryLane()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string missingLane = ReplaceOnce(
            inputs.RequiredWorkflow, AggregateNeeds, ReplaceOnce(AggregateNeeds, "      - blazor-tests\n", string.Empty));
        string missingGate = ReplaceOnce(
            inputs.RequiredWorkflow, AggregateNeeds, ReplaceOnce(AggregateNeeds, "      - static-checks\n", string.Empty));
        string sideJob = ReplaceOnce(inputs.RequiredWorkflow, AggregateNeeds, AggregateNeeds + "      - upload-fast-coverage\n");
        string undecided = ReplaceOnce(
            inputs.RequiredWorkflow, "ISLAMU.ReleaseEngineering.dll decide-required-check", "ISLAMU.ReleaseEngineering.dll verify-tools");

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = missingLane }, Today),
            "required check job 'required-check' does not need test lane 'blazor-tests'");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = missingGate }, Today),
            "required check job 'required-check' does not need gate job 'static-checks'");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = sideJob }, Today),
            "required check job 'required-check' needs 'upload-fast-coverage', which runs no test lane");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = undecided }, Today),
            "required check job 'required-check' has no step running 'decide-required-check'");
    }

    [Test]
    public async Task QuarantinedTestsRunInTheirOwnLaneAndDecideNoRequiredOne()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string included = ReplaceOnce(
            inputs.RequiredWorkflow, "[(Category!=Runtime)&(Category!=Quarantine)]", "[Category!=Runtime]");
        string gated = ReplaceOnce(inputs.RequiredWorkflow, AggregateNeeds, AggregateNeeds + "      - quarantined-tests\n");
        string unreported = ReplaceOnce(
            inputs.RequiredWorkflow, "\"/*/*/*/*[Category=Quarantine]\"", "\"/*/*/*/*[Category=Flaky]\"");

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = included }, Today),
            "job 'infrastructure-tests' step 'Unit Tests — Infrastructure' runs dotnet test without excluding Category=Quarantine");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = gated }, Today),
            "required check job 'required-check' needs quarantine lane 'quarantined-tests'");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = unreported }, Today),
            "no job of the required workflow runs only [Category=Quarantine] tests");
    }

    [Test]
    public async Task PostBuildConditionReferencesDeclaredBuildGate()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string renamed = ReplaceOnce(
            inputs.RequiredWorkflow,
            "        id: build\n        if: ${{ inputs.run-fast-tests }}\n",
            "        id: compile\n        if: ${{ inputs.run-fast-tests }}\n");
        string early = ReplaceOnce(
            inputs.RequiredWorkflow,
            "      - name: Restore\n        if: ${{ inputs.run-fast-tests }}",
            "      - name: Restore\n        if: " + PostBuildCondition);

        string[] renamedViolations = EnforcementParity.Validate(inputs with { RequiredWorkflow = renamed }, Today);
        await AssertAnyContains(renamedViolations, "gate 'analyzer-build' step 'Build' must declare id 'build'");
        await AssertAnyContains(renamedViolations, "job 'analyzed-build' step 'Governance Gates' condition reads steps.build, which is not an earlier step");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = early }, Today),
            "job 'analyzed-build' step 'Restore' condition reads steps.build, which is not an earlier step of the same job");
    }

    [Test]
    public async Task EveryTestLaneDeclaresAFloor()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string unfloored = ReplaceSingleMatch(
            inputs.RequiredWorkflow, @"(Event\.Domain\.UnitTests\.csproj[^\n]*?) --minimum-expected-tests \d+", "$1");
        string zero = ReplaceSingleMatch(
            inputs.RequiredWorkflow, @"(Event\.Domain\.UnitTests\.csproj[^\n]*?--minimum-expected-tests )\d+", "${1}0");
        const string Expected = "job 'unit-tests' step 'Unit Tests — Domain' runs dotnet test without a positive --minimum-expected-tests floor";

        await AssertAnyContains(EnforcementParity.Validate(inputs with { RequiredWorkflow = unfloored }, Today), Expected);
        await AssertAnyContains(EnforcementParity.Validate(inputs with { RequiredWorkflow = zero }, Today), Expected);
    }

    [Test]
    public async Task EveryDeclaredTestLaneKeepsRunningAtItsFloor()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string dropped = ReplaceSingleMatch(
            inputs.RequiredWorkflow, @"dotnet test --project tests/Event\.Domain\.UnitTests/[^\n]*", "dotnet --info");
        string lowered = ReplaceOnce(inputs.RequiredWorkflow, "--minimum-expected-tests 4317", "--minimum-expected-tests 4316");
        string narrowed = ReplaceSingleMatch(
            inputs.RequiredWorkflow,
            @"(Event\.Domain\.UnitTests\.csproj[^\n]*?--treenode-filter ""/\*/\*/)\*",
            "${1}Smoke");
        const string Lane = "'tests/Event.Domain.UnitTests/Event.Domain.UnitTests.csproj'";

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = dropped }, Today),
            $"test lane {Lane} with filter '/*/*/*/*[Category!=Quarantine]' declared in ci-gates.json is run by no job");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = lowered }, Today),
            $"job 'unit-tests' step 'Unit Tests — Domain' lowers the floor of {Lane} to 4316; ci-gates.json declares 4317");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = narrowed }, Today),
            $"job 'unit-tests' step 'Unit Tests — Domain' runs {Lane} with filter '/*/*/Smoke/*[Category!=Quarantine]', which ci-gates.json test_lanes does not declare");
    }

    private static string ReplaceSingleMatch(string text, string pattern, string replacement)
    {
        var regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
        if (regex.Count(text) != 1)
        {
            throw new InvalidOperationException($"Fixture pattern must match exactly once: {pattern}");
        }

        return regex.Replace(text, replacement, 1);
    }

    private static string ReplaceOnce(string text, string oldValue, string newValue)
    {
        int index = text.IndexOf(oldValue, StringComparison.Ordinal);
        if (index < 0 || text.IndexOf(oldValue, index + oldValue.Length, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidOperationException($"Fixture anchor must occur exactly once: {oldValue}");
        }

        return string.Concat(text.AsSpan(0, index), newValue, text.AsSpan(index + oldValue.Length));
    }

    private static async Task AssertAnyContains(string[] violations, string expected)
    {
        await Assert.That(violations.Any(violation => violation.Contains(expected, StringComparison.Ordinal)))
            .IsTrue()
            .Because($"expected a violation containing \"{expected}\" but got: {string.Join(" | ", violations)}");
    }
}

/// <summary>Committed governance inputs, held as text so negative fixtures can mutate them in memory.</summary>
internal sealed record EnforcementInputs(
    string RequiredWorkflow,
    IReadOnlyDictionary<string, string> FastFeedbackWorkflows,
    string Policy,
    string Exemptions,
    string CiGates,
    string EditorConfig,
    string BuildProps)
{
    public static EnforcementInputs LoadCommitted()
    {
        string policy = Read("eng/enforcement/policy.json");
        using JsonDocument document = JsonDocument.Parse(policy);
        var fastFeedback = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonElement workflow in document.RootElement.GetProperty("fast_feedback_workflows").EnumerateArray())
        {
            string path = workflow.GetString()!;
            if (File.Exists(ContextSystemHelpers.RepoPath(path.Split('/'))))
            {
                fastFeedback[path] = Read(path);
            }
        }

        return new EnforcementInputs(
            Read(document.RootElement.GetProperty("required_workflow").GetString()!),
            fastFeedback,
            policy,
            Read("eng/enforcement/analyzer-exemptions.json"),
            Read("eng/enforcement/ci-gates.json"),
            Read(".editorconfig"),
            Read("Directory.Build.props"));
    }

    private static string Read(string repositoryPath) =>
        File.ReadAllText(ContextSystemHelpers.RepoPath(repositoryPath.Split('/'))).ReplaceLineEndings("\n");
}

/// <summary>Pure validator over <see cref="EnforcementInputs"/>; returns one actionable message per violation.</summary>
internal static partial class EnforcementParity
{
    internal static string? IntegrationCallerViolation(string caller)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(caller));
        if (yaml.Documents.Single().RootNode is YamlMappingNode root
            && root.Children.TryGetValue(new YamlScalarNode("jobs"), out var jobsNode)
            && jobsNode is YamlMappingNode jobs
            && jobs.Children.TryGetValue(new YamlScalarNode("run-tests"), out var jobNode)
            && jobNode is YamlMappingNode job
            && job.Children.TryGetValue(new YamlScalarNode("uses"), out var uses)
            && uses is YamlScalarNode { Value: "./.github/workflows/_build-test.yml" }
            && job.Children.TryGetValue(new YamlScalarNode("with"), out var with)
            && with is YamlMappingNode inputs
            && inputs.Children.TryGetValue(new YamlScalarNode("run-fast-tests"), out var fast)
            && fast is YamlScalarNode { Value: "${{ needs.detect-build-test-changes.outputs.run-tests == 'true' }}" }
            && inputs.Children.TryGetValue(new YamlScalarNode("run-integration-tests"), out var integration)
            && integration is YamlScalarNode { Value: "${{ needs.detect-build-test-changes.outputs.run-tests == 'true' }}" })
        {
            return null;
        }

        return "test.yml job 'run-tests' must enable integration tests whenever fast tests are selected.";
    }

    /// <summary>The tree-node filter tail that selects only registered quarantines.</summary>
    private const string QuarantineSelector = "[Category=Quarantine]";

    /// <summary>The tree-node filter term every gating lane carries so a registered quarantine never decides it.</summary>
    private const string QuarantineExclusion = "Category!=Quarantine";

    private static readonly Dictionary<string, string> SdkDefaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RunAnalyzers"] = "true",
        ["RunAnalyzersDuringBuild"] = "true",
        ["EnableNETAnalyzers"] = "true",
        ["EnforceCodeStyleInBuild"] = "false",
    };

    public static string[] Validate(EnforcementInputs inputs, DateOnly today)
    {
        var violations = new List<string>();
        using JsonDocument policyDocument = JsonDocument.Parse(inputs.Policy);
        using JsonDocument exemptionDocument = JsonDocument.Parse(inputs.Exemptions);
        using JsonDocument gateDocument = JsonDocument.Parse(inputs.CiGates);
        JsonElement policy = policyDocument.RootElement;
        string requiredWorkflowPath = policy.GetProperty("required_workflow").GetString()!;
        Dictionary<string, string> defaults = ValidateDefaults(policy, inputs.BuildProps, violations);
        IReadOnlyList<Family> families = ReadFamilies(policy);
        WorkflowModel required = WorkflowModel.Parse(inputs.RequiredWorkflow);
        IReadOnlyList<Exemption> exemptions = ReadExemptions(exemptionDocument.RootElement, today, violations);
        IReadOnlyList<Gate> gates = ReadGates(gateDocument.RootElement, requiredWorkflowPath, violations);
        string[] allowedConditions = policy.GetProperty("allowed_gate_conditions").EnumerateArray()
            .Select(condition => condition.GetString()!).ToArray();

        ValidateNoContinueOnError(required, requiredWorkflowPath, violations);
        ValidateJobCoverage(policy, required, defaults, families, exemptions, violations);
        ValidateGates(gates, required, allowedConditions, violations);
        ValidateRequiredCheck(policy, required, gates, violations);
        ValidateStepReferences(policy, required, gates, violations);
        ValidateTestFloors(required, violations);
        ValidateTestLanes(gateDocument.RootElement, required, violations);
        ValidateReachability(policy, inputs.EditorConfig, required, gates, defaults, families, today, violations);
        ValidateFastFeedback(inputs.FastFeedbackWorkflows, gates, violations);

        foreach (Exemption unused in exemptions.Where(exemption => !exemption.Used))
        {
            violations.Add($"exemption for job '{unused.Job}' step '{unused.Step}' is unused; remove it from analyzer-exemptions.json");
        }

        return violations.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private static Dictionary<string, string> ValidateDefaults(JsonElement policy, string buildProps, List<string> violations)
    {
        XDocument props = XDocument.Parse(buildProps);
        var declared = props.Root!.Elements("PropertyGroup")
            .Where(group => group.Attribute("Condition") is null)
            .SelectMany(group => group.Elements())
            .GroupBy(element => element.Name.LocalName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Value.Trim(), StringComparer.OrdinalIgnoreCase);
        var defaults = new Dictionary<string, string>(SdkDefaults, StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty property in policy.GetProperty("repository_defaults").GetProperty("msbuild_properties").EnumerateObject())
        {
            string expected = property.Value.GetString()!;
            string actual = declared.TryGetValue(property.Name, out string? value)
                ? value
                : SdkDefaults.GetValueOrDefault(property.Name, "<unset>");
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"repository default '{property.Name}' is '{actual}' in Directory.Build.props but '{expected}' in policy.json");
            }

            defaults[property.Name] = actual;
        }

        return defaults;
    }

    private static IReadOnlyList<Family> ReadFamilies(JsonElement policy) =>
        policy.GetProperty("analyzer_families").EnumerateArray()
            .Select(family => new Family(
                family.GetProperty("id").GetString()!,
                family.GetProperty("enabled_when").EnumerateObject()
                    .ToDictionary(property => property.Name, property => property.Value.GetString()!, StringComparer.OrdinalIgnoreCase),
                family.GetProperty("diagnostic_prefixes").EnumerateArray().Select(prefix => prefix.GetString()!).ToArray()))
            .ToArray();

    private static IReadOnlyList<Exemption> ReadExemptions(JsonElement root, DateOnly today, List<string> violations)
    {
        var exemptions = new List<Exemption>();
        foreach (JsonElement entry in root.EnumerateArray())
        {
            string Field(string name) => entry.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!.Trim()
                : string.Empty;

            string job = Field("job");
            string step = Field("step");
            foreach (string name in new[] { "workflow", "job", "step", "owner", "reason", "compensating_coverage", "expires_on" })
            {
                if (Field(name).Length == 0)
                {
                    violations.Add($"exemption for job '{job}' step '{step}' is missing '{name}'");
                }
            }

            if (!DateOnly.TryParseExact(Field("expires_on"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly expiresOn))
            {
                violations.Add($"exemption for job '{job}' step '{step}' has a malformed expires_on '{Field("expires_on")}'");
            }
            else if (expiresOn < today)
            {
                violations.Add($"exemption for job '{job}' step '{step}' expired on {expiresOn:yyyy-MM-dd}; renew it with a new reviewed decision or restore analyzer coverage");
            }

            string[] families = entry.TryGetProperty("families", out JsonElement familyArray) && familyArray.ValueKind == JsonValueKind.Array
                ? familyArray.EnumerateArray().Select(family => family.GetString()!).ToArray()
                : [];
            if (families.Length == 0)
            {
                violations.Add($"exemption for job '{job}' step '{step}' names no analyzer families");
            }

            exemptions.Add(new Exemption(Field("workflow"), job, step, families));
        }

        return exemptions;
    }

    private static IReadOnlyList<Gate> ReadGates(JsonElement root, string requiredWorkflowPath, List<string> violations)
    {
        var gates = new List<Gate>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement entry in root.GetProperty("gates").EnumerateArray())
        {
            var gate = new Gate(
                entry.GetProperty("id").GetString()!,
                entry.GetProperty("workflow").GetString()!,
                entry.GetProperty("job").GetString()!,
                entry.GetProperty("step").GetString()!,
                entry.GetProperty("command").GetString()!,
                entry.TryGetProperty("required", out JsonElement required) && required.ValueKind == JsonValueKind.True);
            if (!ids.Add(gate.Id))
            {
                violations.Add($"gate '{gate.Id}' is declared more than once in ci-gates.json");
            }

            if (!gate.Required)
            {
                violations.Add($"gate '{gate.Id}' is not marked required: true; an optional gate is not a control");
            }

            if (!string.Equals(gate.Workflow, requiredWorkflowPath, StringComparison.Ordinal))
            {
                violations.Add($"gate '{gate.Id}' is declared in '{gate.Workflow}' instead of the required workflow '{requiredWorkflowPath}'");
            }

            gates.Add(gate);
        }

        return gates;
    }

    private static void ValidateNoContinueOnError(WorkflowModel workflow, string path, List<string> violations)
    {
        foreach (WorkflowJob job in workflow.Jobs)
        {
            if (job.ContinueOnError)
            {
                violations.Add($"job '{job.Name}' in '{path}' sets continue-on-error; required-workflow jobs must fail closed");
            }

            foreach (WorkflowStep step in job.Steps.Where(step => step.ContinueOnError))
            {
                violations.Add($"job '{job.Name}' step '{step.Name}' in '{path}' sets continue-on-error; required-workflow steps must fail closed");
            }
        }
    }

    private static void ValidateJobCoverage(
        JsonElement policy,
        WorkflowModel workflow,
        Dictionary<string, string> defaults,
        IReadOnlyList<Family> families,
        IReadOnlyList<Exemption> exemptions,
        List<string> violations)
    {
        var declaredJobs = policy.GetProperty("jobs").EnumerateArray().ToDictionary(
            job => job.GetProperty("job").GetString()!,
            job => (BuildsCode: job.GetProperty("builds_code").GetBoolean(),
                Required: job.GetProperty("required_families").EnumerateArray().Select(family => family.GetString()!).ToArray()),
            StringComparer.Ordinal);

        foreach (WorkflowJob job in workflow.Jobs)
        {
            if (!declaredJobs.TryGetValue(job.Name, out var declaration))
            {
                violations.Add($"job '{job.Name}' is not classified in policy.json jobs; declare builds_code and required_families");
                continue;
            }

            var compiling = job.Steps.SelectMany(step => step.Commands.Where(command => command.Compiles).Select(command => (step, command))).ToArray();
            if (!declaration.BuildsCode && compiling.Length > 0)
            {
                violations.Add($"job '{job.Name}' compiles code but policy.json declares builds_code: false");
            }

            if (declaration.BuildsCode && compiling.Length == 0)
            {
                violations.Add($"job '{job.Name}' is declared builds_code: true but runs no compiling dotnet command");
            }

            foreach ((WorkflowStep step, DotnetCommand command) in compiling)
            {
                foreach (string familyId in declaration.Required)
                {
                    Family family = families.Single(candidate => candidate.Id == familyId);
                    if (family.IsEnabled(command.EffectiveProperties(defaults)))
                    {
                        continue;
                    }

                    Exemption? exemption = exemptions.FirstOrDefault(candidate =>
                        candidate.Job == job.Name && candidate.Step == step.Name && candidate.Families.Contains(familyId, StringComparer.Ordinal));
                    if (exemption is null)
                    {
                        violations.Add($"job '{job.Name}' step '{step.Name}' disables analyzer family '{familyId}' without an exemption: {command.Text}");
                    }
                    else
                    {
                        exemption.Used = true;
                    }
                }
            }
        }

        foreach (string missing in declaredJobs.Keys.Except(workflow.Jobs.Select(job => job.Name), StringComparer.Ordinal))
        {
            violations.Add($"policy.json classifies job '{missing}' but the required workflow has no such job");
        }
    }

    private static void ValidateGates(IReadOnlyList<Gate> gates, WorkflowModel workflow, string[] allowedConditions, List<string> violations)
    {
        foreach (Gate gate in gates)
        {
            WorkflowJob? job = workflow.Jobs.SingleOrDefault(candidate => candidate.Name == gate.Job);
            WorkflowStep? step = job?.Steps.SingleOrDefault(candidate => candidate.Name == gate.Step);
            if (job is null || step is null)
            {
                violations.Add($"gate '{gate.Id}' has no step '{gate.Step}' in job '{gate.Job}' of the required workflow");
                continue;
            }

            if (job.Condition is not null)
            {
                violations.Add($"gate '{gate.Id}' job '{gate.Job}' is conditional ('{job.Condition}'); a skipped job reports success");
            }

            if (step.Condition is not null && !allowedConditions.Contains(step.Condition, StringComparer.Ordinal))
            {
                violations.Add($"gate '{gate.Id}' step condition '{step.Condition}' is not in policy.json allowed_gate_conditions; a skipped step reports success");
            }

            if (!step.Run.Contains(gate.Command, StringComparison.Ordinal))
            {
                violations.Add($"gate '{gate.Id}' step '{gate.Step}' does not run its declared command: {gate.Command}");
            }
        }
    }

    /// <summary>
    /// GitHub reports a skipped job as success, even a skipped required check. The branch-protection context is
    /// therefore exactly one job that runs <c>always()</c>, needs every job running <c>dotnet test</c> or hosting a
    /// declared gate (and nothing else, so a coverage upload outage cannot decide it), and lets the native decider
    /// judge every result.
    /// </summary>
    private static void ValidateRequiredCheck(
        JsonElement policy, WorkflowModel workflow, IReadOnlyList<Gate> gates, List<string> violations)
    {
        JsonElement declaration = policy.GetProperty("required_check");
        string displayName = declaration.GetProperty("job_name").GetString()!;
        string condition = declaration.GetProperty("condition").GetString()!;
        string decider = declaration.GetProperty("decider_command").GetString()!;

        WorkflowJob[] named = workflow.Jobs
            .Where(job => string.Equals(job.DisplayName, displayName, StringComparison.Ordinal))
            .ToArray();
        if (named.Length != 1)
        {
            violations.Add($"required check '{displayName}' must be exactly one job of the required workflow; found {named.Length}");
            return;
        }

        WorkflowJob aggregate = named[0];
        if (!string.Equals(Expression(aggregate.Condition), condition, StringComparison.Ordinal))
        {
            violations.Add($"required check job '{aggregate.Name}' runs on '{aggregate.Condition ?? "<implicit success()>"}' instead of '{condition}'; a skipped required check reports success");
        }

        WorkflowJob[] lanes = workflow.Jobs
            .Where(job => job.Name != aggregate.Name && job.Steps.Any(step => step.Commands.Any(command => command.Verb == "test")))
            .ToArray();
        string[] quarantineLanes = lanes.Where(IsQuarantineLane).Select(job => job.Name).ToArray();
        WorkflowJob[] gatingLanes = lanes.Where(job => !quarantineLanes.Contains(job.Name, StringComparer.Ordinal)).ToArray();
        string[] testLaneNames = gatingLanes.Select(job => job.Name).ToArray();
        string[] gateJobNames = workflow.Jobs
            .Where(job => job.Name != aggregate.Name && gates.Any(gate => gate.Job == job.Name))
            .Select(job => job.Name)
            .Except(testLaneNames, StringComparer.Ordinal)
            .ToArray();
        foreach (string lane in testLaneNames.Except(aggregate.Needs, StringComparer.Ordinal))
        {
            violations.Add($"required check job '{aggregate.Name}' does not need test lane '{lane}'; that lane's failure would not fail the required check");
        }

        foreach (string job in gateJobNames.Except(aggregate.Needs, StringComparer.Ordinal))
        {
            violations.Add($"required check job '{aggregate.Name}' does not need gate job '{job}'; that gate's failure would not fail the required check");
        }

        foreach (string extra in aggregate.Needs.Except(testLaneNames.Concat(gateJobNames), StringComparer.Ordinal))
        {
            violations.Add(quarantineLanes.Contains(extra, StringComparer.Ordinal)
                ? $"required check job '{aggregate.Name}' needs quarantine lane '{extra}'; a registered, expiring quarantine would block unrelated work"
                : $"required check job '{aggregate.Name}' needs '{extra}', which runs no test lane or gate; only test lanes and gate jobs decide the required check");
        }

        ValidateQuarantineSplit(gatingLanes, quarantineLanes, violations);

        if (!aggregate.Steps.Any(step => step.Run.Contains(decider, StringComparison.Ordinal)))
        {
            violations.Add($"required check job '{aggregate.Name}' has no step running '{decider}'");
        }
    }

    /// <summary>
    /// A quarantine lane runs only registered quarantines: every one of its <c>dotnet test</c> commands selects
    /// <see cref="QuarantineSelector"/>. It reports but never decides the required check.
    /// </summary>
    private static bool IsQuarantineLane(WorkflowJob job) =>
        job.Steps.SelectMany(step => step.Commands).Where(command => command.Verb == "test")
            .All(command => command.TreenodeFilter?.EndsWith(QuarantineSelector, StringComparison.Ordinal) == true);

    /// <summary>
    /// A registered quarantine (INV-TEST-004) leaves every gating lane and still runs in exactly one reporting lane,
    /// so it can neither block unrelated work nor disappear. A gating lane that forgets the exclusion would let a
    /// quarantined test decide the required check; a workflow without the reporting lane would run it nowhere.
    /// </summary>
    private static void ValidateQuarantineSplit(IEnumerable<WorkflowJob> gatingLanes, string[] quarantineLanes, List<string> violations)
    {
        foreach (WorkflowJob job in gatingLanes)
        {
            foreach (WorkflowStep step in job.Steps)
            {
                foreach (DotnetCommand command in step.Commands.Where(command => command.Verb == "test"))
                {
                    if (command.TreenodeFilter?.Contains(QuarantineExclusion, StringComparison.Ordinal) != true)
                    {
                        violations.Add($"job '{job.Name}' step '{step.Name}' runs dotnet test without excluding Category=Quarantine; a registered quarantine would decide the required check");
                    }
                }
            }
        }

        if (quarantineLanes.Length != 1)
        {
            violations.Add($"no job of the required workflow runs only [Category=Quarantine] tests, or more than one does (found {quarantineLanes.Length}); a quarantined test must still run in exactly one reporting lane");
        }
    }

    /// <summary>
    /// Post-build steps run on <c>steps.build.outcome == 'success'</c>, so the referenced step must be the declared
    /// analyzer-build gate. A condition reading a later or missing step is never true, so every <c>steps.&lt;id&gt;</c>
    /// reference must name an earlier step of the same job; otherwise the step silently skips and reports success.
    /// </summary>
    private static void ValidateStepReferences(JsonElement policy, WorkflowModel workflow, IReadOnlyList<Gate> gates, List<string> violations)
    {
        JsonElement declaration = policy.GetProperty("build_step");
        string gateId = declaration.GetProperty("gate").GetString()!;
        string stepId = declaration.GetProperty("step_id").GetString()!;
        Gate? gate = gates.SingleOrDefault(candidate => candidate.Id == gateId);
        if (gate is null)
        {
            violations.Add($"policy.json build_step names gate '{gateId}', which ci-gates.json does not declare");
        }
        else if (workflow.Jobs.SingleOrDefault(job => job.Name == gate.Job)?.Steps.SingleOrDefault(step => step.Name == gate.Step) is { } buildStep
            && !string.Equals(buildStep.Id, stepId, StringComparison.Ordinal))
        {
            violations.Add($"gate '{gateId}' step '{gate.Step}' must declare id '{stepId}'; post-build conditions read steps.{stepId}.outcome");
        }

        foreach (WorkflowJob job in workflow.Jobs)
        {
            var earlier = new HashSet<string>(StringComparer.Ordinal);
            foreach (WorkflowStep step in job.Steps)
            {
                foreach (Match reference in StepReferencePattern().Matches(step.Condition ?? string.Empty))
                {
                    string id = reference.Groups["id"].Value;
                    if (!earlier.Contains(id))
                    {
                        violations.Add($"job '{job.Name}' step '{step.Name}' condition reads steps.{id}, which is not an earlier step of the same job; the condition is never true and the step silently skips");
                    }
                }

                if (step.Id is not null)
                {
                    earlier.Add(step.Id);
                }
            }
        }
    }

    /// <summary>
    /// Every lane declares the fewest tests it may run. Microsoft.Testing.Platform exits 9 below the floor, so a
    /// lane whose filter, discovery or project silently shrinks fails instead of reporting success.
    /// </summary>
    private static void ValidateTestFloors(WorkflowModel workflow, List<string> violations)
    {
        foreach (WorkflowJob job in workflow.Jobs)
        {
            foreach (WorkflowStep step in job.Steps)
            {
                foreach (DotnetCommand command in step.Commands.Where(command => command.Verb == "test"))
                {
                    int index = command.Tokens.ToList().IndexOf("--minimum-expected-tests");
                    bool declared = index >= 0
                        && index + 1 < command.Tokens.Count
                        && int.TryParse(command.Tokens[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int floor)
                        && floor > 0;
                    if (!declared)
                    {
                        violations.Add($"job '{job.Name}' step '{step.Name}' runs dotnet test without a positive --minimum-expected-tests floor; a lane that silently runs fewer tests still reports success");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Splitting or reordering jobs must not lose a test run. Every declared lane (project and filter) runs in a
    /// deciding job with at least its floor, and every gating <c>dotnet test</c> command is declared.
    /// </summary>
    private static void ValidateTestLanes(JsonElement gateRoot, WorkflowModel workflow, List<string> violations)
    {
        var commands = workflow.Jobs
            .Where(job => job.Steps.Any(step => step.Commands.Any(command => command.Verb == "test")) && !IsQuarantineLane(job))
            .SelectMany(job => job.Steps.SelectMany(step => step.Commands
                .Where(command => command.Verb == "test")
                .Select(command => (Job: job.Name, Step: step.Name,
                    Lane: (Project: command.Option("--project") ?? string.Empty, Filter: command.TreenodeFilter ?? string.Empty),
                    Floor: int.TryParse(command.Option("--minimum-expected-tests"), NumberStyles.None, CultureInfo.InvariantCulture, out int floor)
                        ? floor : 0))))
            .ToArray();
        var declared = gateRoot.GetProperty("test_lanes").EnumerateArray().ToDictionary(
            lane => (Project: lane.GetProperty("project").GetString()!, Filter: lane.GetProperty("filter").GetString()!),
            lane => lane.GetProperty("floor").GetInt32());

        foreach (var lane in declared.Keys.Except(commands.Select(command => command.Lane)))
        {
            violations.Add($"test lane '{lane.Project}' with filter '{lane.Filter}' declared in ci-gates.json is run by no job of the required workflow");
        }

        foreach (var (job, step, lane, floor) in commands)
        {
            if (!declared.TryGetValue(lane, out int minimum))
            {
                violations.Add($"job '{job}' step '{step}' runs '{lane.Project}' with filter '{lane.Filter}', which ci-gates.json test_lanes does not declare");
            }
            else if (floor < minimum)
            {
                violations.Add($"job '{job}' step '{step}' lowers the floor of '{lane.Project}' to {floor}; ci-gates.json declares {minimum}");
            }
        }
    }

    private static string? Expression(string? condition)
    {
        string? trimmed = condition?.Trim();
        return trimmed is not null && trimmed.StartsWith("${{", StringComparison.Ordinal) && trimmed.EndsWith("}}", StringComparison.Ordinal)
            ? trimmed[3..^2].Trim()
            : trimmed;
    }

    private static void ValidateReachability(
        JsonElement policy,
        string editorConfig,
        WorkflowModel workflow,
        IReadOnlyList<Gate> gates,
        Dictionary<string, string> defaults,
        IReadOnlyList<Family> families,
        DateOnly today,
        List<string> violations)
    {
        var gateBuilds = gates
            .SelectMany(gate => workflow.Jobs.Where(job => job.Name == gate.Job)
                .SelectMany(job => job.Steps.Where(step => step.Name == gate.Step)))
            .SelectMany(step => step.Commands.Where(command => command.Verb == "build"))
            .Select(command => command.EffectiveProperties(defaults))
            .ToArray();

        foreach (Match match in DiagnosticErrorPattern().Matches(editorConfig))
        {
            string id = match.Groups["id"].Value;
            Family? owner = families.FirstOrDefault(family => family.Owns(id));
            if (owner is null)
            {
                violations.Add($".editorconfig error rule '{id}' belongs to no declared analyzer family in policy.json");
            }
            else if (!gateBuilds.Any(owner.IsEnabled))
            {
                violations.Add($".editorconfig error rule '{id}' requires analyzer family '{owner.Id}', which is not executed by any declared analyzer gate");
            }
        }

        JsonElement editorconfigPolicy = policy.GetProperty("editorconfig");
        string requiredProperty = editorconfigPolicy.GetProperty("naming_rules_require").EnumerateObject().Single().Name;
        bool styleEnforced = gateBuilds.Any(properties =>
            string.Equals(properties.GetValueOrDefault(requiredProperty), "true", StringComparison.OrdinalIgnoreCase));
        var nonEnforcing = editorconfigPolicy.GetProperty("non_enforcing_naming_rules").EnumerateArray()
            .ToDictionary(entry => entry.GetProperty("rule").GetString()!, entry => entry, StringComparer.Ordinal);

        foreach (Match match in NamingErrorPattern().Matches(editorConfig))
        {
            string rule = match.Groups["rule"].Value;
            if (styleEnforced)
            {
                continue;
            }

            if (!nonEnforcing.TryGetValue(rule, out JsonElement declaration))
            {
                violations.Add($".editorconfig naming rule '{rule}' is error but no gate sets {requiredProperty}=true and policy.json declares no non-enforcing entry for it");
                continue;
            }

            string expires = declaration.GetProperty("expires_on").GetString()!;
            if (!DateOnly.TryParseExact(expires, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly expiresOn)
                || expiresOn < today)
            {
                violations.Add($".editorconfig naming rule '{rule}' non-enforcing declaration expired or is malformed ('{expires}')");
            }

            string coverage = declaration.GetProperty("compensating_coverage").GetString()!;
            if (!ArchitectureTestResolves(coverage))
            {
                violations.Add($".editorconfig naming rule '{rule}' compensating coverage '{coverage}' does not resolve to an architecture test");
            }
        }
    }

    /// <summary>
    /// Every governance invocation in an optional workflow must correspond to a declared required gate, so fast
    /// feedback can duplicate a gate but never be its only home.
    /// </summary>
    private static void ValidateFastFeedback(IReadOnlyDictionary<string, string> fastFeedback, IReadOnlyList<Gate> gates, List<string> violations)
    {
        foreach ((string path, string text) in fastFeedback)
        {
            WorkflowModel workflow = WorkflowModel.Parse(text);
            foreach (WorkflowStep step in workflow.Jobs.SelectMany(job => job.Steps))
            {
                if (step.ContinueOnError)
                {
                    violations.Add($"step '{step.Name}' in '{path}' sets continue-on-error; governance feedback must fail closed");
                }

                foreach (string line in step.Run.Split('\n').Select(line => line.Trim()).Where(line => GovernanceInvocationPattern().IsMatch(line) && !line.StartsWith("dotnet build", StringComparison.Ordinal) && !line.StartsWith("dotnet restore", StringComparison.Ordinal)))
                {
                    if (!gates.Any(gate => gate.Required && line.Contains(gate.Command, StringComparison.Ordinal)))
                    {
                        violations.Add($"governance command in '{path}' step '{step.Name}' matches no required gate in ci-gates.json; fast feedback may never be the only gate: {line}");
                    }
                }
            }
        }
    }

    /// <summary>Resolves a <c>TypeName/MethodName</c> reference to a test method in this assembly.</summary>
    internal static bool ArchitectureTestResolves(string reference)
    {
        string[] parts = reference.Split('/');
        if (parts.Length != 2)
        {
            return false;
        }

        Type? type = typeof(EnforcementParityTests).Assembly.GetType($"Event.Architecture.Tests.{parts[0]}");
        MethodInfo? method = type?.GetMethod(parts[1], BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
        return method?.GetCustomAttribute<TestAttribute>() is not null;
    }

    [GeneratedRegex(@"^\s*dotnet_diagnostic\.(?<id>[A-Za-z0-9_]+)\.severity\s*=\s*error\b", RegexOptions.Multiline)]
    private static partial Regex DiagnosticErrorPattern();

    [GeneratedRegex(@"^\s*dotnet_naming_rule\.(?<rule>[A-Za-z0-9_]+)\.severity\s*=\s*error\b", RegexOptions.Multiline)]
    private static partial Regex NamingErrorPattern();

    [GeneratedRegex(@"\bdotnet\b.*(Explore\.AssuranceAudit|Event\.Architecture\.Tests)")]
    private static partial Regex GovernanceInvocationPattern();

    [GeneratedRegex(@"\bsteps\.(?<id>[A-Za-z_][A-Za-z0-9_-]*)\.")]
    private static partial Regex StepReferencePattern();

    private sealed record Family(string Id, IReadOnlyDictionary<string, string> EnabledWhen, string[] Prefixes)
    {
        public bool IsEnabled(IReadOnlyDictionary<string, string> properties) =>
            EnabledWhen.All(requirement => string.Equals(
                properties.GetValueOrDefault(requirement.Key), requirement.Value, StringComparison.OrdinalIgnoreCase));

        public bool Owns(string diagnosticId) =>
            Prefixes.Any(prefix => Regex.IsMatch(diagnosticId, $"^{Regex.Escape(prefix)}[0-9]+$", RegexOptions.CultureInvariant));
    }

    private sealed record Exemption(string Workflow, string Job, string Step, string[] Families)
    {
        public bool Used { get; set; }
    }

    private sealed record Gate(string Id, string Workflow, string Job, string Step, string Command, bool Required);
}

/// <summary>The subset of a GitHub Actions workflow that governance gates reason about.</summary>
internal sealed record WorkflowModel(IReadOnlyList<WorkflowJob> Jobs)
{
    public static WorkflowModel Parse(string text)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(text));
        var root = (YamlMappingNode)yaml.Documents.Single().RootNode;
        var jobs = (YamlMappingNode)root.Children[new YamlScalarNode("jobs")];
        return new WorkflowModel(jobs.Children.Select(pair => ParseJob(((YamlScalarNode)pair.Key).Value!, (YamlMappingNode)pair.Value)).ToArray());
    }

    private static WorkflowJob ParseJob(string key, YamlMappingNode job)
    {
        WorkflowStep[] steps = job.Children.TryGetValue(new YamlScalarNode("steps"), out YamlNode? stepNode) && stepNode is YamlSequenceNode sequence
            ? sequence.Children.OfType<YamlMappingNode>().Select((step, index) => new WorkflowStep
            {
                Name = Scalar(step, "name") ?? $"#{index + 1}",
                Id = Scalar(step, "id"),
                Condition = Scalar(step, "if"),
                Run = Scalar(step, "run") ?? string.Empty,
                ContinueOnError = IsTrue(Scalar(step, "continue-on-error")),
            }).ToArray()
            : [];
        return new WorkflowJob
        {
            Name = key,
            DisplayName = Scalar(job, "name"),
            Condition = Scalar(job, "if"),
            ContinueOnError = IsTrue(Scalar(job, "continue-on-error")),
            Needs = ReadNeeds(job),
            Steps = steps,
        };
    }

    private static string[] ReadNeeds(YamlMappingNode job)
    {
        job.Children.TryGetValue(new YamlScalarNode("needs"), out YamlNode? needs);
        return needs switch
        {
            YamlScalarNode single => [single.Value!],
            YamlSequenceNode list => list.Children.OfType<YamlScalarNode>().Select(item => item.Value!).ToArray(),
            _ => [],
        };
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value) && value is YamlScalarNode scalar ? scalar.Value : null;

    private static bool IsTrue(string? value) => value is not null && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One job of a workflow; <see cref="Name"/> is the job key and <see cref="DisplayName"/> the check name.</summary>
internal sealed record WorkflowJob
{
    public required string Name { get; init; }

    public string? DisplayName { get; init; }

    public string? Condition { get; init; }

    public bool ContinueOnError { get; init; }

    public required IReadOnlyList<string> Needs { get; init; }

    public required IReadOnlyList<WorkflowStep> Steps { get; init; }
}

internal sealed record WorkflowStep
{
    public required string Name { get; init; }

    public string? Id { get; init; }

    public string? Condition { get; init; }

    public required string Run { get; init; }

    public bool ContinueOnError { get; init; }

    public IReadOnlyList<DotnetCommand> Commands => DotnetCommand.Extract(Run);
}

/// <summary>One <c>dotnet</c> invocation extracted from a step's shell script.</summary>
internal sealed partial record DotnetCommand(string Verb, string Text, IReadOnlyList<string> Tokens)
{
    private static readonly string[] CompilingVerbs = ["build", "test", "run", "publish", "pack"];

    /// <summary>True when the invocation compiles code (and therefore runs analyzers unless disabled).</summary>
    public bool Compiles => CompilingVerbs.Contains(Verb, StringComparer.Ordinal)
        && (Verb is "build" or "publish" or "pack" || !Tokens.Contains("--no-build", StringComparer.Ordinal));

    /// <summary>The <c>--treenode-filter</c> value without its shell quotes, or null when the command has none.</summary>
    public string? TreenodeFilter => Option("--treenode-filter");

    /// <summary>The argument after <paramref name="name"/> without its shell quotes, or null when it is absent.</summary>
    public string? Option(string name)
    {
        int index = Tokens.ToList().IndexOf(name);
        return index >= 0 && index + 1 < Tokens.Count ? Tokens[index + 1].Trim('"', '\'') : null;
    }

    public IReadOnlyDictionary<string, string> EffectiveProperties(IReadOnlyDictionary<string, string> defaults)
    {
        var properties = new Dictionary<string, string>(defaults, StringComparer.OrdinalIgnoreCase);
        foreach (string token in Tokens)
        {
            Match match = PropertyPattern().Match(token);
            if (match.Success)
            {
                properties[match.Groups["name"].Value] = match.Groups["value"].Value.Trim('"', '\'');
            }
        }

        return properties;
    }

    public static IReadOnlyList<DotnetCommand> Extract(string script)
    {
        string joined = script.ReplaceLineEndings("\n").Replace("\\\n", " ", StringComparison.Ordinal);
        var commands = new List<DotnetCommand>();
        foreach (string line in joined.Split('\n'))
        {
            foreach (Match match in InvocationPattern().Matches(line))
            {
                string text = SegmentEnd().Split(line[match.Index..], 2)[0].Trim();
                string[] tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                commands.Add(new DotnetCommand(match.Groups["verb"].Value, text, tokens));
            }
        }

        return commands;
    }

    [GeneratedRegex(@"(?<![\w./-])dotnet\s+(?<verb>[a-z][a-z-]*)\b")]
    private static partial Regex InvocationPattern();

    [GeneratedRegex(@"\s(?:\||&&|;|2>&1|>)\s?")]
    private static partial Regex SegmentEnd();

    [GeneratedRegex(@"^(?:-p:|/p:|--property:|-property:)(?<name>[A-Za-z_][A-Za-z0-9_.-]*)=(?<value>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex PropertyPattern();
}
