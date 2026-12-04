using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Explore.AssuranceAudit.Governance;

/// <summary>One grandfathered or approved occurrence group in a ratchet allowlist.</summary>
public sealed record AllowlistEntry(
    string Path,
    string Fingerprint,
    int Count,
    string Kind,
    string Owner,
    string Reason,
    [property: JsonPropertyName("expires_on")] string ExpiresOn);

/// <summary>The shrink-only allowlist of one ratcheted invariant: <c>eng/enforcement/allowlists/&lt;id&gt;.json</c>.</summary>
public sealed record Allowlist(
    string Invariant,
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    IReadOnlyList<AllowlistEntry> Entries)
{
    public const string Directory = "eng/enforcement/allowlists";

    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { "current_issue", "approved_exception" };

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        NewLine = "\n",
        IndentSize = 2,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string PathFor(string invariant) => $"{Directory}/{invariant}.json";

    public int Total => Entries.Sum(entry => entry.Count);

    public string Serialize() => JsonSerializer.Serialize(this, JsonOptions) + "\n";

    /// <summary>Parses and validates an allowlist; structural problems become findings, never exceptions.</summary>
    public static (Allowlist? Allowlist, IReadOnlyList<GovernanceFinding> Findings) Parse(string json, string subject, string expectedInvariant)
    {
        Allowlist? allowlist;
        try
        {
            allowlist = JsonSerializer.Deserialize<Allowlist>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            return (null, [new GovernanceFinding("invalid_allowlist", subject, exception.Message)]);
        }

        if (allowlist?.Entries is null)
        {
            return (null, [new GovernanceFinding("invalid_allowlist", subject, "expected an object with invariant, schema_version and entries")]);
        }

        var findings = new List<GovernanceFinding>();
        if (allowlist.Invariant != expectedInvariant || allowlist.SchemaVersion != 1)
        {
            findings.Add(new GovernanceFinding("invalid_allowlist", subject, $"invariant must be {expectedInvariant} and schema_version 1"));
        }

        var keys = new HashSet<(string, string)>();
        foreach (AllowlistEntry entry in allowlist.Entries)
        {
            string key = $"{entry.Path}#{entry.Fingerprint}";
            if (string.IsNullOrWhiteSpace(entry.Path) || string.IsNullOrWhiteSpace(entry.Fingerprint)
                || string.IsNullOrWhiteSpace(entry.Owner) || string.IsNullOrWhiteSpace(entry.Reason))
            {
                findings.Add(new GovernanceFinding("invalid_allowlist_entry", subject, $"{key}: path, fingerprint, owner and reason are required"));
            }

            if (entry.Kind is null || !Kinds.Contains(entry.Kind))
            {
                findings.Add(new GovernanceFinding("invalid_allowlist_entry", subject, $"{key}: kind must be current_issue or approved_exception"));
            }

            if (entry.Count <= 0)
            {
                findings.Add(new GovernanceFinding("invalid_allowlist_entry", subject, $"{key}: count must be positive; delete fixed entries"));
            }

            if (!DateOnly.TryParseExact(entry.ExpiresOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                findings.Add(new GovernanceFinding("invalid_allowlist_entry", subject, $"{key}: expires_on must be yyyy-MM-dd"));
            }

            if (!keys.Add((entry.Path, entry.Fingerprint)))
            {
                findings.Add(new GovernanceFinding("duplicate_allowlist_entry", subject, key));
            }
        }

        return (allowlist, findings);
    }
}

/// <summary>
/// Shrink-only ratchet. The working-tree census may never exceed the allowlist as of the merge base, so raising an
/// allowance in the same change that adds a violation exempts nothing; a working allowlist may only equal the current
/// census, so fixed occurrences must leave the ledger in the same change; expired entries fail even when unchanged.
/// </summary>
public static class Ratchet
{
    /// <param name="current">Census entries for one invariant.</param>
    /// <param name="working">The allowlist in the working tree.</param>
    /// <param name="mergeBase">The allowlist at the merge base, or null when the file did not exist there (bootstrap).</param>
    public static (IReadOnlyList<GovernanceFinding> Failures, IReadOnlyList<string> Improvements) Evaluate(
        string invariant,
        IReadOnlyList<CensusEntry> current,
        Allowlist working,
        Allowlist? mergeBase,
        DateOnly today)
    {
        var failures = new List<GovernanceFinding>();
        var improvements = new List<string>();
        Dictionary<(string, string), int> census = current.ToDictionary(entry => (entry.Path, entry.Fingerprint), entry => entry.Count);
        Dictionary<(string, string), AllowlistEntry> allowed = working.Entries.ToDictionary(entry => (entry.Path, entry.Fingerprint));
        Dictionary<(string, string), int> baseline = (mergeBase ?? working).Entries.ToDictionary(entry => (entry.Path, entry.Fingerprint), entry => entry.Count);

        foreach (var key in census.Keys.Union(allowed.Keys).Union(baseline.Keys).OrderBy(key => key.Item1, StringComparer.Ordinal).ThenBy(key => key.Item2, StringComparer.Ordinal))
        {
            string subject = $"{invariant}: {key.Item1} [{key.Item2}]";
            int measured = census.GetValueOrDefault(key);
            int allowance = allowed.TryGetValue(key, out AllowlistEntry? entry) ? entry.Count : 0;
            int approvedAtBase = baseline.GetValueOrDefault(key);

            if (measured > approvedAtBase)
            {
                failures.Add(approvedAtBase == 0
                    ? new GovernanceFinding("new_violation", subject, $"{measured} occurrence(s) not allowed at the merge base; fix them (a previously fixed occurrence counts as new)")
                    : new GovernanceFinding("violation_increased", subject, $"census {measured} exceeds the merge-base allowance {approvedAtBase}"));
            }

            if (allowance > approvedAtBase)
            {
                failures.Add(new GovernanceFinding("allowlist_raised", subject,
                    $"allowance {allowance} exceeds the merge-base allowance {approvedAtBase}; a raise in the same change exempts nothing — land an approved_exception as its own reviewed change"));
            }

            if (measured < allowance)
            {
                failures.Add(new GovernanceFinding("stale_entry", subject,
                    $"census is {measured} but the allowlist records {allowance}; run census --update to shrink the ledger"));
            }
            else if (measured > allowance && measured <= approvedAtBase)
            {
                failures.Add(new GovernanceFinding("allowlist_below_census", subject, $"census {measured} exceeds the working allowance {allowance}"));
            }

            if (entry is not null && DateOnly.TryParseExact(entry.ExpiresOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly expires) && expires < today)
            {
                failures.Add(new GovernanceFinding("entry_expired", subject, $"entry ({entry.Kind}, owner {entry.Owner}) expired on {entry.ExpiresOn}; fix the occurrences or record a renewed decision"));
            }

            if (measured < approvedAtBase && measured == allowance)
            {
                improvements.Add($"improved: {subject}: {approvedAtBase} -> {measured}");
            }
        }

        return (failures, improvements);
    }
}
