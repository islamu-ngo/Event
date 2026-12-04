namespace Event.Architecture.Tests;

using Explore.AssuranceAudit.Governance;

/// <summary>
/// Proves generated governance artifacts match their machine sources byte for byte (<c>INV-GOV-006</c>). The same
/// <see cref="GovernanceViews.RenderAll"/> path that <c>eng/tools/render-governance.cs</c> writes with is rendered here
/// in memory, so a hand edit or a forgotten regeneration fails the required build.
/// </summary>
[Category("Governance")]
public sealed class GovernanceViewsTests
{
    private const string Registry = """
        {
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

    private const string ExpectedInvariantView = """
        ---
        doc_type: invariant
        owner: maintainers
        source_of_truth: .agents/contract/invariants.json
        generated: true
        ---

        <!-- GENERATED FILE. Do not edit. Source: .agents/contract/invariants.json. Regenerate: dotnet run eng/tools/render-governance.cs -->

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
    public async Task CommittedViewsMatchTheirSources()
    {
        IReadOnlyList<GovernanceFinding> stale = GovernanceViews.FindStale(new GovernanceRepository(ContextSystemHelpers.RepoRoot));
        foreach (GovernanceFinding finding in stale)
        {
            Console.Error.WriteLine(finding);
        }

        await Assert.That(stale).IsEmpty();
    }

    [Test]
    public async Task InvariantViewRendersGoldenBytes()
    {
        var (invariants, findings) = InvariantRegistry.Parse(Registry);
        await Assert.That(findings).IsEmpty();
        await Assert.That(InvariantRenderer.Render(invariants)).IsEqualTo(ExpectedInvariantView.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task HandEditedOrMissingViewIsReportedStale()
    {
        using var repository = new GovernanceTestRepository();
        repository.Write(InvariantRegistry.DefaultPath, Registry)
            .Write(DebtRenderer.TemporariesPath, """{ "kinds": ["adapter"], "temporaries": [] }""");
        foreach (string invariant in Census.Invariants)
        {
            repository.Write(Allowlist.PathFor(invariant), new Allowlist(invariant, 1, []).Serialize());
        }

        foreach ((string path, string content) in GovernanceViews.RenderAll(repository.Repository))
        {
            repository.Write(path, content);
        }

        await Assert.That(GovernanceViews.FindStale(repository.Repository)).IsEmpty();

        repository.Write(InvariantRenderer.OutputPath, repository.Read(InvariantRenderer.OutputPath) + "\nA hand-written rule.\n");
        File.Delete(Path.Combine(repository.Root, DriftTrendRenderer.OutputPath));

        await Assert.That(GovernanceViews.FindStale(repository.Repository).Select(finding => finding.Subject))
            .IsEquivalentTo([InvariantRenderer.OutputPath, DriftTrendRenderer.OutputPath]);
    }
}
