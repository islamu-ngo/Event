namespace Explore.AssuranceAudit.Verification;

internal sealed record Selection(string Assembly, string Class, int Minimum, string Reason)
{
    public string Project => $"tests/{Assembly}/{Assembly}.csproj";
    public string Filter => $"/*/*/{Class}/*";
    public string Binary => $"tests/{Assembly}/bin/Release/net10.0/{Assembly}.dll";
}

internal sealed record CapabilitySelection(string Scope, bool Preview, Selection[] Projects)
{
    internal const string Omissions = "Not checked: live authority, database, HTTP, directory, setup, feature journeys or required CI.";

    internal static CapabilitySelection? Parse(string[] args)
    {
        if (args is not (["scope", _] or ["scope", _, "--plan"])) return null;
        const string domain = "Event.Domain.UnitTests";
        const string application = "Event.Application.UnitTests";
        Selection[] projects = args[1] switch
        {
            "event-creation" =>
            [
                new(domain, "EventLifecycleTests", 3, "draft and lifecycle transitions"),
                new(application, "EventLifecycleReadinessEvaluatorTests", 14, "publication readiness")
            ],
            "api-key-issuance" =>
            [
                new(domain, "ExternalApiKeyIssuanceReceiptTests", 42, "receipt identity"),
                new(application, "ExternalApiKeyIssuanceAuthorityTests", 10, "serialization and disclosure shape only")
            ],
            _ => []
        };
        return projects.Length == 0 ? null : new(args[1], args.Length == 3, projects);
    }
}
