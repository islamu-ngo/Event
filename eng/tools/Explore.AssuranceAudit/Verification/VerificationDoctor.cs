namespace Explore.AssuranceAudit.Verification;

internal static class VerificationDoctor
{
    private const string Matched = "matched";
    private const string Available = "available";

    internal static string Route(string tool, string? observation, bool dirty) => tool switch
    {
        "graph" => observation == Matched && !dirty ? Available : "native-search",
        "csharp" => observation == Available ? Available : "targeted-compiler",
        "yaml" => observation == Available ? Available : "owning-parser",
        "selector" => observation == Matched ? Available : "check-filter",
        _ => "unknown"
    };

    internal static int Report()
    {
        using var sdk = new MemoryStream();
        if (VerificationCommand.Execute("dotnet", ["--version"], sdk) != 0)
        {
            Console.Error.WriteLine("Pinned SDK unavailable. Check global.json; discovery and execution unverified.");
            return 3;
        }
        using var settings = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes("global.json"));
        string? pin = settings.RootElement.GetProperty("sdk").GetProperty("version").GetString();
        if (System.Text.Encoding.UTF8.GetString(sdk.ToArray()).Trim() != pin)
        {
            Console.Error.WriteLine("SDK mismatch. Check global.json; discovery and execution unverified.");
            return 3;
        }
        Console.WriteLine("Pinned SDK: matched");
        string head = VerificationCommand.Git("rev-parse", "--verify", "HEAD").Trim();
        bool dirty = VerificationCommand.Git("--no-optional-locks", "status", "--porcelain", "--untracked-files=normal").Length != 0;
        var graph = Environment.GetEnvironmentVariable("EVENT_VERIFY_GRAPH_HEAD") == head &&
            Environment.GetEnvironmentVariable("EVENT_VERIFY_GRAPH_SYMBOLS") == "present" ? Matched : "unverified";
        Console.WriteLine(dirty ? "Checkout: modified" : "Checkout: clean");
        Console.WriteLine($"Graph (reported): {Route("graph", graph, dirty)}. Check native declarations, callers and tests.");
        Console.WriteLine($"C# (reported): {Route("csharp", Environment.GetEnvironmentVariable("EVENT_VERIFY_CSHARP"), dirty)}.");
        Console.WriteLine($"YAML (reported): {Route("yaml", Environment.GetEnvironmentVariable("EVENT_VERIFY_YAML"), dirty)}.");
        foreach (string scope in new[] { "event-creation", "api-key-issuance" })
        {
            var selection = CapabilitySelection.Parse(["scope", scope, "--plan"])!;
            foreach (var project in selection.Projects)
            {
                string filter = File.Exists(project.Project) ? Matched : "invalid";
                Console.WriteLine($"{scope}: {project.Project} {project.Filter} recipe={Route("selector", filter, dirty)}");
            }
        }
        Console.WriteLine("Not verified: live graph, diagnostics, discovery, execution or infrastructure.");
        return 0;
    }
}
