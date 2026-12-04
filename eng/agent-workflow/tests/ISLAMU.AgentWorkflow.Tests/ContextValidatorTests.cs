using ISLAMU.AgentWorkflow.Commands;

namespace ISLAMU.AgentWorkflow.Tests;

public sealed class ContextValidatorTests
{
    private const string Registry = """
        {
          "schema_version": 1,
          "invariants": [
            {
              "id": "INV-ALPHA-001",
              "title": "Alpha holds",
              "statement": "Alpha always holds for every tenant.",
              "polarity": "must",
              "surface_class": "local",
              "area": "alpha",
              "owner": "maintainers",
              "status": "planned",
              "target": { "by": "backlog:alpha-gate", "description": "Add the alpha gate." },
              "sources": ["NEW"]
            }
          ]
        }
        """;

    private const string Manifest = """
        {
          "schema_version": 1,
          "doc_types": ["invariant", "procedure", "reference", "debt", "decision"],
          "banned_phrases": { "applies_to": ["invariant", "procedure"], "phrases": ["currently uses", "for now"], "home": "docs/internal/DEBT_REGISTER.md" },
          "normative_markers": { "applies_to": ["invariant"], "markers": ["never", "must"] },
          "retired_authorities": [ { "path": "QUICK_REFERENCE.md", "replacement": "docs/internal/INVARIANTS.md", "markers": ["invariant reference"] } ],
          "documents": [
            { "path": "AGENTS.md", "doc_type": "invariant", "owner": "maintainers", "max_lines": 12 },
            { "path": "docs/internal/INVARIANTS.md", "doc_type": "invariant", "owner": "maintainers", "generator": "render-invariants" }
          ]
        }
        """;

    private const string Constitution = """
        ---
        doc_type: invariant
        owner: maintainers
        last_verified: 2026-12-04
        ---

        # Constitution

        1. Never break alpha — `INV-ALPHA-001`.
        """;

    [Test]
    public async Task ValidSurfacePasses()
    {
        using FixtureRepository repository = Seed();
        await Assert.That(repository.Run("validate-context")).IsEqualTo(ExitCodes.Success);
        await Assert.That(repository.LastOut).Contains("context_valid");
    }

    [Test]
    [Arguments("missing_frontmatter", "# Constitution\n\n1. Never break alpha — `INV-ALPHA-001`.\n")]
    [Arguments("over_budget", Constitution + "\n\nline\nline\nline\nline\nline\n")]
    [Arguments("banned_phrase", Constitution + "\nThe API currently uses weak validators.\n")]
    [Arguments("prose_only_rule", Constitution + "\n2. Never skip the beta check.\n")]
    [Arguments("unknown_invariant", Constitution + "\nSee `INV-GHOST-001`.\n")]
    [Arguments("stale_authority_pointer", Constitution + "\nThe invariant reference is QUICK_REFERENCE.md.\n")]
    public async Task EachTruthfulnessViolationExitsWithValidationFailure(string expectedCode, string constitution)
    {
        using FixtureRepository repository = Seed();
        repository.Write("AGENTS.md", constitution);

        await Assert.That(repository.Run("validate-context")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains($"{expectedCode}: ");
    }

    [Test]
    public async Task HandEditedGeneratedViewFails()
    {
        using FixtureRepository repository = Seed();
        repository.Write("docs/internal/INVARIANTS.md", repository.Read("docs/internal/INVARIANTS.md") + "\n| hand-added row |\n");

        await Assert.That(repository.Run("validate-context")).IsEqualTo(ExitCodes.ValidationFailure);
        await Assert.That(repository.LastError).Contains("generated_stale: docs/internal/INVARIANTS.md");
    }

    [Test]
    public async Task ArgumentsAreAUsageError()
    {
        using FixtureRepository repository = Seed();
        await Assert.That(repository.Run("validate-context", "--fix")).IsEqualTo(ExitCodes.Usage);
    }

    private static FixtureRepository Seed()
    {
        var repository = new FixtureRepository()
            .Write(InvariantRegistry.DefaultPath, Registry)
            .Write(ContextValidator.ManifestPath, Manifest)
            .Write("AGENTS.md", Constitution);
        if (repository.Run("render-invariants") != ExitCodes.Success)
        {
            throw new InvalidOperationException(repository.LastError);
        }

        return repository;
    }
}
