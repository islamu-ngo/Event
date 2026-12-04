#:project Explore.AssuranceAudit/Explore.AssuranceAudit.csproj
#:property RestorePackagesWithLockFile=true
#:property NuGetLockFilePath=render-governance.packages.lock.json
#:property PublishAot=false

// Regenerates every governance view from its machine source:
//   docs/internal/INVARIANTS.md     <- .agents/contract/invariants.json
//   docs/internal/DEBT_REGISTER.md  <- eng/enforcement/allowlists/*.json, temporaries.json, retired-rule-map.json
//   docs/internal/DRIFT_TREND.md    <- eng/enforcement/census/history/*.json
// Usage: dotnet run eng/tools/render-governance.cs
// Event.Architecture.Tests (GovernanceViewsTests) renders the same views in memory and fails when a committed file differs.

using Explore.AssuranceAudit.Governance;

string start = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Environment.CurrentDirectory;
GovernanceRepository repository = GovernanceRepository.Discover(start);
foreach ((string path, string content) in GovernanceViews.RenderAll(repository))
{
    bool changed = !repository.Exists(path) || repository.ReadText(path) != content;
    repository.WriteText(path, content);
    Console.WriteLine(changed ? $"generated: {path}" : $"unchanged: {path}");
}
