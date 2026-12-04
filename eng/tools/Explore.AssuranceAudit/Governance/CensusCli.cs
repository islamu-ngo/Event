using System.Globalization;

namespace Explore.AssuranceAudit.Governance;

/// <summary>
/// Command-line surface of the debt census, following the Explore.AssuranceAudit convention: exit 0 when clean,
/// 1 when the ratchet reports findings, 2 for usage or input errors. Findings go to stderr as
/// <c>code: subject: message</c>; nothing prompts.
/// </summary>
public static class CensusCli
{
    public const int Clean = 0;
    public const int Findings = 1;
    public const int InputError = 2;

    public const string Usage =
        "Explore.AssuranceAudit <repository-root> --census check <baseline> [--base <revision>] | update [--expires yyyy-MM-dd] | json";

    public static int Run(string repositoryRoot, IReadOnlyList<string> arguments, TextWriter output, TextWriter error, DateOnly today, IRevisionReader? revisions = null)
    {
        var repository = new GovernanceRepository(repositoryRoot);
        try
        {
            return arguments switch
            {
                ["check", string baseline] => Check(repository, baseline, CensusWorkflow.DefaultBase, output, error, today, revisions),
                ["check", string baseline, "--base", string revision] => Check(repository, baseline, revision, output, error, today, revisions),
                ["update"] => Update(repository, CensusWorkflow.DefaultExpiry, output, error, today),
                ["update", "--expires", string expiry] when IsDate(expiry) => Update(repository, expiry, output, error, today),
                ["json"] => Json(repository, output),
                _ => UsageError(error),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            error.WriteLine($"census_input: {exception.GetType().Name}: {exception.Message}");
            return InputError;
        }
    }

    private static int Check(GovernanceRepository repository, string baseline, string baseRevision, TextWriter output, TextWriter error, DateOnly today, IRevisionReader? revisions)
    {
        CensusOutcome outcome = CensusWorkflow.Check(
            repository, Census.Measure(repository.Root), revisions ?? new GitRevisionReader(repository.Root), baseline, baseRevision, today);
        return Report(outcome, output, error);
    }

    private static int Update(GovernanceRepository repository, string expiry, TextWriter output, TextWriter error, DateOnly today)
    {
        var (invariants, registryFindings) = InvariantRegistry.Parse(repository.ReadText(InvariantRegistry.DefaultPath));
        if (registryFindings.Count > 0)
        {
            return Report(new CensusOutcome(registryFindings, [], []), output, error);
        }

        CensusOutcome outcome = CensusWorkflow.Update(
            repository, Census.Measure(repository.Root), invariants.ToDictionary(invariant => invariant.Id, invariant => invariant.Owner), expiry, today);
        foreach ((string path, string content) in outcome.Writes)
        {
            repository.WriteText(path, content);
            output.WriteLine($"written: {path}");
        }

        if (outcome.Writes.Count > 0)
        {
            output.WriteLine($"regenerate the debt views: {GeneratedArtifact.RegenerateCommand}");
        }

        return Report(outcome, output, error);
    }

    private static int Json(GovernanceRepository repository, TextWriter output)
    {
        output.Write(CensusWorkflow.ToJson(Census.Measure(repository.Root)));
        return Clean;
    }

    private static int Report(CensusOutcome outcome, TextWriter output, TextWriter error)
    {
        foreach (string message in outcome.Messages)
        {
            output.WriteLine(message);
        }

        foreach (string line in outcome.Failures.Select(failure => failure.ToString()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            error.WriteLine(line);
        }

        return outcome.Failures.Count == 0 ? Clean : Findings;
    }

    private static int UsageError(TextWriter error)
    {
        error.WriteLine($"usage: {Usage}");
        return InputError;
    }

    private static bool IsDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
