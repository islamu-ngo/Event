#:property RestorePackagesWithLockFile=false

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
var failures = new List<string>();
var followUps = new List<string>();

var inventory = CollectNuGetPackages(root);
ValidateNuGetLicenses(inventory.All, failures, followUps);
ValidateThirdPartyNotices(root, inventory, failures);
ValidateProductNpmManifests(root, failures);
ValidateContainerPackageManagers(root, failures);
var validatedDockerfileCount = ValidateContainerLegalNotices(root, failures);

if (failures.Count > 0)
{
    Console.WriteLine("Dependency license policy validation failed:");
    foreach (var failure in failures.Order(StringComparer.Ordinal))
    {
        Console.WriteLine($"- {failure}");
    }

    return 1;
}

Console.WriteLine(
    $"Dependency license policy passed for {inventory.All.Count} unique NuGet package/version pairs " +
    $"({inventory.Shipped.Count} shipped, {inventory.DevTestOnly.Count} dev/tooling/test across {inventory.LockFileCount} lockfiles), " +
    $"THIRD-PARTY-NOTICES.md in sync, and {validatedDockerfileCount} deployable Dockerfiles embedding LICENSE + THIRD-PARTY-NOTICES.md.");
if (followUps.Count > 0)
{
    Console.WriteLine("Temporary or metadata-based license exceptions that remain visible for maintainer review:");
    foreach (var followUp in followUps.Order(StringComparer.OrdinalIgnoreCase))
    {
        Console.WriteLine($"- {followUp}");
    }
}

WriteStepSummary(inventory, validatedDockerfileCount, followUps);
return 0;

static NuGetInventory CollectNuGetPackages(string root)
{
    var allPackages = new HashSet<NuGetPackage>();
    var shippedPackages = new HashSet<NuGetPackage>();
    var lockFileCount = 0;
    var shippedLockFileCount = 0;

    foreach (var lockFile in Directory.EnumerateFiles(root, "packages.lock.json", SearchOption.AllDirectories)
                 .Where(path => IsProductDependencyFile(root, path))
                 .Order(StringComparer.Ordinal))
    {
        var relativePath = Path.GetRelativePath(root, lockFile).Replace('\\', '/');
        var isShipped = IsShippedProductLockFile(relativePath);
        lockFileCount++;
        if (isShipped)
        {
            shippedLockFileCount++;
        }

        var node = JsonNode.Parse(File.ReadAllText(lockFile))?.AsObject();
        if (node?["dependencies"] is not JsonObject targetFrameworks)
        {
            continue;
        }

        foreach (var targetFramework in targetFrameworks)
        {
            if (targetFramework.Value is not JsonObject dependencyMap)
            {
                continue;
            }

            foreach (var dependency in dependencyMap)
            {
                if (dependency.Value is not JsonObject dependencyDetails)
                {
                    continue;
                }

                var version = dependencyDetails["resolved"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(version))
                {
                    continue;
                }

                var package = new NuGetPackage(dependency.Key, version);
                allPackages.Add(package);
                if (isShipped)
                {
                    shippedPackages.Add(package);
                }
            }
        }
    }

    var devTestOnlyPackages = new HashSet<NuGetPackage>(allPackages);
    devTestOnlyPackages.ExceptWith(shippedPackages);

    return new NuGetInventory(allPackages, shippedPackages, devTestOnlyPackages, lockFileCount, shippedLockFileCount);
}

static bool IsShippedProductLockFile(string relativePath)
{
    if (!relativePath.StartsWith("src/", StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }

    // Explore.AppHost (Aspire local orchestrator) and Explore.Diagnostic (developer CLI) are non-shipped tooling.
    return !relativePath.StartsWith("src/Explore.AppHost/", StringComparison.OrdinalIgnoreCase)
        && !relativePath.StartsWith("src/Explore.Diagnostic/", StringComparison.OrdinalIgnoreCase);
}

static void ValidateNuGetLicenses(IReadOnlyCollection<NuGetPackage> packages, List<string> failures, List<string> followUps)
{
    foreach (var package in packages.OrderBy(item => item.Id, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Version, StringComparer.OrdinalIgnoreCase))
    {
        bool hasOverride = LicensePolicy.ApprovedOverrides.TryGetValue(package.Id, out var packageOverride);
        if (hasOverride
            && packageOverride.ArchiveSha256 is not null && packageOverride.Version != package.Version)
        {
            failures.Add($"{package.Id} {package.Version}: no approved archive for this version");
            continue;
        }

        if (hasOverride
            && (packageOverride.Version is null || packageOverride.Version.Equals(package.Version, StringComparison.OrdinalIgnoreCase)))
        {
            if (packageOverride.ArchiveSha256 is { } expected)
            {
                var archive = FindPackageFile(package.Id, package.Version, $"{package.Id}.{package.Version}.nupkg");
                if (archive is null)
                {
                    failures.Add($"{package.Id} {package.Version}: approved archive missing from the restore cache");
                    continue;
                }

                using var stream = File.OpenRead(archive);
                if (!Convert.ToHexStringLower(SHA256.HashData(stream)).Equals(expected, StringComparison.Ordinal))
                    failures.Add($"{package.Id} {package.Version}: archive differs from the approved SHA-256");
            }

            if (packageOverride.RequiresFollowUp)
            {
                followUps.Add($"{package.Id} {package.Version}: {packageOverride.Rationale}");
            }

            continue;
        }

        var nuspecPath = FindPackageFile(package.Id, package.Version, $"{package.Id}.nuspec");
        if (nuspecPath is null)
        {
            failures.Add($"{package.Id} {package.Version}: NuGet metadata was not found in the local package cache after restore");
            continue;
        }

        var license = ReadLicenseMetadata(nuspecPath);
        if (license.Expression is { Length: > 0 } expression)
        {
            ValidateLicenseExpression(package, expression, failures);
            continue;
        }

        if (license.Url is { Length: > 0 } url && TryMapLicenseUrl(url, out var mappedExpression))
        {
            ValidateLicenseExpression(package, mappedExpression, failures);
            continue;
        }

        failures.Add($"{package.Id} {package.Version}: license metadata is '{license.DisplayValue}', which requires an explicit package override in validate-dependency-license-policy.cs");
    }
}

static void ValidateLicenseExpression(NuGetPackage package, string expression, List<string> failures)
{
    var licenseIds = ExtractLicenseIds(expression).ToArray();
    if (licenseIds.Length == 0)
    {
        failures.Add($"{package.Id} {package.Version}: license expression '{expression}' contains no recognizable SPDX license identifiers");
        return;
    }

    var denied = licenseIds.Where(id => LicensePolicy.DeniedLicenseIds.Contains(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    if (denied.Length > 0)
    {
        failures.Add($"{package.Id} {package.Version}: denied license expression '{expression}' includes {string.Join(", ", denied)}");
        return;
    }

    var unknown = licenseIds.Where(id => !LicensePolicy.AllowedLicenseIds.Contains(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    if (unknown.Length > 0)
    {
        failures.Add($"{package.Id} {package.Version}: license expression '{expression}' includes unreviewed license identifiers {string.Join(", ", unknown)}");
    }
}

static IEnumerable<string> ExtractLicenseIds(string expression)
{
    foreach (Match match in Regex.Matches(expression, "[A-Za-z0-9][A-Za-z0-9.+-]*"))
    {
        var token = match.Value;
        if (token.Equals("AND", StringComparison.OrdinalIgnoreCase)
            || token.Equals("OR", StringComparison.OrdinalIgnoreCase)
            || token.Equals("WITH", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        yield return token;
    }
}

static LicenseMetadata ReadLicenseMetadata(string nuspecPath)
{
    var document = XDocument.Load(nuspecPath);
    var metadata = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "metadata");
    var license = metadata?.Elements().FirstOrDefault(element => element.Name.LocalName == "license");
    var licenseUrl = metadata?.Elements().FirstOrDefault(element => element.Name.LocalName == "licenseUrl")?.Value.Trim();
    var type = license?.Attribute("type")?.Value.Trim();
    var value = license?.Value.Trim();

    if (type?.Equals("expression", StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrWhiteSpace(value))
    {
        return new LicenseMetadata(value, licenseUrl, value);
    }

    if (!string.IsNullOrWhiteSpace(licenseUrl))
    {
        return new LicenseMetadata(null, licenseUrl, licenseUrl);
    }

    return new LicenseMetadata(null, null, string.IsNullOrWhiteSpace(value) ? "missing" : $"{type}:{value}");
}

static string? FindPackageFile(string packageId, string version, string fileName)
{
    var packageRoots = new List<string>();
    var configuredRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
    if (!string.IsNullOrWhiteSpace(configuredRoot))
    {
        packageRoots.Add(configuredRoot);
    }

    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    if (!string.IsNullOrWhiteSpace(home) && (packageRoots.Count == 0 || fileName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)))
    {
        packageRoots.Add(Path.Combine(home, ".nuget", "packages"));
    }

    foreach (var packageRoot in packageRoots.Distinct(StringComparer.OrdinalIgnoreCase))
    {
        var packageDirectory = Path.Combine(packageRoot, packageId.ToLowerInvariant(), version.ToLowerInvariant());
        if (!Directory.Exists(packageDirectory))
        {
            continue;
        }

        var exact = Path.Combine(packageDirectory, fileName.ToLowerInvariant());
        if (File.Exists(exact))
        {
            return exact;
        }

        if (!fileName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
            return null;

        var fallback = Directory.EnumerateFiles(packageDirectory, "*.nuspec").FirstOrDefault();
        if (fallback is not null)
        {
            return fallback;
        }
    }

    return null;
}

static bool TryMapLicenseUrl(string url, out string expression)
{
    var normalized = url.Trim().TrimEnd('/');
    if (normalized.Equals("https://licenses.nuget.org/MIT", StringComparison.OrdinalIgnoreCase)
        || normalized.Equals("http://opensource.org/licenses/mit-license.php", StringComparison.OrdinalIgnoreCase))
    {
        expression = "MIT";
        return true;
    }

    if (normalized.Equals("https://licenses.nuget.org/Apache-2.0", StringComparison.OrdinalIgnoreCase)
        || normalized.Equals("http://www.apache.org/licenses/LICENSE-2.0", StringComparison.OrdinalIgnoreCase))
    {
        expression = "Apache-2.0";
        return true;
    }

    expression = string.Empty;
    return false;
}

static void ValidateProductNpmManifests(string root, List<string> failures)
{
    var productLocks = Directory.EnumerateFiles(root, "package-lock.json", SearchOption.AllDirectories)
        .Where(path => IsProductDependencyFile(root, path))
        .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
        .Order(StringComparer.Ordinal)
        .ToArray();

    if (productLocks.Length > 0)
    {
        failures.Add($"product npm lock files need a license scanner before they can be release dependencies: {string.Join(", ", productLocks)}");
    }
}

static void ValidateContainerPackageManagers(string root, List<string> failures)
{
    var packageManagerPatterns = new[]
    {
        "apt-get install",
        "apt install",
        "apk add",
        "dnf install",
        "microdnf install",
        "yum install",
    };

    foreach (var dockerfile in Directory.EnumerateFiles(root, "Dockerfile", SearchOption.AllDirectories)
                 .Where(path => IsProductDependencyFile(root, path))
                 .Order(StringComparer.Ordinal))
    {
        var relativePath = Path.GetRelativePath(root, dockerfile).Replace('\\', '/');
        var lines = File.ReadAllLines(dockerfile);
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            if (line.StartsWith('#'))
            {
                continue;
            }

            if (packageManagerPatterns.Any(pattern => line.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
            {
                failures.Add($"{relativePath}:{index + 1}: container OS package installs require a documented license scanning path before release use");
            }
        }
    }
}

static void ValidateThirdPartyNotices(string root, NuGetInventory inventory, List<string> failures)
{
    var noticesPath = Path.Combine(root, "THIRD-PARTY-NOTICES.md");
    if (!File.Exists(noticesPath))
    {
        failures.Add("THIRD-PARTY-NOTICES.md is missing from repository root");
        return;
    }

    var lines = File.ReadAllLines(noticesPath);
    var documentedShipped = ParseNoticeTableSection(lines, "### 3.2 ", "THIRD-PARTY-NOTICES.md §3.2", failures);
    var documentedDevTest = ParseNoticeTableSection(lines, "### 7.4 ", "THIRD-PARTY-NOTICES.md §7.4", failures);

    if (documentedShipped is null || documentedDevTest is null)
    {
        return;
    }

    ReportNoticeDrift(
        "THIRD-PARTY-NOTICES.md §3.2 (shipped src/ NuGet packages)",
        inventory.Shipped,
        documentedShipped,
        failures);

    ReportNoticeDrift(
        "THIRD-PARTY-NOTICES.md §7.4 (additional dev/tooling/test NuGet packages)",
        inventory.DevTestOnly,
        documentedDevTest,
        failures);
}

static HashSet<NuGetPackage>? ParseNoticeTableSection(
    string[] lines,
    string headingPrefix,
    string sectionLabel,
    List<string> failures)
{
    var rowPattern = new Regex(@"^\|\s*`(?<id>[^`]+)`\s*\|\s*`(?<version>[^`]+)`\s*\|", RegexOptions.Compiled);
    var sectionStart = -1;
    for (var index = 0; index < lines.Length; index++)
    {
        if (lines[index].TrimStart().StartsWith(headingPrefix, StringComparison.Ordinal))
        {
            sectionStart = index;
            break;
        }
    }

    if (sectionStart < 0)
    {
        failures.Add($"{sectionLabel}: expected heading starting with '{headingPrefix}' was not found");
        return null;
    }

    var documented = new HashSet<NuGetPackage>(NuGetPackageComparer.Instance);
    for (var index = sectionStart + 1; index < lines.Length; index++)
    {
        var trimmed = lines[index].Trim();
        if (trimmed.StartsWith("## ", StringComparison.Ordinal)
            || trimmed.StartsWith("### ", StringComparison.Ordinal)
            || trimmed.Equals("---", StringComparison.Ordinal))
        {
            break;
        }

        var match = rowPattern.Match(trimmed);
        if (!match.Success)
        {
            continue;
        }

        var package = new NuGetPackage(match.Groups["id"].Value.Trim(), match.Groups["version"].Value.Trim());
        if (!documented.Add(package))
        {
            failures.Add($"{sectionLabel}: duplicate package entry '{package.Id} {package.Version}'");
        }
    }

    if (documented.Count == 0)
    {
        failures.Add($"{sectionLabel}: table contains no package entries");
        return null;
    }

    return documented;
}

static void ReportNoticeDrift(
    string sectionLabel,
    IReadOnlySet<NuGetPackage> expected,
    HashSet<NuGetPackage> documented,
    List<string> failures)
{
    var expectedSet = new HashSet<NuGetPackage>(expected, NuGetPackageComparer.Instance);

    var missing = expectedSet
        .Where(package => !documented.Contains(package))
        .OrderBy(package => package.Id, StringComparer.OrdinalIgnoreCase)
        .ThenBy(package => package.Version, StringComparer.OrdinalIgnoreCase)
        .Select(package => $"{package.Id} {package.Version}")
        .ToArray();

    if (missing.Length > 0)
    {
        failures.Add(
            $"{sectionLabel} is out of sync — missing {missing.Length} resolved package(s) from packages.lock.json: " +
            FormatPackageList(missing));
    }

    var stale = documented
        .Where(package => !expectedSet.Contains(package))
        .OrderBy(package => package.Id, StringComparer.OrdinalIgnoreCase)
        .ThenBy(package => package.Version, StringComparer.OrdinalIgnoreCase)
        .Select(package => $"{package.Id} {package.Version}")
        .ToArray();

    if (stale.Length > 0)
    {
        failures.Add(
            $"{sectionLabel} is out of sync — contains {stale.Length} stale or misplaced package(s) absent from its packages.lock.json scope: " +
            FormatPackageList(stale));
    }
}

static string FormatPackageList(string[] packages)
{
    const int maxItems = 15;
    if (packages.Length <= maxItems)
    {
        return string.Join(", ", packages);
    }

    return $"{string.Join(", ", packages.Take(maxItems))}, ... (+{packages.Length - maxItems} more)";
}

static int ValidateContainerLegalNotices(string root, List<string> failures)
{
    var dockerignorePath = Path.Combine(root, ".dockerignore");
    if (!File.Exists(dockerignorePath))
    {
        failures.Add(".dockerignore is missing from repository root");
    }
    else
    {
        var licenseIgnored = false;
        var noticesIgnored = false;
        var hasExplicitLicenseKeep = false;
        var hasExplicitNoticesKeep = false;

        foreach (var rawLine in File.ReadLines(dockerignorePath))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.Equals("LICENSE", StringComparison.Ordinal)
                || line.Equals("**/LICENSE", StringComparison.Ordinal))
            {
                licenseIgnored = true;
            }
            else if (line.Equals("!LICENSE", StringComparison.Ordinal))
            {
                licenseIgnored = false;
                hasExplicitLicenseKeep = true;
            }
            else if (line.Equals("THIRD-PARTY-NOTICES.md", StringComparison.Ordinal)
                     || line.Equals("**/THIRD-PARTY-NOTICES.md", StringComparison.Ordinal)
                     || line.Equals("*.md", StringComparison.Ordinal)
                     || line.Equals("**/*.md", StringComparison.Ordinal))
            {
                noticesIgnored = true;
            }
            else if (line.Equals("!THIRD-PARTY-NOTICES.md", StringComparison.Ordinal))
            {
                noticesIgnored = false;
                hasExplicitNoticesKeep = true;
            }
        }

        if (licenseIgnored || !hasExplicitLicenseKeep)
        {
            failures.Add(".dockerignore must retain root LICENSE in the Docker build context via '!LICENSE'");
        }

        if (noticesIgnored || !hasExplicitNoticesKeep)
        {
            failures.Add(".dockerignore must retain root THIRD-PARTY-NOTICES.md in the Docker build context via '!THIRD-PARTY-NOTICES.md'");
        }
    }

    var dockerfiles = Directory.EnumerateFiles(root, "Dockerfile", SearchOption.AllDirectories)
        .Where(path => IsProductDependencyFile(root, path))
        .Order(StringComparer.Ordinal)
        .ToArray();

    var fromPattern = new Regex(@"^\s*FROM\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    var copyLicensePattern = new Regex(
        @"^\s*COPY\s+.*--from=build\s+/src/LICENSE\s+/app/LICENSE\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    var copyNoticesPattern = new Regex(
        @"^\s*COPY\s+.*--from=build\s+/src/THIRD-PARTY-NOTICES\.md\s+/app/THIRD-PARTY-NOTICES\.md\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    foreach (var dockerfile in dockerfiles)
    {
        var relativePath = Path.GetRelativePath(root, dockerfile).Replace('\\', '/');
        var lines = File.ReadAllLines(dockerfile);

        var finalStageStart = -1;
        for (var index = 0; index < lines.Length; index++)
        {
            if (fromPattern.IsMatch(lines[index]))
            {
                finalStageStart = index;
            }
        }

        if (finalStageStart < 0)
        {
            failures.Add($"{relativePath}: contains no FROM stage");
            continue;
        }

        var finalStageLines = lines.Skip(finalStageStart + 1).ToArray();
        if (!finalStageLines.Any(line => copyLicensePattern.IsMatch(line)))
        {
            failures.Add($"{relativePath}: final stage must embed root LICENSE via 'COPY --from=build /src/LICENSE /app/LICENSE'");
        }

        if (!finalStageLines.Any(line => copyNoticesPattern.IsMatch(line)))
        {
            failures.Add($"{relativePath}: final stage must embed root THIRD-PARTY-NOTICES.md via 'COPY --from=build /src/THIRD-PARTY-NOTICES.md /app/THIRD-PARTY-NOTICES.md'");
        }
    }

    return dockerfiles.Length;
}

static bool IsProductDependencyFile(string root, string path)
{
    var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
    var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
    var excludedSegments = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".tmp",
        ".claude",
        ".opencode",
        ".omo",
        ".worktrees",
        ".artifacts",
        "artifacts",
        "BenchmarkDotNet.Artifacts",
        "StrykerOutput",
        "TestResults",
        "dev",
        "bin",
        "obj",
        "node_modules",
    };

    if (segments.Any(segment => excludedSegments.Contains(segment)))
    {
        return false;
    }

    if (relative.Equals("packages.lock.json", StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }

    return !relative.StartsWith(".ci/scripts/", StringComparison.OrdinalIgnoreCase);
}

static void WriteStepSummary(NuGetInventory inventory, int validatedDockerfileCount, IReadOnlyCollection<string> followUps)
{
    var summaryPath = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
    if (string.IsNullOrWhiteSpace(summaryPath))
    {
        return;
    }

    using var writer = File.AppendText(summaryPath);
    writer.WriteLine("## Dependency License Policy");
    writer.WriteLine();
    writer.WriteLine($"- Unique NuGet package/version pairs checked: `{inventory.All.Count}` (`{inventory.Shipped.Count}` shipped, `{inventory.DevTestOnly.Count}` dev/tooling/test across `{inventory.LockFileCount}` lockfiles)");
    writer.WriteLine("- `THIRD-PARTY-NOTICES.md` lockfile sync: `passed`");
    writer.WriteLine($"- Deployable Dockerfiles embedding `/app/LICENSE` and `/app/THIRD-PARTY-NOTICES.md`: `{validatedDockerfileCount}`");
    writer.WriteLine($"- Temporary or metadata-based exceptions requiring visibility: `{followUps.Count}`");
    writer.WriteLine("- Product npm lock files outside excluded tooling directories: `0`");
    writer.WriteLine("- Container OS package-manager installs without license scan: `0`");
}

static class LicensePolicy
{
    internal static readonly HashSet<string> AllowedLicenseIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "Apache-2.0",
        "BSD-2-Clause",
        "BSD-3-Clause",
        "CC0-1.0",
        "ISC",
        "MIT",
        "MPL-2.0",
        "PostgreSQL",
        "Unicode-DFS-2016",
        "Unlicense",
        "Zlib",
    };

    internal static readonly HashSet<string> DeniedLicenseIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "AGPL-1.0",
        "AGPL-1.0-only",
        "AGPL-1.0-or-later",
        "AGPL-3.0",
        "AGPL-3.0-only",
        "AGPL-3.0-or-later",
        "BUSL-1.1",
        "Commons-Clause",
        "GPL-2.0",
        "GPL-2.0-only",
        "GPL-2.0-or-later",
        "GPL-3.0",
        "GPL-3.0-only",
        "GPL-3.0-or-later",
        "LGPL-2.1",
        "LGPL-2.1-only",
        "LGPL-2.1-or-later",
        "LGPL-3.0",
        "LGPL-3.0-only",
        "LGPL-3.0-or-later",
        "RPL-1.5",
        "SSPL-1.0",
    };

    internal static readonly Dictionary<string, LicenseOverride> ApprovedOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SonarAnalyzer.CSharp"] = new("SONAR-Source-Available-1.0", "build analyzer exception; not shipped with runtime artifacts", true),
        ["Microsoft.VisualStudio.Azure.Containers.Tools.Targets"] = new("Microsoft-EULA", "build tooling exception; not shipped with runtime artifacts", true),
        ["NetArchTest.Rules"] = new("metadata-missing", "architecture-test dependency has no NuGet license metadata; keep visible until package metadata or replacement is chosen", true),
        ["Blazouter"] = new("MIT", "package uses license file metadata", false),
        ["Avalonia.Angle.Windows.Natives"] = new(
            "BSD-3-Clause",
            "reviewed file-based license; preserve redistribution notices and non-endorsement terms; see docs/internal/legal/dependencies/setup-assistant-ui.md",
            false,
            "2.1.27548.20260419"),
        ["Blazouter.Server"] = new("MIT", "package uses license file metadata", false),
        ["Blazouter.WebAssembly"] = new("MIT", "package uses license file metadata", false),
        ["Bogus"] = new("MIT", "package uses license file metadata", false),
        ["Cerbos.Sdk"] = new("Apache-2.0", "package uses license file metadata", false),
        ["CommandLineParser"] = new("MIT", "package uses license file metadata", false),
        ["DotNetEnv"] = new("MIT", "package uses license file metadata", false),
        ["Fractions"] = new("BSD-3-Clause", "package uses license file metadata", false),
        ["Microsoft.DotNet.PlatformAbstractions"] = new("Microsoft-.NET-Library", "Microsoft .NET library package uses license file metadata", false),
        ["Microsoft.Testing.Extensions.CodeCoverage"] = new("Microsoft-.NET-Library", "Microsoft .NET testing package uses license file metadata", false),
        ["Microsoft.Data.SqlClient.SNI.runtime"] = new(
            "Microsoft-.NET-Library",
            "approved for restore and Linux builds only. Windows native SNI redistribution remains blocked",
            true,
            "7.1.2",
            "f404359086e6e1e172fe6ddebca67332e1dc18b86017b4a881207583d660e7e3"),
        ["runtime.win-arm64.runtime.native.System.Data.SqlClient.sni"] = new("Microsoft-.NET-Library", "Microsoft native runtime package uses license URL metadata", false),
        ["runtime.win-x64.runtime.native.System.Data.SqlClient.sni"] = new("Microsoft-.NET-Library", "Microsoft native runtime package uses license URL metadata", false),
        ["runtime.win-x86.runtime.native.System.Data.SqlClient.sni"] = new("Microsoft-.NET-Library", "Microsoft native runtime package uses license URL metadata", false),
        ["Microsoft.DotNet.ILCompiler"] = new("MIT", "build-only Native AOT compiler tool; not shipped with runtime artifacts", false),
        ["Microsoft.NET.ILLink.Tasks"] = new("MIT", "build-only linker tool; not shipped with runtime artifacts", false),
        ["Portable.BouncyCastle"] = new("MIT", "package uses legacy license URL metadata", false),
        ["runtime.linux-x64.Microsoft.DotNet.ILCompiler"] = new("MIT", "build-only Native AOT compiler tool runtime; not shipped with runtime artifacts", false),
        ["WebPush"] = new("MPL-2.0", "package uses legacy license URL metadata", false),
        ["Stripe.net"] = new("Apache-2.0", "package uses legacy license URL metadata", false),
    };
}

readonly record struct NuGetPackage(string Id, string Version);
readonly record struct NuGetInventory(
    HashSet<NuGetPackage> All,
    HashSet<NuGetPackage> Shipped,
    HashSet<NuGetPackage> DevTestOnly,
    int LockFileCount,
    int ShippedLockFileCount);
readonly record struct LicenseMetadata(string? Expression, string? Url, string DisplayValue);
readonly record struct LicenseOverride(string LicenseId, string Rationale, bool RequiresFollowUp, string? Version = null, string? ArchiveSha256 = null);

sealed class NuGetPackageComparer : IEqualityComparer<NuGetPackage>
{
    internal static readonly NuGetPackageComparer Instance = new();

    public bool Equals(NuGetPackage x, NuGetPackage y) =>
        string.Equals(x.Id, y.Id, StringComparison.OrdinalIgnoreCase)
        && string.Equals(x.Version, y.Version, StringComparison.OrdinalIgnoreCase);

    public int GetHashCode(NuGetPackage obj)
    {
        var hash = new HashCode();
        hash.Add(obj.Id, StringComparer.OrdinalIgnoreCase);
        hash.Add(obj.Version, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }
}
