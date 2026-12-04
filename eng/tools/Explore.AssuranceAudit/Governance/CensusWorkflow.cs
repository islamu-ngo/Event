using System.Globalization;
using System.Text.Json;

namespace Explore.AssuranceAudit.Governance;

/// <summary>Per-invariant totals recorded in the census baseline and in dated history snapshots.</summary>
public sealed record CensusTotal(string Invariant, int Files, int Occurrences);

public sealed record CensusSnapshot(int SchemaVersion, string? Date, IReadOnlyList<CensusTotal> Families)
{
    public static CensusSnapshot From(IReadOnlyList<CensusEntry> entries, string? date) =>
        new(1, date, Census.Invariants.Select(invariant =>
        {
            CensusEntry[] family = entries.Where(entry => entry.Invariant == invariant).ToArray();
            return new CensusTotal(invariant, family.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).Count(), family.Sum(entry => entry.Count));
        }).ToArray());

    public string Serialize() => JsonSerializer.Serialize(this, Allowlist.JsonOptions) + "\n";
}

/// <summary>Outcome of a census operation: failures, informational lines, and files to write (update only).</summary>
public sealed record CensusOutcome(
    IReadOnlyList<GovernanceFinding> Failures,
    IReadOnlyList<string> Messages,
    IReadOnlyList<(string Path, string Content)> Writes);

/// <summary>
/// The shrink-only debt ratchet. <see cref="Check"/> compares the working-tree census with the allowlists as they were
/// at the merge base; <see cref="Update"/> only shrinks allowlists (or bootstraps one that does not exist yet) and
/// records the baseline and a dated history snapshot. Neither method touches the console or the file system's
/// write side; callers apply <see cref="CensusOutcome.Writes"/>.
/// </summary>
public static class CensusWorkflow
{
    public const string BaselinePath = "eng/enforcement/census-baseline.json";
    public const string HistoryDirectory = "eng/enforcement/census/history";
    public const string DefaultBase = "origin/develop";
    public const string DefaultExpiry = "2027-03-31";

    public static string ToJson(IReadOnlyList<CensusEntry> census) =>
        JsonSerializer.Serialize(new { schema_version = 1, entries = census }, Allowlist.JsonOptions) + "\n";

    public static CensusOutcome Check(
        GovernanceRepository repository, IReadOnlyList<CensusEntry> census, IRevisionReader revisions, string baselinePath, string baseRevision, DateOnly today)
    {
        var failures = new List<GovernanceFinding>();
        var messages = new List<string>();
        string mergeBase;
        try
        {
            mergeBase = revisions.MergeBase(baseRevision);
        }
        catch (InvalidOperationException exception)
        {
            return new CensusOutcome([new GovernanceFinding("merge_base_unavailable", baseRevision, exception.Message)], [], []);
        }

        foreach (string invariant in Census.Invariants)
        {
            string path = Allowlist.PathFor(invariant);
            if (!repository.Exists(path))
            {
                failures.Add(new GovernanceFinding("missing_allowlist", path, "every ratcheted invariant needs an allowlist; run the census update to bootstrap it"));
                continue;
            }

            var (working, workingFindings) = Allowlist.Parse(repository.ReadText(path), path, invariant);
            failures.AddRange(workingFindings);
            Allowlist? atBase = null;
            if (revisions.ReadAt(mergeBase, path) is string baseJson)
            {
                var (parsed, baseFindings) = Allowlist.Parse(baseJson, $"{path}@merge-base", invariant);
                failures.AddRange(baseFindings.Select(finding => finding with { Code = "invalid_merge_base_allowlist" }));
                atBase = parsed;
            }

            if (working is null)
            {
                continue;
            }

            var (ratchetFailures, improvements) = Ratchet.Evaluate(
                invariant, census.Where(entry => entry.Invariant == invariant).ToArray(), working, atBase, today);
            failures.AddRange(ratchetFailures);
            messages.AddRange(improvements);
        }

        if (!repository.Exists(baselinePath))
        {
            failures.Add(new GovernanceFinding("missing_baseline", baselinePath, "run the census update to record the baseline"));
        }
        else if (repository.ReadText(baselinePath) != CensusSnapshot.From(census, null).Serialize())
        {
            failures.Add(new GovernanceFinding("baseline_stale", baselinePath, "baseline totals differ from the census; run the census update in the same change"));
        }

        messages.Add($"census_within_ratchet: {census.Sum(entry => entry.Count)} occurrence(s) across {Census.Invariants.Count} invariant(s)");
        return new CensusOutcome(failures, messages, []);
    }

    /// <param name="owners">Owner per invariant id, used only when bootstrapping a missing allowlist.</param>
    public static CensusOutcome Update(
        GovernanceRepository repository, IReadOnlyList<CensusEntry> census, IReadOnlyDictionary<string, string> owners, string defaultExpiry, DateOnly today)
    {
        var failures = new List<GovernanceFinding>();
        var writes = new List<(string Path, string Content)>();
        foreach (string invariant in Census.Invariants)
        {
            string path = Allowlist.PathFor(invariant);
            CensusEntry[] family = census.Where(entry => entry.Invariant == invariant).ToArray();
            AllowlistEntry[] entries;
            if (!repository.Exists(path))
            {
                string owner = owners.GetValueOrDefault(invariant, "maintainers");
                entries = family.Select(entry => new AllowlistEntry(entry.Path, entry.Fingerprint, entry.Count, "current_issue", owner,
                    "Grandfathered when the census was introduced; remove the occurrence and shrink this entry.", defaultExpiry)).ToArray();
            }
            else
            {
                var (existing, parseFindings) = Allowlist.Parse(repository.ReadText(path), path, invariant);
                failures.AddRange(parseFindings);
                if (existing is null)
                {
                    continue;
                }

                var byKey = existing.Entries.ToDictionary(entry => (entry.Path, entry.Fingerprint));
                foreach (CensusEntry entry in family.Where(entry => !byKey.TryGetValue((entry.Path, entry.Fingerprint), out AllowlistEntry? allowed) || allowed.Count < entry.Count))
                {
                    failures.Add(new GovernanceFinding("update_cannot_grow", $"{invariant}: {entry.Path} [{entry.Fingerprint}]",
                        "the census exceeds the allowlist; fix the occurrence instead (update only shrinks allowlists)"));
                }

                entries = family
                    .Where(entry => byKey.ContainsKey((entry.Path, entry.Fingerprint)))
                    .Select(entry => byKey[(entry.Path, entry.Fingerprint)] with { Count = Math.Min(entry.Count, byKey[(entry.Path, entry.Fingerprint)].Count) })
                    .ToArray();
            }

            writes.Add((path, new Allowlist(invariant, 1, entries).Serialize()));
        }

        if (failures.Count > 0)
        {
            return new CensusOutcome(failures, [], []);
        }

        string date = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        writes.Add((BaselinePath, CensusSnapshot.From(census, null).Serialize()));
        writes.Add(($"{HistoryDirectory}/{date}.json", CensusSnapshot.From(census, date).Serialize()));
        return new CensusOutcome([], [], writes);
    }
}
