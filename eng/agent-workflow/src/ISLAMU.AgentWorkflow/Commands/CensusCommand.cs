using System.Globalization;
using System.Text.Json;

namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Per-invariant totals recorded in the census baseline and dated history snapshots.</summary>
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

/// <summary>
/// Measures ratcheted debt and enforces the shrink-only ratchet against the allowlists at the merge base.
/// <c>--update</c> only shrinks allowlists (or bootstraps one that does not exist yet); it never grows them.
/// </summary>
public sealed class CensusCommand : IGovernanceCommand
{
    public const string BaselinePath = "eng/enforcement/census-baseline.json";
    public const string HistoryDirectory = "eng/enforcement/census/history";
    private const string DefaultBase = "origin/develop";
    private const string DefaultExpiry = "2027-03-31";

    public string Name => "census";

    public string Usage => "census --json [<path>] | --check <baseline> [--base <revision>] | --update [--expires yyyy-MM-dd] | --history <dir>";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments) => arguments switch
    {
        ["--json"] => Json(context, null),
        ["--json", string path] => Json(context, path),
        ["--check", string baseline] => Check(context, baseline, DefaultBase),
        ["--check", string baseline, "--base", string revision] => Check(context, baseline, revision),
        ["--update"] => Update(context, DefaultExpiry),
        ["--update", "--expires", string expiry] when IsDate(expiry) => Update(context, expiry),
        ["--history", string directory] => History(context, directory, Census.Measure(context.RepositoryRoot)),
        _ => context.UsageError(Usage),
    };

    private static int Json(CommandContext context, string? path)
    {
        string json = JsonSerializer.Serialize(new { schema_version = 1, entries = Census.Measure(context.RepositoryRoot) }, Allowlist.JsonOptions) + "\n";
        if (path is null)
        {
            context.Out.Write(json);
        }
        else
        {
            File.WriteAllText(context.Resolve(path), json, CommandContext.Utf8NoBom);
            context.Out.WriteLine($"census_written: {path}");
        }

        return ExitCodes.Success;
    }

    private static int Check(CommandContext context, string baselinePath, string baseRevision)
    {
        IReadOnlyList<CensusEntry> census = Census.Measure(context.RepositoryRoot);
        var findings = new List<Finding>();

        string mergeBase;
        try
        {
            mergeBase = context.Revisions.MergeBase(baseRevision);
        }
        catch (InvalidOperationException exception)
        {
            return context.Report([new Finding("merge_base_unavailable", baseRevision, exception.Message)], string.Empty);
        }

        foreach (string invariant in Census.Invariants)
        {
            string path = Allowlist.PathFor(invariant);
            if (!context.Exists(path))
            {
                findings.Add(new Finding("missing_allowlist", path, "every ratcheted invariant needs an allowlist; run census --update to bootstrap it"));
                continue;
            }

            var (working, workingFindings) = Allowlist.Parse(context.ReadText(path), path, invariant);
            findings.AddRange(workingFindings);
            Allowlist? atBase = null;
            if (context.Revisions.ReadAt(mergeBase, path) is string baseJson)
            {
                var (parsed, baseFindings) = Allowlist.Parse(baseJson, $"{path}@merge-base", invariant);
                findings.AddRange(baseFindings.Select(finding => finding with { Code = "invalid_merge_base_allowlist" }));
                atBase = parsed;
            }

            if (working is null)
            {
                continue;
            }

            var (failures, improvements) = Ratchet.Evaluate(
                invariant, census.Where(entry => entry.Invariant == invariant).ToArray(), working, atBase, context.Today);
            findings.AddRange(failures);
            foreach (string improvement in improvements)
            {
                context.Out.WriteLine(improvement);
            }
        }

        if (!context.Exists(baselinePath))
        {
            findings.Add(new Finding("missing_baseline", baselinePath, "run census --update to record the baseline"));
        }
        else if (context.ReadText(baselinePath) != CensusSnapshot.From(census, null).Serialize())
        {
            findings.Add(new Finding("baseline_stale", baselinePath, "baseline totals differ from the census; run census --update in the same change"));
        }

        return context.Report(findings, $"census_within_ratchet: {census.Sum(entry => entry.Count)} occurrence(s) across {Census.Invariants.Count} invariant(s)");
    }

    private static int Update(CommandContext context, string defaultExpiry)
    {
        IReadOnlyList<CensusEntry> census = Census.Measure(context.RepositoryRoot);
        var (invariants, registryFindings) = InvariantRegistry.Parse(context.ReadText(InvariantRegistry.DefaultPath));
        if (registryFindings.Count > 0)
        {
            return context.Report(registryFindings, string.Empty);
        }

        var findings = new List<Finding>();
        var updates = new List<(string Path, string Content)>();
        foreach (string invariant in Census.Invariants)
        {
            string path = Allowlist.PathFor(invariant);
            CensusEntry[] family = census.Where(entry => entry.Invariant == invariant).ToArray();
            string owner = invariants.SingleOrDefault(candidate => candidate.Id == invariant)?.Owner ?? "maintainers";
            AllowlistEntry[] entries;
            if (!context.Exists(path))
            {
                entries = family.Select(entry => new AllowlistEntry(entry.Path, entry.Fingerprint, entry.Count, "current_issue", owner,
                    "Grandfathered when the census was introduced; remove the occurrence and shrink this entry.", defaultExpiry)).ToArray();
            }
            else
            {
                var (existing, parseFindings) = Allowlist.Parse(context.ReadText(path), path, invariant);
                findings.AddRange(parseFindings);
                if (existing is null)
                {
                    continue;
                }

                var byKey = existing.Entries.ToDictionary(entry => (entry.Path, entry.Fingerprint));
                foreach (CensusEntry entry in family.Where(entry => !byKey.TryGetValue((entry.Path, entry.Fingerprint), out AllowlistEntry? allowed) || allowed.Count < entry.Count))
                {
                    findings.Add(new Finding("update_cannot_grow", $"{invariant}: {entry.Path} [{entry.Fingerprint}]",
                        "the census exceeds the allowlist; fix the occurrence instead (update only shrinks allowlists)"));
                }

                entries = family
                    .Where(entry => byKey.ContainsKey((entry.Path, entry.Fingerprint)))
                    .Select(entry => byKey[(entry.Path, entry.Fingerprint)] with { Count = Math.Min(entry.Count, byKey[(entry.Path, entry.Fingerprint)].Count) })
                    .ToArray();
            }

            updates.Add((path, new Allowlist(invariant, 1, entries).Serialize()));
        }

        if (findings.Count > 0)
        {
            return context.Report(findings, string.Empty);
        }

        foreach ((string path, string content) in updates)
        {
            Write(context, path, content);
        }

        Write(context, BaselinePath, CensusSnapshot.From(census, null).Serialize());
        return History(context, HistoryDirectory, census);
    }

    private static int History(CommandContext context, string directory, IReadOnlyList<CensusEntry> census)
    {
        string date = context.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Write(context, $"{directory}/{date}.json", CensusSnapshot.From(census, date).Serialize());
        return ExitCodes.Success;
    }

    private static void Write(CommandContext context, string repositoryPath, string content)
    {
        string fullPath = context.Resolve(repositoryPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content, CommandContext.Utf8NoBom);
        context.Out.WriteLine($"written: {repositoryPath}");
    }

    private static bool IsDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
