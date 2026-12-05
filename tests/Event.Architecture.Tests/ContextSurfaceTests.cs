namespace Event.Architecture.Tests;

using Explore.AssuranceAudit.Governance;

/// <summary>
/// Proves the governed agent-context surface is typed, owned, within budget and truthful: no debt phrasing inside rule
/// documents, no normative list item without an invariant id, no unknown ids and no pointer that still names a retired
/// authority (<c>INV-GOV-002</c>; decision record <c>docs/internal/adr/ADR-documentation-types.md</c>).
/// </summary>
[Category("Governance")]
public sealed class ContextSurfaceTests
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
          "documents": [ { "path": "AGENTS.md", "doc_type": "invariant", "owner": "maintainers", "max_lines": 12 } ]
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
    public async Task CommittedSurfaceIsValid()
    {
        IReadOnlyList<GovernanceFinding> findings = ContextValidator.Validate(new GovernanceRepository(ContextSystemHelpers.RepoRoot));
        foreach (GovernanceFinding finding in findings)
        {
            Console.Error.WriteLine(finding);
        }

        await Assert.That(findings).IsEmpty();
    }

    [Test]
    public async Task ValidFixturePasses()
    {
        using GovernanceTestRepository repository = Seed(Constitution);
        await Assert.That(ContextValidator.Validate(repository.Repository)).IsEmpty();
    }

    [Test]
    [Arguments("missing_frontmatter", "# Constitution\n\n1. Never break alpha — `INV-ALPHA-001`.\n")]
    [Arguments("over_budget", Constitution + "line\nline\nline\nline\nline\n")]
    [Arguments("banned_phrase", Constitution + "The API currently uses weak validators.\n")]
    [Arguments("prose_only_rule", Constitution + "2. Never skip the beta check.\n")]
    [Arguments("unknown_invariant", Constitution + "See `INV-GHOST-001`.\n")]
    [Arguments("stale_authority_pointer", Constitution + "The invariant reference is QUICK_REFERENCE.md.\n")]
    [Arguments("doc_type_mismatch", "---\ndoc_type: reference\nowner: maintainers\nlast_verified: 2026-12-04\n---\n\n# Constitution\n")]
    public async Task EachTruthfulnessViolationIsReported(string expectedCode, string constitution)
    {
        using GovernanceTestRepository repository = Seed(constitution);
        await Assert.That(ContextValidator.Validate(repository.Repository).Select(finding => finding.Code)).Contains(expectedCode);
    }

    [Test]
    public async Task GuidanceSectionExemptsOnlyItsOwnListItems()
    {
        string manifest = Manifest.Replace("\"max_lines\": 12 }", "\"max_lines\": 40, \"guidance_sections\": [\"Writing\"] }", StringComparison.Ordinal);
        string constitution = Constitution + """

            ## Writing

            - Decision requests must explain each option.

            ### Detail

            - Summaries do not replace the analysis.

            ## Prohibitions

            2. Never skip the beta check.

            """;
        using GovernanceTestRepository repository = new GovernanceTestRepository()
            .Write(InvariantRegistry.DefaultPath, Registry)
            .Write(ContextValidator.ManifestPath, manifest)
            .Write("AGENTS.md", constitution);

        IReadOnlyList<GovernanceFinding> findings = ContextValidator.Validate(repository.Repository);

        await Assert.That(findings.Select(finding => finding.Code)).IsEquivalentTo(["prose_only_rule"]);
        await Assert.That(findings[0].Subject).IsEqualTo("AGENTS.md:21");
    }

    private static GovernanceTestRepository Seed(string constitution) =>
        new GovernanceTestRepository()
            .Write(InvariantRegistry.DefaultPath, Registry)
            .Write(ContextValidator.ManifestPath, Manifest)
            .Write("AGENTS.md", constitution);
}
