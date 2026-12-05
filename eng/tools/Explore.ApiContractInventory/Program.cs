using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Explore.ApiContractInventory;

/// <summary>
/// Emits the source-of-truth API contract inventory.
///
/// This governed code generator verifies that the OpenAPI schema exists and is
/// well formed, then keeps downstream governance artifacts synchronized with the
/// checked-in build-time contract. CI drift detection is layered on top via
/// <c>git diff --exit-code docs/internal/API_CONTRACT_INVENTORY.md</c>.
///
/// Output: <c>docs/internal/API_CONTRACT_INVENTORY.md</c>.
///
/// Columns: Path | HTTP Method | OperationId | Summary | Tags | RouteName | Classification | Has Auth? | TenantMode | RateLimitPolicy | CachePolicy
/// RouteName mirrors operationId because operationId is propagated from <c>RouteNames.Xxx</c>.
/// Classification is populated from the <c>x-endpoint-class</c> OpenAPI extension.
/// </summary>
internal static class Program
{
    // Fixed verb order for stable output (OpenAPI 3.0 allowed verbs).
    private static readonly string[] VerbOrder =
    [
        "get", "post", "put", "patch", "delete", "options", "head", "trace"
    ];

    // Placeholder-operationId detectors (mirror Phase 0 rules). Used for the
    // summary counts at the bottom of the inventory so readers can see the
    // defect surface at a glance.
    private static readonly Regex DigitSuffixBeforeAsync = new(@"\d+Async$", RegexOptions.Compiled);
    private static readonly Regex EndsWithDigit = new(@"\d$", RegexOptions.Compiled);

    public static async Task Main()
    {
        var repoRoot = FindRepoRoot()
            ?? throw new InvalidOperationException(
                "Could not locate repository root from AppContext.BaseDirectory. " +
                "Expected to find a parent directory containing AGENTS.md and src/Explore.API/.");

        var schemaPath = Path.Combine(repoRoot, "schemas", "openapi_islamu-event.json");
        if (!File.Exists(schemaPath))
        {
            throw new FileNotFoundException(
                "The committed OpenAPI contract was not found.",
                schemaPath);
        }

        await using var stream = File.OpenRead(schemaPath);
        using var doc = await JsonDocument.ParseAsync(stream);

        var operations = EnumerateOperations(doc).ToList();
        if (operations.Count == 0)
        {
            throw new InvalidOperationException(
                "The OpenAPI contract does not expose any operations.");
        }

        IReadOnlyList<OperationSupportEntry> supportEntries = OperationSupportCatalogue.Read(doc);
        IReadOnlyList<string> supportViolations = OperationSupportCatalogue.Validate(supportEntries);
        if (supportViolations.Count > 0)
        {
            throw new InvalidOperationException(
                $"The operation support catalogue is incomplete ({supportViolations.Count} defects):{Environment.NewLine}"
                + string.Join(Environment.NewLine, supportViolations.Take(50)));
        }

        await File.WriteAllTextAsync(
            Path.Combine(repoRoot, "schemas", "api-support-catalogue.v1.json"),
            OperationSupportCatalogue.Export(supportEntries),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        await File.WriteAllTextAsync(
            Path.Combine(repoRoot, "schemas", "api-problem-codes.v1.json"),
            ProblemCodeRegistryExporter.Export(doc),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var markdown = RenderMarkdown(operations);

        var outputPath = Path.Combine(
            repoRoot,
            "docs",
            "internal",
            "API_CONTRACT_INVENTORY.md");

        var outputDir = Path.GetDirectoryName(outputPath)!;
        Directory.CreateDirectory(outputDir);
        await File.WriteAllTextAsync(outputPath, markdown, Encoding.UTF8);

    }

    private static IEnumerable<OperationRow> EnumerateOperations(JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("paths", out var paths) ||
            paths.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var pathProperty in paths.EnumerateObject())
        {
            var path = pathProperty.Name;
            if (pathProperty.Value.ValueKind != JsonValueKind.Object) continue;

            foreach (var verb in VerbOrder)
            {
                if (!pathProperty.Value.TryGetProperty(verb, out var op) ||
                    op.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var operationId = op.TryGetProperty("operationId", out var oid) && oid.ValueKind == JsonValueKind.String
                    ? oid.GetString()
                    : null;
                var summary = op.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String
                    ? s.GetString()
                    : null;
                var tags = op.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", t.EnumerateArray()
                        .Where(e => e.ValueKind == JsonValueKind.String)
                        .Select(e => e.GetString()))
                    : string.Empty;
                var hasAuth = op.TryGetProperty("security", out var sec) &&
                              sec.ValueKind == JsonValueKind.Array &&
                              sec.GetArrayLength() > 0;
                var classification = op.TryGetProperty("x-endpoint-class", out var cls) && cls.ValueKind == JsonValueKind.String
                    ? cls.GetString()
                    : null;
                var tenantMode = op.TryGetProperty("x-tenant-mode", out var tenant) && tenant.ValueKind == JsonValueKind.String
                    ? tenant.GetString()
                    : null;
                var rateLimitPolicy = op.TryGetProperty("x-rate-limit-policy", out var rateLimit) && rateLimit.ValueKind == JsonValueKind.String
                    ? rateLimit.GetString()
                    : null;
                var cachePolicy = op.TryGetProperty("x-output-cache-policy", out var cache) && cache.ValueKind == JsonValueKind.String
                    ? cache.GetString()
                    : null;
                var support = op.TryGetProperty("x-api-support", out var supportValue) && supportValue.ValueKind == JsonValueKind.String
                    ? supportValue.GetString()
                    : null;
                var audience = op.TryGetProperty("x-api-audience", out var audienceValue) && audienceValue.ValueKind == JsonValueKind.String
                    ? audienceValue.GetString()
                    : null;

                yield return new OperationRow(
                    Path: path,
                    Method: verb.ToUpperInvariant(),
                    OperationId: operationId,
                    Summary: summary,
                    Tags: tags,
                    Classification: classification,
                    HasAuth: hasAuth,
                    TenantMode: tenantMode,
                    RateLimitPolicy: rateLimitPolicy,
                    CachePolicy: cachePolicy,
                    Support: support,
                    Audience: audience);
            }
        }
    }

    private static string RenderMarkdown(IReadOnlyList<OperationRow> operations)
    {
        var sorted = operations
            .OrderBy(o => o.Path, StringComparer.Ordinal)
            .ThenBy(o => Array.IndexOf(VerbOrder, o.Method.ToLowerInvariant()))
            .ToList();

        var distinctPaths = sorted.Select(o => o.Path).Distinct().Count();
        var missingOperationId = sorted.Count(o => string.IsNullOrWhiteSpace(o.OperationId));
        var placeholderFallback = sorted.Count(o =>
            !string.IsNullOrWhiteSpace(o.OperationId) &&
            (DigitSuffixBeforeAsync.IsMatch(o.OperationId!) ||
             EndsWithDigit.IsMatch(o.OperationId!)));
        var urlSegmentVersioned = sorted.Count(o =>
            Regex.IsMatch(o.Path, @"^/api/v\d"));
        var missingClassification = sorted.Count(o => string.IsNullOrWhiteSpace(o.Classification));
        var classificationCounts = sorted
            .Where(o => !string.IsNullOrWhiteSpace(o.Classification))
            .GroupBy(o => o.Classification!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"`{g.Key}`={g.Count()}")
            .ToList();
        var rateLimitPolicyCounts = sorted
            .Where(o => !string.IsNullOrWhiteSpace(o.RateLimitPolicy))
            .GroupBy(o => o.RateLimitPolicy!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"`{g.Key}`={g.Count()}")
            .ToList();
        var cachePolicyCounts = sorted
            .Where(o => !string.IsNullOrWhiteSpace(o.CachePolicy))
            .GroupBy(o => o.CachePolicy!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"`{g.Key}`={g.Count()}")
            .ToList();
        var tenantModeCounts = sorted
            .Where(o => !string.IsNullOrWhiteSpace(o.TenantMode))
            .GroupBy(o => o.TenantMode!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"`{g.Key}`={g.Count()}")
            .ToList();

        var sb = new StringBuilder();

        sb.AppendLine("<!-- ABOUTME: Authoritative inventory of every OpenAPI operation exposed by Explore.API. -->");
        sb.AppendLine("<!-- ABOUTME: Regenerate with the explicit Explore.ApiContractInventory engineering tool. -->");
        sb.AppendLine("<!-- AUTO-GENERATED by eng/tools/Explore.ApiContractInventory. DO NOT EDIT BY HAND. -->");
        sb.AppendLine("<!-- Source: schemas/openapi_islamu-event.json -->");
        sb.AppendLine();
        sb.AppendLine("# API Contract Inventory");
        sb.AppendLine();
        sb.AppendLine("**Source:** `schemas/openapi_islamu-event.json`");
        sb.AppendLine("**Governed by:** [GOVERNANCE.md#api-contract-rules](GOVERNANCE.md#api-contract-rules)");
        sb.AppendLine("**Regenerate:** `dotnet run --project eng/tools/Explore.ApiContractInventory/Explore.ApiContractInventory.csproj --configuration Release`");
        sb.AppendLine();
        sb.AppendLine("## Summary");
        sb.AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"- Total paths: **{distinctPaths}**").AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"- Total operations: **{sorted.Count}**").AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"- Operations missing `operationId`: **{missingOperationId}**").AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"- Operation IDs with placeholder fallback pattern (ends in digit or `\\dAsync`): **{placeholderFallback}**").AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"- URL-segment-versioned paths (`^/api/v\\d`, banned by governance): **{urlSegmentVersioned}**").AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"- Operations missing `x-endpoint-class` extension: **{missingClassification}**").AppendLine();
        if (classificationCounts.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- Classification breakdown: {string.Join(", ", classificationCounts)}").AppendLine();
        }
        foreach ((string label, Func<OperationRow, string?> selector) in new (string, Func<OperationRow, string?>)[]
        {
            ("Support breakdown", row => row.Support),
            ("Audience breakdown", row => row.Audience)
        })
        {
            string[] counts = sorted
                .Where(row => !string.IsNullOrWhiteSpace(selector(row)))
                .GroupBy(row => selector(row)!, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => $"`{group.Key}`={group.Count()}")
                .ToArray();
            if (counts.Length > 0)
                sb.Append(CultureInfo.InvariantCulture, $"- {label}: {string.Join(", ", counts)}").AppendLine();
        }
        if (tenantModeCounts.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- Tenant-mode extension breakdown: {string.Join(", ", tenantModeCounts)}").AppendLine();
        }
        if (rateLimitPolicyCounts.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- Rate-limit policy extension breakdown: {string.Join(", ", rateLimitPolicyCounts)}").AppendLine();
        }
        if (cachePolicyCounts.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- Output-cache policy extension breakdown: {string.Join(", ", cachePolicyCounts)}").AppendLine();
        }
        sb.AppendLine();
        sb.AppendLine("## Operations");
        sb.AppendLine();
        sb.AppendLine("| # | Path | Method | OperationId | Summary | Tags | RouteName | Classification | Has Auth? | TenantMode | RateLimitPolicy | CachePolicy | Support | Audience |");
        sb.AppendLine("|---:|---|---|---|---|---|---|---|---|---|---|---|---|---|");

        for (var i = 0; i < sorted.Count; i++)
        {
            var row = sorted[i];
            sb.Append('|').Append(' ').Append(i + 1).Append(' ');
            sb.Append("| `").Append(Escape(row.Path)).Append("` ");
            sb.Append("| `").Append(row.Method).Append("` ");
            sb.Append("| ").Append(row.OperationId is null ? "_(missing)_" : $"`{Escape(row.OperationId)}`").Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.Summary) ? "_(none)_" : Escape(row.Summary!)).Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.Tags) ? "_(none)_" : Escape(row.Tags)).Append(' ');
            sb.Append("| ").Append(row.OperationId is null ? "_(missing)_" : $"`{Escape(row.OperationId)}`").Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.Classification) ? "_(missing)_" : $"`{Escape(row.Classification!)}`").Append(' ');
            sb.Append("| ").Append(row.HasAuth ? "yes" : "no").Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.TenantMode) ? "_(none)_" : $"`{Escape(row.TenantMode!)}`").Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.RateLimitPolicy) ? "_(none)_" : $"`{Escape(row.RateLimitPolicy!)}`").Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.CachePolicy) ? "_(none)_" : $"`{Escape(row.CachePolicy!)}`").Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.Support) ? "_(missing)_" : $"`{Escape(row.Support!)}`").Append(' ');
            sb.Append("| ").Append(string.IsNullOrWhiteSpace(row.Audience) ? "_(missing)_" : $"`{Escape(row.Audience!)}`").Append(' ');
            sb.AppendLine("|");
        }

        sb.AppendLine();
        sb.AppendLine("## Columns");
        sb.AppendLine();
        sb.AppendLine("- **Path** — raw OpenAPI path template.");
        sb.AppendLine("- **Method** — HTTP verb from the OpenAPI path item.");
        sb.AppendLine("- **OperationId** — NSwag codegen hook. Must be present, unique, and non-placeholder (see governance rules).");
        sb.AppendLine("- **Summary** — from `[EndpointSummary]` on the action, if any.");
        sb.AppendLine("- **Tags** — OpenAPI tags; typically the controller short name.");
        sb.AppendLine("- **RouteName** — stable endpoint name propagated to OpenAPI `operationId` from `[Http...(Name = RouteNames.Xxx)]`.");
        sb.AppendLine("- **Classification** — `Public` / `Authenticated` / `Admin`, sourced from the `x-endpoint-class` OpenAPI extension (injected by `EndpointClassificationTransformer` from `[EndpointClassification(...)]` attributes).");
        sb.AppendLine("- **Has Auth?** — `yes` if the OpenAPI operation has at least one non-empty `security` requirement.");
        sb.AppendLine("- **TenantMode** — sourced from the `x-tenant-mode` OpenAPI extension when the endpoint declares explicit tenant posture.");
        sb.AppendLine("- **RateLimitPolicy** — sourced from the `x-rate-limit-policy` OpenAPI extension when the endpoint declares a named rate-limit policy.");
        sb.AppendLine("- **CachePolicy** — sourced from the `x-output-cache-policy` OpenAPI extension when the endpoint declares a named output-cache policy.");
        sb.AppendLine("- **Support** — `core` / `optional` / `preview` / `private`, sourced from the `x-api-support` extension emitted from `[ApiSupport]`; only `core` and `optional` operations appear in the audience-scoped documents.");
        sb.AppendLine("- **Audience** — `public` / `operator` / `first-party`, sourced from the `x-api-audience` extension; selects `openapi_public-v0.1.json` or `openapi_operator-v0.1.json`.");

        return sb.ToString();
    }

    private static string Escape(string value)
    {
        // Markdown-table cell escaping: pipes become `\|`, newlines collapse to spaces.
        return value.Replace("|", @"\|").Replace("\r", " ").Replace("\n", " ");
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var marker = Path.Combine(dir.FullName, "AGENTS.md");
            var exploreApi = Path.Combine(dir.FullName, "src", "Explore.API");
            if (File.Exists(marker) && Directory.Exists(exploreApi))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private readonly record struct OperationRow(
        string Path,
        string Method,
        string? OperationId,
        string? Summary,
        string Tags,
        string? Classification,
        bool HasAuth,
        string? TenantMode,
        string? RateLimitPolicy,
        string? CachePolicy,
        string? Support,
        string? Audience);
}
