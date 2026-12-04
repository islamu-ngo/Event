namespace Explore.Application.Configuration;

public sealed record FeatureFlagDefinition(string Key, string Domain, string Owner, bool Public,
    bool FailureFallback, DateOnly Introduced, DateOnly? RemoveBy, string? Runbook = null,
    string? Alert = null, bool Permanent = false);

public sealed record FeatureFlagBudgetException(string Scope, string Approver, DateOnly Expires,
    string OldestKey, string RemovalPlan);

public static class FeatureFlagCatalog
{
    public const string OrganizerOnboarding = "payments-organizer-connections";
    public static IReadOnlyList<FeatureFlagDefinition> All { get; } = Array.AsReadOnly<FeatureFlagDefinition>(
    [
        new(OrganizerOnboarding, "payments", "Amir Akrari", true, false,
            new(2026, 12, 3), new(2027, 2, 1))
    ]);

    public static IReadOnlyList<string> PublicKeys { get; } = Array.AsReadOnly(
        All.Where(definition => definition.Public).Select(definition => definition.Key).ToArray());

    /// <summary>Inventory defects notify an owner; this check never changes running policy.</summary>
    public static IEnumerable<string> Inspect(IReadOnlyCollection<FeatureFlagDefinition> definitions,
        DateOnly today, IReadOnlyCollection<FeatureFlagBudgetException>? exceptions = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var flag in definitions)
        {
            if (string.IsNullOrWhiteSpace(flag.Key) || flag.Key != flag.Key.Trim() || !seen.Add(flag.Key))
                yield return $"{flag.Key}: missing or duplicate key";
            if (flag.Introduced == default || flag.Introduced > today)
                yield return $"{flag.Key}: missing or future introduction date";
            if (string.IsNullOrWhiteSpace(flag.Owner) || string.IsNullOrWhiteSpace(flag.Domain))
                yield return $"{flag.Key}: missing owner or domain";
            if (flag.FailureFallback) yield return $"{flag.Key}: unsafe fallback";
            if (flag.Permanent)
            {
                if (flag.Public || flag.RemoveBy is not null || string.IsNullOrWhiteSpace(flag.Runbook)
                    || string.IsNullOrWhiteSpace(flag.Alert))
                    yield return $"{flag.Key}: permanent controls require private visibility, runbook and alert";
            }
            else if (flag.RemoveBy is null || flag.RemoveBy < today || flag.RemoveBy <= flag.Introduced)
                yield return $"{flag.Key}: missing, expired or invalid removal date (owner {flag.Owner}, age {today.DayNumber - flag.Introduced.DayNumber} days)";
        }

        var temporary = definitions.Where(x => !x.Permanent).OrderBy(x => x.Introduced)
            .ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
        foreach (var exception in exceptions ?? [])
            if (exception.Expires < today || string.IsNullOrWhiteSpace(exception.Approver)
                || string.IsNullOrWhiteSpace(exception.RemovalPlan) || string.IsNullOrWhiteSpace(exception.OldestKey))
                yield return $"{exception.Scope}: expired or incomplete budget exception";
        foreach (var (scope, flags, limit) in temporary.GroupBy(x => x.Domain)
            .Select(g => (g.Key, g.ToArray(), 5)).Append(("*", temporary, 20)))
        {
            if (flags.Length > limit && !(exceptions ?? []).Any(x => x.Scope == scope
                && x.Expires >= today && !string.IsNullOrWhiteSpace(x.Approver)
                && !string.IsNullOrWhiteSpace(x.RemovalPlan) && x.OldestKey == flags[0].Key))
                yield return $"{scope}: {flags.Length} temporary flags exceed budget {limit}; oldest {flags[0].Key}";
        }
    }
}
