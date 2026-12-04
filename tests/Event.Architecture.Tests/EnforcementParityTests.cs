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
/// and every <c>.editorconfig</c> error rule is reachable by an executing analyzer family.
/// </summary>
[Category("Governance")]
public sealed class EnforcementParityTests
{
    /// <summary>Unique tail of the fast-lane solution build; mutations insert MSBuild overrides before it.</summary>
    private const string FastLaneBuildTail = "2>&1 | tee artifacts/build/fast-build.log";

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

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
    public async Task AnalyzerDisablingFlagOnTheRequiredBuildFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string mutated = ReplaceOnce(inputs.RequiredWorkflow, FastLaneBuildTail, "-p:RunAnalyzers=false " + FastLaneBuildTail);

        string[] violations = EnforcementParity.Validate(inputs with { RequiredWorkflow = mutated }, Today);

        await AssertAnyContains(violations, "job 'build-and-test' step 'Build' disables analyzer family 'package'");
        await AssertAnyContains(violations, "is not executed by any declared analyzer gate");
    }

    [Test]
    public async Task GateDeclaredOnlyInAnOptionalWorkflowFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string movedGate = ReplaceOnce(
            inputs.CiGates,
            "\"workflow\": \".github/workflows/_build-test.yml\",\n      \"job\": \"build-and-test\",\n      \"step\": \"Governance Gates\"",
            "\"workflow\": \".github/workflows/agent-context.yml\",\n      \"job\": \"build-and-test\",\n      \"step\": \"Governance Gates\"");
        string removedStep = ReplaceOnce(inputs.RequiredWorkflow, "- name: Governance Gates", "- name: Governance Feedback");

        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { CiGates = movedGate }, Today),
            "gate 'governance-architecture-tests' is declared in '.github/workflows/agent-context.yml'");
        await AssertAnyContains(
            EnforcementParity.Validate(inputs with { RequiredWorkflow = removedStep }, Today),
            "gate 'governance-architecture-tests' has no step 'Governance Gates' in job 'build-and-test'");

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
        string narrowed = ReplaceOnce(
            inputs.RequiredWorkflow,
            "- name: Governance Gates\n        if: ${{ inputs.run-fast-tests }}",
            "- name: Governance Gates\n        if: ${{ inputs.run-fast-tests && inputs.run-architecture-tests }}");
        string tolerated = ReplaceOnce(
            inputs.RequiredWorkflow,
            "- name: Governance Gates\n        if: ${{ inputs.run-fast-tests }}",
            "- name: Governance Gates\n        if: ${{ inputs.run-fast-tests }}\n        continue-on-error: true");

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
            .Because("the integration and provider-matrix jobs carry declared exemptions");

        JsonArray expired = JsonNode.Parse(inputs.Exemptions)!.AsArray();
        expired[0]!["expires_on"] = Today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        JsonArray unused = JsonNode.Parse(inputs.Exemptions)!.AsArray();
        unused.Add(new JsonObject
        {
            ["workflow"] = ".github/workflows/_build-test.yml",
            ["job"] = "build-and-test",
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
            "exemption for job 'build-and-test' step 'Linting Check' is unused");
    }

    [Test]
    public async Task UnreachableEditorconfigErrorRuleFails()
    {
        EnforcementInputs inputs = EnforcementInputs.LoadCommitted();
        string orphan = inputs.EditorConfig + "\ndotnet_diagnostic.XX9999.severity = error\n";
        string sdkOff = ReplaceOnce(inputs.RequiredWorkflow, FastLaneBuildTail, "-p:EnableNETAnalyzers=false " + FastLaneBuildTail);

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

    private static WorkflowJob ParseJob(string name, YamlMappingNode job)
    {
        var steps = job.Children.TryGetValue(new YamlScalarNode("steps"), out YamlNode? stepNode) && stepNode is YamlSequenceNode sequence
            ? sequence.Children.OfType<YamlMappingNode>().Select((step, index) => new WorkflowStep(
                Scalar(step, "name") ?? $"#{index + 1}",
                Scalar(step, "if"),
                Scalar(step, "run") ?? string.Empty,
                IsTrue(Scalar(step, "continue-on-error")))).ToArray()
            : [];
        return new WorkflowJob(name, Scalar(job, "if"), IsTrue(Scalar(job, "continue-on-error")), steps);
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value) && value is YamlScalarNode scalar ? scalar.Value : null;

    private static bool IsTrue(string? value) => value is not null && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
}

internal sealed record WorkflowJob(string Name, string? Condition, bool ContinueOnError, IReadOnlyList<WorkflowStep> Steps);

internal sealed record WorkflowStep(string Name, string? Condition, string Run, bool ContinueOnError)
{
    public IReadOnlyList<DotnetCommand> Commands { get; } = DotnetCommand.Extract(Run);
}

/// <summary>One <c>dotnet</c> invocation extracted from a step's shell script.</summary>
internal sealed partial record DotnetCommand(string Verb, string Text, IReadOnlyList<string> Tokens)
{
    private static readonly string[] CompilingVerbs = ["build", "test", "run", "publish", "pack"];

    /// <summary>True when the invocation compiles code (and therefore runs analyzers unless disabled).</summary>
    public bool Compiles => CompilingVerbs.Contains(Verb, StringComparer.Ordinal)
        && (Verb is "build" or "publish" or "pack" || !Tokens.Contains("--no-build", StringComparer.Ordinal));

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
