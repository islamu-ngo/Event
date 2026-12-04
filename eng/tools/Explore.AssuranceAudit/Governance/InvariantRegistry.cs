using System.Text.Json;
using System.Text.RegularExpressions;

namespace Explore.AssuranceAudit.Governance;

/// <summary>A gate reference; which properties are set depends on <see cref="Kind"/>.</summary>
public sealed record InvariantGate(string Kind, string? Ref, string? GateId, string? Diagnostic, string? Project)
{
    public string Describe() => Kind switch
    {
        "architecture_test" => $"architecture test `{Ref}`",
        "ci_step" or "lint" => $"required CI gate `{GateId}`",
        "analyzer" => $"analyzer `{Diagnostic}`",
        "external_test" => $"test `{Ref}` in `{Project}` (CI gate `{GateId}`)",
        _ => Kind,
    };
}

public sealed record InvariantTarget(string By, string Description);

public sealed record Invariant(
    string Id,
    string Title,
    string Statement,
    string Polarity,
    string SurfaceClass,
    string Area,
    string Owner,
    string Status,
    InvariantGate? Gate,
    string? Allowlist,
    InvariantTarget? Target,
    string? Deferral,
    string? Exemplar,
    IReadOnlyList<string> Sources);

/// <summary>
/// Loads and validates <c>.agents/contract/invariants.json</c>. Structural rules mirror
/// <c>schemas/invariants.schema.json</c>; cross-file rules prove every gate resolves to a required-workflow gate,
/// every allowlist and exemplar exists, and ids stay unique and ordinally sorted.
/// </summary>
public static partial class InvariantRegistry
{
    public const string DefaultPath = ".agents/contract/invariants.json";
    public const string CiGatesPath = "eng/enforcement/ci-gates.json";
    public const string PolicyPath = "eng/enforcement/policy.json";

    public static readonly IReadOnlySet<string> Statuses = new HashSet<string>(StringComparer.Ordinal) { "enforced", "ratcheted", "planned", "exception" };
    public static readonly IReadOnlySet<string> SurfaceClasses = new HashSet<string>(StringComparer.Ordinal) { "wire", "seam", "build", "local", "docs" };
    public static readonly IReadOnlySet<string> Polarities = new HashSet<string>(StringComparer.Ordinal) { "must", "must_not" };
    public static readonly IReadOnlySet<string> GateKinds = new HashSet<string>(StringComparer.Ordinal) { "architecture_test", "ci_step", "lint", "analyzer", "external_test" };

    private static readonly string[] RequiredFields = ["id", "title", "statement", "polarity", "surface_class", "area", "owner", "status"];

    /// <summary>Parses the registry and reports structural findings; never throws on malformed JSON.</summary>
    public static (IReadOnlyList<Invariant> Invariants, IReadOnlyList<GovernanceFinding> Findings) Parse(string json, string subject = DefaultPath)
    {
        var findings = new List<GovernanceFinding>();
        var invariants = new List<Invariant>();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
        }
        catch (JsonException exception)
        {
            return ([], [new GovernanceFinding("invalid_registry_json", subject, exception.Message)]);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("invariants", out JsonElement entries)
                || entries.ValueKind != JsonValueKind.Array)
            {
                return ([], [new GovernanceFinding("invalid_registry_shape", subject, "expected an object with an 'invariants' array")]);
            }

            if (!root.TryGetProperty("schema_version", out JsonElement version) || version.ValueKind != JsonValueKind.Number || version.GetInt32() != 1)
            {
                findings.Add(new GovernanceFinding("invalid_registry_shape", subject, "schema_version must be 1"));
            }

            foreach (JsonElement entry in entries.EnumerateArray())
            {
                invariants.Add(ParseEntry(entry, findings));
            }
        }

        ValidateStructure(invariants, findings);
        return (invariants, findings);
    }

    /// <summary>Validates cross-file references against the repository the context points at.</summary>
    public static IReadOnlyList<GovernanceFinding> ValidateReferences(IReadOnlyList<Invariant> invariants, GovernanceRepository context)
    {
        var findings = new List<GovernanceFinding>();
        Dictionary<string, (string Workflow, bool Required)> gates = ReadCiGates(context, findings);
        string requiredWorkflow = ReadRequiredWorkflow(context, findings);

        foreach (Invariant invariant in invariants)
        {
            if (invariant.Gate is { Kind: "ci_step" or "lint" or "external_test", GateId: string gateId })
            {
                if (!gates.TryGetValue(gateId, out var gate))
                {
                    findings.Add(new GovernanceFinding("unknown_ci_gate", invariant.Id, $"gate '{gateId}' is not declared in {CiGatesPath}"));
                }
                else if (!gate.Required || !string.Equals(gate.Workflow, requiredWorkflow, StringComparison.Ordinal))
                {
                    findings.Add(new GovernanceFinding("gate_outside_required_workflow", invariant.Id, $"gate '{gateId}' must be required: true and run in {requiredWorkflow}"));
                }
            }

            if (invariant.Gate is { Kind: "external_test", Project: string project } && !context.Exists(project))
            {
                findings.Add(new GovernanceFinding("unknown_test_project", invariant.Id, $"project '{project}' does not exist"));
            }

            if (invariant.Allowlist is string allowlist && !context.Exists(allowlist))
            {
                findings.Add(new GovernanceFinding("missing_allowlist", invariant.Id, $"allowlist '{allowlist}' does not exist"));
            }

            if (invariant.Exemplar is string exemplar && !context.Exists(exemplar))
            {
                findings.Add(new GovernanceFinding("missing_exemplar", invariant.Id, $"exemplar '{exemplar}' does not exist"));
            }
        }

        return findings;
    }

    private static Invariant ParseEntry(JsonElement entry, List<GovernanceFinding> findings)
    {
        string String(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!.Trim()
                : string.Empty;

        string? Optional(JsonElement element, string name) => String(element, name) is { Length: > 0 } value ? value : null;

        string id = String(entry, "id");
        string subject = id.Length > 0 ? id : "<missing id>";
        foreach (string field in RequiredFields.Where(field => String(entry, field).Length == 0))
        {
            findings.Add(new GovernanceFinding("missing_field", subject, $"'{field}' is required"));
        }

        InvariantGate? gate = null;
        if (entry.TryGetProperty("gate", out JsonElement gateElement) && gateElement.ValueKind == JsonValueKind.Object)
        {
            gate = new InvariantGate(String(gateElement, "kind"), Optional(gateElement, "ref"), Optional(gateElement, "gate_id"),
                Optional(gateElement, "diagnostic"), Optional(gateElement, "project"));
        }

        InvariantTarget? target = null;
        if (entry.TryGetProperty("target", out JsonElement targetElement) && targetElement.ValueKind == JsonValueKind.Object)
        {
            target = new InvariantTarget(String(targetElement, "by"), String(targetElement, "description"));
        }

        string[] sources = entry.TryGetProperty("sources", out JsonElement sourceElement) && sourceElement.ValueKind == JsonValueKind.Array
            ? sourceElement.EnumerateArray().Where(source => source.ValueKind == JsonValueKind.String).Select(source => source.GetString()!).ToArray()
            : [];

        return new Invariant(id, String(entry, "title"), String(entry, "statement"), String(entry, "polarity"),
            String(entry, "surface_class"), String(entry, "area"), String(entry, "owner"), String(entry, "status"),
            gate, Optional(entry, "allowlist"), target, Optional(entry, "deferral"), Optional(entry, "exemplar"), sources);
    }

    private static void ValidateStructure(List<Invariant> invariants, List<GovernanceFinding> findings)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? previous = null;
        foreach (Invariant invariant in invariants)
        {
            string id = invariant.Id.Length > 0 ? invariant.Id : "<missing id>";
            if (invariant.Id.Length > 0 && !IdPattern().IsMatch(invariant.Id))
            {
                findings.Add(new GovernanceFinding("invalid_id", id, "ids match ^INV-[A-Z]+-[0-9]{3}$"));
            }

            if (invariant.Id.Length > 0 && !seen.Add(invariant.Id))
            {
                findings.Add(new GovernanceFinding("duplicate_id", id, "id is declared more than once"));
            }

            if (previous is not null && string.CompareOrdinal(previous, invariant.Id) > 0)
            {
                findings.Add(new GovernanceFinding("unsorted_registry", id, $"entries must be in ordinal id order; '{id}' follows '{previous}'"));
            }

            previous = invariant.Id;
            CheckEnum(id, "status", invariant.Status, Statuses, findings);
            CheckEnum(id, "surface_class", invariant.SurfaceClass, SurfaceClasses, findings);
            CheckEnum(id, "polarity", invariant.Polarity, Polarities, findings);
            if (invariant.Owner.Length > 0 && !OwnerPattern().IsMatch(invariant.Owner))
            {
                findings.Add(new GovernanceFinding("invalid_owner", id, "owner is a lowercase team slug"));
            }

            if (invariant.Sources.Count == 0 || invariant.Sources.Any(source => !SourcePattern().IsMatch(source)))
            {
                findings.Add(new GovernanceFinding("invalid_sources", id, "sources lists AGENTS#N, QR#N or NEW"));
            }

            ValidateStatusContract(id, invariant, findings);
            ValidateGateShape(id, invariant.Gate, findings);
        }
    }

    private static void ValidateStatusContract(string id, Invariant invariant, List<GovernanceFinding> findings)
    {
        switch (invariant.Status)
        {
            case "enforced" when invariant.Gate is null:
                findings.Add(new GovernanceFinding("enforced_without_gate", id, "an enforced invariant names the gate that fails when it is broken"));
                break;
            case "ratcheted" when invariant.Gate is null || invariant.Allowlist is null:
                findings.Add(new GovernanceFinding("ratcheted_without_allowlist", id, "a ratcheted invariant names its gate and allowlist"));
                break;
            case "planned" or "exception" when invariant.Target is null || invariant.Target.By.Length == 0 || invariant.Target.Description.Length == 0:
                findings.Add(new GovernanceFinding("planned_without_target", id, "a planned invariant names who delivers its gate (target.by) and how (target.description)"));
                break;
            case "exception" when invariant.Deferral is null:
                findings.Add(new GovernanceFinding("exception_without_deferral", id, "an exception records its deferral rationale"));
                break;
        }

        if (invariant.Target is { By: string by } && by.Length > 0 && !TargetPattern().IsMatch(by))
        {
            findings.Add(new GovernanceFinding("invalid_target", id, "target.by is programme:<slug>, phase:<n> or backlog:<slug>"));
        }

        if (invariant.Allowlist is string allowlist && allowlist != $"eng/enforcement/allowlists/{invariant.Id}.json")
        {
            findings.Add(new GovernanceFinding("invalid_allowlist_path", id, $"allowlist must be eng/enforcement/allowlists/{invariant.Id}.json"));
        }
    }

    private static void ValidateGateShape(string id, InvariantGate? gate, List<GovernanceFinding> findings)
    {
        if (gate is null)
        {
            return;
        }

        bool valid = gate.Kind switch
        {
            "architecture_test" => gate.Ref is not null && TestRefPattern().IsMatch(gate.Ref),
            "ci_step" or "lint" => gate.GateId is not null,
            "analyzer" => gate.Diagnostic is not null,
            "external_test" => gate.Project is not null && gate.GateId is not null && gate.Ref is not null && TestRefPattern().IsMatch(gate.Ref),
            _ => false,
        };
        if (!valid)
        {
            findings.Add(new GovernanceFinding("invalid_gate", id, $"gate kind '{gate.Kind}' is unknown or missing its required reference"));
        }
    }

    private static void CheckEnum(string id, string field, string value, IReadOnlySet<string> allowed, List<GovernanceFinding> findings)
    {
        if (value.Length > 0 && !allowed.Contains(value))
        {
            findings.Add(new GovernanceFinding($"unknown_{field}", id, $"'{value}' is not one of {string.Join(", ", allowed.Order(StringComparer.Ordinal))}"));
        }
    }

    private static Dictionary<string, (string Workflow, bool Required)> ReadCiGates(GovernanceRepository context, List<GovernanceFinding> findings)
    {
        var gates = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
        if (!context.Exists(CiGatesPath))
        {
            findings.Add(new GovernanceFinding("missing_ci_gates", CiGatesPath, "gate inventory does not exist"));
            return gates;
        }

        using JsonDocument document = JsonDocument.Parse(context.ReadText(CiGatesPath));
        foreach (JsonElement gate in document.RootElement.GetProperty("gates").EnumerateArray())
        {
            gates[gate.GetProperty("id").GetString()!] = (
                gate.GetProperty("workflow").GetString()!,
                gate.TryGetProperty("required", out JsonElement required) && required.ValueKind == JsonValueKind.True);
        }

        return gates;
    }

    private static string ReadRequiredWorkflow(GovernanceRepository context, List<GovernanceFinding> findings)
    {
        if (!context.Exists(PolicyPath))
        {
            findings.Add(new GovernanceFinding("missing_policy", PolicyPath, "enforcement policy does not exist"));
            return string.Empty;
        }

        using JsonDocument document = JsonDocument.Parse(context.ReadText(PolicyPath));
        return document.RootElement.GetProperty("required_workflow").GetString()!;
    }

    [GeneratedRegex("^INV-[A-Z]+-[0-9]{3}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[a-z][a-z-]+$")]
    private static partial Regex OwnerPattern();

    [GeneratedRegex("^(AGENTS|QR|NEW)(#[0-9]+)?$")]
    private static partial Regex SourcePattern();

    [GeneratedRegex("^(programme:[a-z0-9-]+|phase:[0-9]+|backlog:[a-z0-9-]+)$")]
    private static partial Regex TargetPattern();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*/[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex TestRefPattern();
}
