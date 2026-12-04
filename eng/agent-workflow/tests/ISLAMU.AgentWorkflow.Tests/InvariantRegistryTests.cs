using System.Text.Json.Nodes;
using ISLAMU.AgentWorkflow.Commands;

namespace ISLAMU.AgentWorkflow.Tests;

public sealed class InvariantRegistryTests
{
    private const string RegistryPath = ".agents/contract/invariants.json";

    private const string ValidRegistry = """
        {
          "$schema": "../../schemas/invariants.schema.json",
          "schema_version": 1,
          "invariants": [
            {
              "id": "INV-ALPHA-001",
              "title": "Alpha is enforced",
              "statement": "Alpha never happens | even with pipes.",
              "polarity": "must_not",
              "surface_class": "wire",
              "area": "alpha",
              "owner": "platform-api",
              "status": "enforced",
              "gate": { "kind": "ci_step", "gate_id": "required-gate" },
              "sources": ["NEW"]
            },
            {
              "id": "INV-BETA-001",
              "title": "Beta is planned",
              "statement": "Beta always holds for every tenant.",
              "polarity": "must",
              "surface_class": "local",
              "area": "beta",
              "owner": "maintainers",
              "status": "planned",
              "target": { "by": "programme:api-improvement", "description": "Delivered with the API programme." },
              "sources": ["QR#1"]
            }
          ]
        }
        """;

    private const string ExpectedView = """
        ---
        doc_type: invariant
        owner: maintainers
        source_of_truth: .agents/contract/invariants.json
        generated: true
        ---

        <!-- GENERATED FILE. Do not edit. Source: .agents/contract/invariants.json. Regenerate: dotnet run --project eng/agent-workflow/src/ISLAMU.AgentWorkflow -- render-invariants -->

        # Invariants

        What must never happen in this repository. Each invariant has a stable id that documents, rules, skills,
        plans and commit trailers cite. Status `enforced` means the named gate fails when the invariant is broken;
        `ratcheted` means existing debt is frozen in a shrink-only allowlist; `planned` names who delivers the gate.
        Known deviations live in [DEBT_REGISTER.md](DEBT_REGISTER.md), not here.

        | Status | Count |
        |---|---|
        | `enforced` | 1 |
        | `planned` | 1 |
        | **total** | 2 |

        | ID | Invariant | Surface | Owner | Status | Gate or target |
        |---|---|---|---|---|---|
        | `INV-ALPHA-001` | **Must not.** Alpha never happens \| even with pipes. | wire / alpha | platform-api | `enforced` | required CI gate `required-gate` |
        | `INV-BETA-001` | **Must.** Beta always holds for every tenant. | local / beta | maintainers | `planned` | programme:api-improvement: Delivered with the API programme. |

        """;

    [Test]
    public async Task ValidRegistryPassesAndRendersTheGoldenViewByteForByte()
    {
        using FixtureRepository repository = new FixtureRepository().WithEnforcementBaseline().Write(RegistryPath, ValidRegistry);

        await Assert.That(repository.Run("validate-invariants")).IsEqualTo(ExitCodes.Success);
        await Assert.That(repository.Run("render-invariants")).IsEqualTo(ExitCodes.Success);
        await Assert.That(repository.Read("docs/internal/INVARIANTS.md")).IsEqualTo(ExpectedView.ReplaceLineEndings("\n"));
        await Assert.That(repository.Run("render-invariants", "--check")).IsEqualTo(ExitCodes.Success);
    }

    [Test]
    public async Task HandEditedViewFailsCheckWithoutWritingAnything()
    {
        using FixtureRepository repository = new FixtureRepository().WithEnforcementBaseline().Write(RegistryPath, ValidRegistry);
        await Assert.That(repository.Run("render-invariants")).IsEqualTo(ExitCodes.Success);
        string edited = repository.Read("docs/internal/INVARIANTS.md") + "\nA hand-written rule.\n";
        repository.Write("docs/internal/INVARIANTS.md", edited);

        await Assert.That(repository.Run("render-invariants", "--check")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains("generated_stale: docs/internal/INVARIANTS.md");
        await Assert.That(repository.Read("docs/internal/INVARIANTS.md")).IsEqualTo(edited);
    }

    [Test]
    [Arguments("duplicate_id", "INV-BETA-001", "id", "INV-ALPHA-001")]
    [Arguments("unknown_surface_class", "INV-ALPHA-001", "surface_class", "everywhere")]
    [Arguments("missing_field", "INV-ALPHA-001", "owner", "")]
    [Arguments("unknown_status", "INV-ALPHA-001", "status", "hoped")]
    [Arguments("invalid_id", "INV-ALPHA-001", "id", "RULE-18")]
    public async Task StructuralViolationsExitWithValidationFailure(string expectedCode, string invariantId, string field, string value)
    {
        JsonNode registry = JsonNode.Parse(ValidRegistry)!;
        JsonNode entry = registry["invariants"]!.AsArray().Single(node => node!["id"]!.GetValue<string>() == invariantId)!;
        entry[field] = value;
        using FixtureRepository repository = new FixtureRepository().WithEnforcementBaseline().Write(RegistryPath, registry.ToJsonString());

        await Assert.That(repository.Run("validate-invariants")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains($"{expectedCode}: ");
    }

    [Test]
    public async Task EnforcedWithoutGateAndPlannedWithoutTargetFail()
    {
        JsonNode registry = JsonNode.Parse(ValidRegistry)!;
        registry["invariants"]![0]!.AsObject().Remove("gate");
        registry["invariants"]![1]!.AsObject().Remove("target");
        using FixtureRepository repository = new FixtureRepository().WithEnforcementBaseline().Write(RegistryPath, registry.ToJsonString());

        await Assert.That(repository.Run("validate-invariants")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains("enforced_without_gate: INV-ALPHA-001");
        await Assert.That(repository.LastError).Contains("planned_without_target: INV-BETA-001");
    }

    [Test]
    public async Task GateOutsideTheRequiredWorkflowOrUndeclaredFails()
    {
        JsonNode optional = JsonNode.Parse(ValidRegistry)!;
        optional["invariants"]![0]!["gate"]!["gate_id"] = "optional-gate";
        using FixtureRepository repository = new FixtureRepository().WithEnforcementBaseline().Write(RegistryPath, optional.ToJsonString());
        await Assert.That(repository.Run("validate-invariants")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains("gate_outside_required_workflow: INV-ALPHA-001");

        optional["invariants"]![0]!["gate"]!["gate_id"] = "never-declared";
        repository.Write(RegistryPath, optional.ToJsonString());
        await Assert.That(repository.Run("validate-invariants")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains("unknown_ci_gate: INV-ALPHA-001");
    }

    [Test]
    public async Task UnsortedOrMalformedRegistryFailsAndUnknownCommandIsAUsageError()
    {
        JsonNode registry = JsonNode.Parse(ValidRegistry)!;
        JsonArray entries = registry["invariants"]!.AsArray();
        JsonNode first = entries[0]!;
        entries.RemoveAt(0);
        entries.Add(first);
        using FixtureRepository repository = new FixtureRepository().WithEnforcementBaseline().Write(RegistryPath, registry.ToJsonString());

        await Assert.That(repository.Run("validate-invariants")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains("unsorted_registry: INV-ALPHA-001");

        repository.Write(RegistryPath, "{ \"invariants\": [ ");
        await Assert.That(repository.Run("validate-invariants")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains("invalid_registry_json");

        await Assert.That(repository.Run("render-everything")).IsEqualTo(ExitCodes.Usage);
        await Assert.That(repository.Run("render-invariants", "--force")).IsEqualTo(ExitCodes.Usage);
    }

    [Test]
    public async Task SchemaEnumsMatchTheValidator()
    {
        string schemaPath = Path.Combine(RepositoryRoot(), "schemas", "invariants.schema.json");
        JsonNode schema = JsonNode.Parse(File.ReadAllText(schemaPath))!;
        JsonNode properties = schema["$defs"]!["invariant"]!["properties"]!;

        await Assert.That(Enum(properties["status"]!)).IsEquivalentTo(InvariantRegistry.Statuses);
        await Assert.That(Enum(properties["surface_class"]!)).IsEquivalentTo(InvariantRegistry.SurfaceClasses);
        await Assert.That(Enum(properties["polarity"]!)).IsEquivalentTo(InvariantRegistry.Polarities);

        static string[] Enum(JsonNode node) => node["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray();
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Explore.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
