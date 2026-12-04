namespace Event.Architecture.Tests;

using Explore.AssuranceAudit.Governance;

/// <summary>
/// Proves the shrink-only debt ratchet (<c>INV-GOV-005</c>): new and increased violations fail, fixed occurrences must
/// leave the ledger, decreases pass, reintroduction counts as new, an allowance raised in the same change exempts
/// nothing, expired entries fail, and the census is stable under unrelated edits.
/// </summary>
[Category("Governance")]
public sealed class CensusRatchetTests
{
    private const string Invariant = "INV-FAILURE-001";
    private const string ControllerPath = "src/Explore.API/Controllers/EventsController.cs";
    private const string Fingerprint = "failurecode-reference";
    private static readonly DateOnly Today = new(2026, 12, 4);

    private const string ViolatingController = """
        namespace Explore.API.Controllers;

        public sealed class EventsController
        {
            public int Map(Result result) => result.Code switch
            {
                FailureCode.NotFound => 404,
                FailureCode.Conflict => 409,
                _ => 500,
            };
        }
        """;

    [Test]
    public async Task NewViolationFailsAndFixingItPassesWithoutTouchingTheAllowlist()
    {
        await Assert.That(Codes(Evaluate(census: 1, working: 0, mergeBase: 0).Failures)).IsEquivalentTo(["new_violation"]);
        await Assert.That(Evaluate(census: 0, working: 0, mergeBase: 0).Failures).IsEmpty();
    }

    [Test]
    public async Task IncreasedCountFails() =>
        await Assert.That(Codes(Evaluate(census: 3, working: 2, mergeBase: 2).Failures)).Contains("violation_increased");

    [Test]
    public async Task FixedOccurrenceLeftInTheLedgerFailsAsStale() =>
        await Assert.That(Codes(Evaluate(census: 1, working: 2, mergeBase: 2).Failures)).IsEquivalentTo(["stale_entry"]);

    [Test]
    public async Task DecreaseWithTheEntryUpdatedPassesAndIsReported()
    {
        var (failures, improvements) = Evaluate(census: 1, working: 1, mergeBase: 2);
        await Assert.That(failures).IsEmpty();
        await Assert.That(improvements.Single()).Contains("2 -> 1");
    }

    [Test]
    public async Task ReintroductionAfterRemovalFailsAsNew() =>
        // The entry was deleted when the occurrence was fixed, so the merge base allows nothing.
        await Assert.That(Codes(Evaluate(census: 2, working: 0, mergeBase: 0).Failures)).Contains("new_violation");

    [Test]
    public async Task SameChangeAllowlistRaiseCannotExemptANewViolation()
    {
        await Assert.That(Codes(Evaluate(census: 3, working: 3, mergeBase: 2).Failures)).IsEquivalentTo(["violation_increased", "allowlist_raised"]);
        await Assert.That(Codes(Evaluate(census: 1, working: 1, mergeBase: 0).Failures)).IsEquivalentTo(["new_violation", "allowlist_raised"]);
    }

    [Test]
    public async Task ExpiredEntryFailsEvenWhenNothingChanged()
    {
        var (failures, _) = Ratchet.Evaluate(Invariant, [Entry(2)], Ledger(2, "2026-12-03"), Ledger(2, "2026-12-03"), Today);
        await Assert.That(Codes(failures)).IsEquivalentTo(["entry_expired"]);
    }

    [Test]
    public async Task CensusIsStableUnderUnrelatedLineShiftsAndSkipsGeneratedCode()
    {
        IReadOnlyList<CensusEntry> original = Census.Measure([(ControllerPath, ViolatingController)]);
        string shifted = "// A comment added above the type.\n\n\n"
            + ViolatingController.Replace("public sealed class", "/// <summary>Docs.</summary>\npublic sealed class", StringComparison.Ordinal);

        await Assert.That(original).IsEquivalentTo([new CensusEntry(Invariant, ControllerPath, Fingerprint, 2)]);
        await Assert.That(Census.Measure([(ControllerPath, shifted)])).IsEquivalentTo(original);
        await Assert.That(Census.Measure([("src/Explore.API/Migrations/20260101_Init.cs", ViolatingController)])).IsEmpty();
        await Assert.That(Census.Measure([("src/Explore.API/Controllers/Events.g.cs", ViolatingController)])).IsEmpty();
    }

    [Test]
    public async Task CensusCountsEveryMeasuredShape()
    {
        const string source = """
            [Route("api/[controller]")]
            [EnableRateLimiting("write")]
            public sealed class MixedController
            {
                public Task<ActionResult<BaseCommandResponse<Guid>>> Create() => throw null!;
                public ActionResult<bool> Delete() => Toggle(true, false, enabled: true);
            }

            public sealed record WideRecord(int A, int B, int C, int D, int E);
            public sealed record FlagRecord(bool A, bool B, bool C);
            public sealed class EventQuerySpecification { public int Page { get; set; } public int Size { get; init; } }
            """;

        string[] shapes = Census.Measure([("src/Explore.API/Controllers/MixedController.cs", source)])
            .Select(entry => $"{entry.Invariant}:{entry.Fingerprint}:{entry.Count}").ToArray();

        await Assert.That(shapes).IsEquivalentTo([
            "INV-LIMIT-001:literal-policy:1",
            "INV-QUERY-001:mutable-specification-member:1",
            "INV-READ-001:multi-boolean-call:1",
            "INV-READ-002:positional-record-arity:2",
            "INV-ROUTE-001:route-controller-token:1",
            "INV-WIRE-001:bool-return:1",
            "INV-WIRE-001:envelope-return:1",
        ]);
    }

    [Test]
    public async Task CheckEnforcesTheMergeBaseAllowlistAndFailsClosed()
    {
        using GovernanceTestRepository repository = Seed(allowed: 2);
        repository.MergeBaseFiles = new Dictionary<string, string> { [Allowlist.PathFor(Invariant)] = Ledger(2, "2027-03-31").Serialize() };
        await Assert.That(repository.Census(Today, "check", CensusWorkflow.BaselinePath)).IsEqualTo(CensusCli.Clean);

        repository.MergeBaseFiles = new Dictionary<string, string> { [Allowlist.PathFor(Invariant)] = Ledger(1, "2027-03-31").Serialize() };
        await Assert.That(repository.Census(Today, "check", CensusWorkflow.BaselinePath)).IsEqualTo(CensusCli.Findings);
        await Assert.That(repository.LastError).Contains("allowlist_raised: INV-FAILURE-001");

        repository.MergeBaseFiles = null;
        await Assert.That(repository.Census(Today, "check", CensusWorkflow.BaselinePath)).IsEqualTo(CensusCli.Findings);
        await Assert.That(repository.LastError).Contains("merge_base_unavailable");

        repository.MergeBaseFiles = [];
        repository.Write(Allowlist.PathFor(Invariant), "{ \"invariant\": \"INV-FAILURE-001\", \"schema_version\": 1, \"entries\": [ { \"path\": \"x\" } ] }");
        await Assert.That(repository.Census(Today, "check", CensusWorkflow.BaselinePath)).IsEqualTo(CensusCli.Findings);
        await Assert.That(repository.LastError).Contains("kind must be current_issue or approved_exception");

        await Assert.That(repository.Census(Today, "check")).IsEqualTo(CensusCli.InputError);
    }

    [Test]
    public async Task UpdateShrinksButNeverGrowsTheLedger()
    {
        using GovernanceTestRepository repository = Seed(allowed: 3);
        await Assert.That(repository.Census(Today, "update")).IsEqualTo(CensusCli.Clean);
        await Assert.That(repository.Read(Allowlist.PathFor(Invariant))).IsEqualTo(Ledger(2, "2027-03-31").Serialize());
        await Assert.That(repository.Exists($"{CensusWorkflow.HistoryDirectory}/2026-12-04.json")).IsTrue();

        repository.Write(Allowlist.PathFor(Invariant), Ledger(1, "2027-03-31").Serialize());
        await Assert.That(repository.Census(Today, "update")).IsEqualTo(CensusCli.Findings);
        await Assert.That(repository.LastError).Contains("update_cannot_grow");
    }

    private static GovernanceTestRepository Seed(int allowed)
    {
        GovernanceTestRepository repository = new GovernanceTestRepository()
            .Write(ControllerPath, ViolatingController)
            .Write(InvariantRegistry.DefaultPath, """{ "schema_version": 1, "invariants": [] }""");
        foreach (string invariant in Census.Invariants.Where(invariant => invariant != Invariant))
        {
            repository.Write(Allowlist.PathFor(invariant), new Allowlist(invariant, 1, []).Serialize());
        }

        repository.Write(Allowlist.PathFor(Invariant), Ledger(allowed, "2027-03-31").Serialize());
        repository.Write(CensusWorkflow.BaselinePath, CensusSnapshot.From([Entry(2)], null).Serialize());
        return repository;
    }

    private static (IReadOnlyList<GovernanceFinding> Failures, IReadOnlyList<string> Improvements) Evaluate(int census, int working, int mergeBase) =>
        Ratchet.Evaluate(Invariant, census == 0 ? [] : [Entry(census)], Ledger(working, "2027-03-31"), Ledger(mergeBase, "2027-03-31"), Today);

    private static CensusEntry Entry(int count) => new(Invariant, ControllerPath, Fingerprint, count);

    private static Allowlist Ledger(int count, string expiresOn) =>
        new(Invariant, 1, count == 0
            ? []
            : [new AllowlistEntry(ControllerPath, Fingerprint, count, "current_issue", "platform-api", "Grandfathered.", expiresOn)]);

    private static string[] Codes(IEnumerable<GovernanceFinding> findings) => findings.Select(finding => finding.Code).ToArray();
}
