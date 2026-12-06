using System.Text.Json;
using System.Text.RegularExpressions;
using Explore.Domain.Secrets;
using YamlDotNet.RepresentationModel;

namespace Event.Architecture.Tests;

public sealed partial class ConfiguratorEnvironmentParityTests
{
    private static readonly string[][] FlatBinderPaths =
    [
        ["src", "Explore.API", "Extensions", "ConfigurationExtensions.cs"],
        ["src", "Explore.Blazor", "Extensions", "ConfigurationExtension.cs"],
        ["src", "Explore.AppHost", "AppHost.cs"],
        ["src", "Explore.ServiceDefaults", "Configuration", "AuthenticationDeploymentOptions.cs"]
    ];

    private static readonly IReadOnlyDictionary<string, string> ExcludedEnvironmentKeys =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["API_FORWARDED_HEADERS_FORWARD_LIMIT"] = "AppHost projects the API's trust limit; it depends on the number of operator-managed reverse proxies.",
            ["API_FORWARDED_HEADERS_KNOWN_NETWORK"] = "AppHost projects the API's trusted CIDR; the operator must establish the actual ingress network.",
            ["API_FORWARDED_HEADERS_KNOWN_PROXY"] = "AppHost projects the API's trusted proxy address; it belongs to the ingress owner.",
            ["API_FORWARDED_HEADERS_TRUST_LOOPBACK"] = "AppHost projects API loopback proxy trust for its local ingress topology.",
            ["AI__ENDPOINT"] = "The API binder accepts this fallback for the emitted AI_ENDPOINT.",
            ["AI__MODEL_ID"] = "The API binder accepts this fallback for the emitted AI_MODEL_ID.",
            ["AI__PROVIDER"] = "The API binder accepts this fallback for the emitted AI_PROVIDER.",
            ["AUTHENTICATION_CREDENTIAL_PROFILE_REVISION"] = "SecretAuthoritySelection reads the identity of an independently enrolled credential profile; the wizard cannot assign or rotate that identity.",
            ["BFF_FORWARDED_HEADERS_FORWARD_LIMIT"] = "AppHost projects the BFF's trust limit; it depends on the number of operator-managed reverse proxies.",
            ["BFF_FORWARDED_HEADERS_KNOWN_NETWORK"] = "AppHost projects the BFF's trusted CIDR; the operator must establish the actual ingress network.",
            ["BFF_FORWARDED_HEADERS_KNOWN_PROXY"] = "AppHost projects the BFF's trusted proxy address; it belongs to the ingress owner.",
            ["BFF_FORWARDED_HEADERS_TRUST_LOOPBACK"] = "AppHost projects BFF loopback proxy trust for its local ingress topology.",
            ["BFF_PAYMENT_CHECKOUT_PERMIT_LIMIT"] = "AppHost's local hosting graph sets checkout issuance throttling; production ingress and application operators manage their rate policy independently.",
            ["BFF_PAYMENT_CHECKOUT_WINDOW_SECONDS"] = "AppHost's local hosting graph sets the checkout issuance window; it is not consumed as a flat variable by the deployed BFF.",
            ["CERBOS_PUBLICATION_ENVIRONMENT"] = "The policy publication authority supplies the matching environment for the externally signed receipt.",
            ["CERBOS_PUBLICATION_PUBLIC_KEY_PEM"] = "The operator provisions the independent policy receipt verification key.",
            ["CERBOS_PUBLICATION_RECEIPT_BASE64"] = "The policy publication authority issues the signed receipt outside the configuration wizard.",
            ["CERBOS_PUBLICATION_REVISION"] = "The policy publication authority supplies the revision bound by its signed receipt.",
            ["CERBOS_PUBLICATION_SIGNATURE_BASE64"] = "The policy publication authority signs the receipt; Configurator does not establish that authority.",
            ["CERBOS__PLAINTEXT_MODE"] = "The API binder accepts this fallback for the emitted CERBOS_PLAINTEXT_MODE.",
            ["CERBOS__USE_POLICY_SCOPE"] = "The API binder accepts this fallback for the emitted CERBOS_USE_POLICY_SCOPE.",
            ["CERBOS__USE_TLS"] = "The API binder accepts this fallback for the emitted CERBOS_USE_TLS.",
            ["CONTROL_PLANE_ENABLED"] = "The API binder accepts this fallback for the emitted CONTROL_PLANE_MANAGED_MODE.",
            ["DATABASE_DATABASE"] = "The API binder resolves this to the same database name as the emitted DATABASE_NAME.",
            ["DATABASE_USERNAME"] = "The API binder accepts this fallback for the emitted DATABASE_RUNTIME_USERNAME.",
            ["DATABASE_PASSWORD"] = "The API binder accepts this fallback for the emitted DATABASE_RUNTIME_PASSWORD; do not duplicate the runtime credential.",
            ["DATABASE_SERVER_FLAVOR"] = "PrimaryDatabaseConfiguration selects the matching flavor from DATABASE_PROVIDER and refuses a contradictory explicit flavor.",
            ["DOTNET_SYSTEM_IO_DISABLEFILEWATCHING"] = "AppHost passes this .NET development-host file watcher override to its child processes.",
            ["DOTNET_USE_POLLING_FILE_WATCHER"] = "AppHost passes this .NET development-host file watcher override to its child processes.",
            ["EFFECTIVEHOSTAUTHORITY__INSTANCEHOSTS__0"] = "The API Compose anchor uses this to admit an infrastructure host name, which must match the installed ingress rather than a configured public URL.",
            ["EFFECTIVEHOSTAUTHORITY__SUBDOMAINBASEDOMAINS__0"] = "The API Compose anchor uses this to admit tenant host suffixes; the DNS owner must provision the matching routing boundary.",
            ["FORWARDEDHEADERSTRUST__FORWARDLIMIT"] = "Compose API ingress trust is managed with the actual reverse proxy chain, not inferred from a public URL.",
            ["FORWARDEDHEADERSTRUST__KNOWNNETWORKS__0"] = "Compose API ingress trust is bound to the operator-managed proxy CIDR.",
            ["FORWARDEDHEADERSTRUST__KNOWNPROXIES__0"] = "Compose API ingress trust is bound to the operator-managed proxy address.",
            ["FORWARDEDHEADERSTRUST__TRUSTLOOPBACKPROXY"] = "Compose API loopback proxy trust depends on the deployed ingress, not the application sign-in topology.",
            ["ERASURE_DATABASE_PROVIDER"] = "PrivacyErasureAuthorityDatabaseConfiguration fixes relational authorities to PostgreSql; Compose already pins it and discrete direct-host inputs infer it.",
            ["GOOGLE_CLIENT_SECRET"] = "Retained secret registry identity for retirement; the consumer masks it.",
            ["ISLAMU_TEST_PROFILE"] = "Owned integration-test profile, not a deployment choice.",
            ["ISLAMU_TEST_REPLACEMENT_PASSWORD"] = "Owned integration-test replacement credential.",
            ["ISLAMU_TEST_ROOT"] = "Owned integration-test filesystem root.",
            ["ISLAMU_TEST_RUN_ID"] = "Owned integration-test run identity.",
            ["ISLAMU_ASPIRE_MODE"] = "AppHost selects the local orchestration graph before launching Event; it is not an Event runtime artifact setting.",
            ["ISLAMU_SETUP_ENCRYPTION"] = "SecretDefinitionRegistry admits this setup enrollment target only through Infisical, not environment credential injection.",
            ["ISLAMU_SETUP_SIGNING"] = "SecretDefinitionRegistry admits this setup enrollment target only through Infisical, not environment credential injection.",
            ["KEYCLOAKLIFECYCLEEMAIL__ALLOWLOCALURLS"] = "Keycloak lifecycle email documents this as a local-development escape hatch that must remain disabled in public deployments.",
            ["MAILPIT_MAX_MESSAGES"] = "AppHost configures the message retention cap of its local SMTP capture container.",
            ["MAILPIT_TAG"] = "AppHost selects the image version of its local SMTP capture container.",
            ["MCP__ENABLED"] = "The API binder accepts this fallback for the emitted MCP_ENABLED.",
            ["MCP__ENABLE_LEGACY_SSE"] = "The API binder accepts this fallback for the emitted MCP_ENABLE_LEGACY_SSE.",
            ["MCP__ENDPOINT_PATH"] = "The API binder accepts this fallback for the emitted MCP_ENDPOINT_PATH.",
            ["MCP__STATELESS"] = "The API binder accepts this fallback for the emitted MCP_STATELESS.",
            ["MODERATION_MEASUREMENT_SIGNING_PRIVATE_KEY_PEM"] = "The owned moderation measurement launcher provisions this signing key for Development and Testing only.",
            ["MODERATION_RECOGNITION_KEYRING"] = "The moderation authority manages readable generations and retirement floors independently of configuration export; the wizard must not recreate or rotate this ring.",
            ["MODERATION__MEASUREMENTTESTDATABASE__DATABASE"] = "The moderation measurement launcher selects a separate test database; this is not the deployed Event database.",
            ["MODERATION__MEASUREMENTTESTDATABASE__HOST"] = "The moderation measurement launcher selects the host of its separately provisioned test database.",
            ["MODERATION__MEASUREMENTTESTDATABASE__PASSWORD"] = "The moderation measurement launcher acquires its separate test database credential independently.",
            ["MODERATION__MEASUREMENTTESTDATABASE__PORT"] = "The moderation measurement launcher selects the port of its separate test database.",
            ["MODERATION__MEASUREMENTTESTDATABASE__PROVIDER"] = "The moderation measurement launcher selects the provider being measured.",
            ["MODERATION__MEASUREMENTTESTDATABASE__SCHEMA"] = "The moderation measurement launcher selects its test schema independently of the deployed schema.",
            ["MODERATION__MEASUREMENTTESTDATABASE__SERVERFLAVOR"] = "The moderation measurement launcher selects the flavor of the server being measured.",
            ["MODERATION__MEASUREMENTTESTDATABASE__SERVERVERSION"] = "The moderation measurement launcher selects the version of the server being measured.",
            ["MODERATION__MEASUREMENTTESTDATABASE__TLSMODE"] = "The moderation measurement launcher connects to its own test database under the selected TLS mode.",
            ["MODERATION__MEASUREMENTTESTDATABASE__TRUSTSERVERCERTIFICATE"] = "The moderation measurement launcher uses trust settings specific to its separate test database.",
            ["MODERATION__MEASUREMENTTESTDATABASE__USERNAME"] = "The moderation measurement launcher acquires its separate test database login independently.",
            ["MODERATION__RECONCILIATION__APIKEY"] = "The moderation maintenance installer provisions a persisted credential binding for the qualified execution tenant.",
            ["MODERATION__RECONCILIATION__BATCHSIZE"] = "The moderation maintenance owner chooses a batch size for the separately qualified reconciliation worker.",
            ["MODERATION__RECONCILIATION__ENABLED"] = "The moderation maintenance runbook enables reconciliation only after installing the service and its persisted credential binding.",
            ["MODERATION__RECONCILIATION__INITIALDELAYSECONDS"] = "The moderation maintenance owner schedules the separately qualified reconciliation worker.",
            ["MODERATION__RECONCILIATION__INTERVALSECONDS"] = "The moderation maintenance owner schedules the separately qualified reconciliation worker.",
            ["MODERATION__RECONCILIATION__TENANTID"] = "Reconciliation must use the execution tenant qualified by the moderation maintenance installer.",
            ["OPERATIONALENDPOINTS__ADDRESS"] = "The Compose API anchor binds the private operational listener; the infrastructure owner must select its interface.",
            ["OPERATIONALENDPOINTS__PORT"] = "The Compose API anchor binds the private operational listener; the infrastructure owner must coordinate the port and monitoring.",
            ["OSPREY_TAG"] = "AppHost selects the image version for its optional Osprey service container.",
            ["PAYMENTS_STRIPE_ALLOWED_CHECKOUT_HOST"] = "AppHost projects the checkout redirect trust pin for its hosting graph; it is not an authoritative public URL supplied by the configuration wizard.",
            ["PGADMIN_DEFAULT_PASSWORD"] = "AppHost passes the independently provisioned credential to its optional pgAdmin container, not to Event.",
            ["PRIVACY_ERASURE_AUTHORITY_BUSY_TIMEOUT_SECONDS"] = "The Compose embedded authority accepts this fallback for ERASURE_BUSY_TIMEOUT_SECONDS.",
            ["PRIVACY_ERASURE_AUTHORITY_DATABASE"] = "The Compose authority and migrator accept this fallback for ERASURE_DATABASE_NAME.",
            ["PRIVACY_ERASURE_AUTHORITY_EMBEDDED_PATH"] = "The Compose embedded authority accepts this fallback for ERASURE_EMBEDDED_PATH.",
            ["PRIVACY_ERASURE_AUTHORITY_HOST"] = "The Compose authority and migrator accept this fallback for ERASURE_DATABASE_HOST.",
            ["PRIVACY_ERASURE_AUTHORITY_MIGRATOR_PASSWORD"] = "The Compose migrator accepts this fallback for ERASURE_DATABASE_MIGRATOR_PASSWORD; do not emit the credential twice.",
            ["PRIVACY_ERASURE_AUTHORITY_MIGRATOR_USERNAME"] = "The Compose migrator accepts this fallback for ERASURE_DATABASE_MIGRATOR_USERNAME.",
            ["PRIVACY_ERASURE_AUTHORITY_PORT"] = "The Compose authority and migrator accept this fallback for ERASURE_DATABASE_PORT.",
            ["PRIVACY_ERASURE_AUTHORITY_RUNTIME_PASSWORD"] = "The Compose authority accepts this fallback for ERASURE_DATABASE_RUNTIME_PASSWORD; do not emit the credential twice.",
            ["PRIVACY_ERASURE_AUTHORITY_RUNTIME_USERNAME"] = "The Compose authority accepts this fallback for ERASURE_DATABASE_RUNTIME_USERNAME.",
            ["PRIVACY_ERASURE_AUTHORITY_TLS_MODE"] = "The Compose authority and migrator accept this fallback for ERASURE_DATABASE_TLS_MODE.",
            ["PRIVACY_ERASURE_AUTHORITY_TRUST_SERVER_CERTIFICATE"] = "The Compose authority and migrator accept this fallback for ERASURE_DATABASE_TRUST_SERVER_CERTIFICATE.",
            ["PRIVACY_ERASURE_AUTHORITY_WRITER_REPLICA_COUNT"] = "The Compose embedded authority accepts this fallback for ERASURE_WRITER_REPLICA_COUNT.",
            ["SMTP_HOST"] = "The API binder resolves this fallback to the same SMTP host as MAIL_SMTP_HOST.",
            ["SMTP_PORT"] = "The API binder resolves this fallback to the same SMTP port as MAIL_SMTP_PORT.",
            ["SMTP_SECURITY"] = "The API binder resolves this fallback to the same SMTP encryption setting as MAIL_SMTP_ENCRYPTION.",
            ["SMTP_FROM_ADDRESS"] = "The API binder resolves this fallback to the same sender address as MAIL_SMTP_FROM_ADDRESS.",
            ["SMTP_FROM_NAME"] = "The API binder resolves this fallback to the same sender name as MAIL_SMTP_FROM_NAME.",
            ["SVIX_DB_NAME"] = "AppHost composes its Svix database and DSN; Compose uses the separately represented SVIX_DB_DATABASE input.",
            ["SVIX_DB_USER"] = "AppHost composes its Svix database login and DSN; Compose uses the separately represented SVIX_DB_USERNAME input.",
            ["WEBLATE_TAG"] = "AppHost selects the image version of its optional Weblate service container."
        };

    [Test]
    public async Task CanonicalDefinitionCoversLiveEventEnvironment()
    {
        var (live, emitted) = ReadContracts();
        var missing = FindUnmapped(live, emitted);
        var obsoleteExclusions = ExcludedEnvironmentKeys.Keys.Except(live).Order(StringComparer.Ordinal).ToArray();

        await Assert.That(string.Join('\n', missing.Select(key => $"Unmapped: {key}")
            .Concat(obsoleteExclusions.Select(key => $"Obsolete exclusion: {key}")))).IsEmpty();
    }

    [Test]
    public async Task AnAdditionalLiveBinderInputRequiresAnExplicitBindingOrExclusion()
    {
        var (live, emitted) = ReadContracts();
        const string additional = "EVENT_PARITY_REGRESSION_TEST_INPUT";
        const string binder = """configuration["EVENT_PARITY_REGRESSION_TEST_INPUT"]""";
        await Assert.That(FindUnmapped(live.Union(ReadFlatBinderKeys(binder)), emitted)
            .Except(FindUnmapped(live, emitted))).IsEquivalentTo(new[] { additional });
    }

    [Test]
    [Arguments("ANALYTICS_POSTHOG_HOST", "public")]
    [Arguments("ANALYTICS_POSTHOG_PUBLIC_KEY", "public")]
    [Arguments("STORAGE_S3_PUBLIC_ENDPOINT", "public")]
    [Arguments("STORAGE_S3_REGION", "public")]
    [Arguments("MAIL_SMTP_PORT", "public")]
    [Arguments("MAIL_SMTP_FROM_NAME", "public")]
    [Arguments("POSTGRESQL_PORT", "public")]
    [Arguments("STORAGE_S3_SECRET_ACCESS_KEY", "secret")]
    [Arguments("MAIL_SMTP_PASSWORD", "secret")]
    [Arguments("POSTGRESQL_PASSWORD", "secret")]
    [Arguments("ATPROTO_SESSION_ENCRYPTION_KEYRING", "secret")]
    public async Task EnvironmentBindingsDistinguishPublicSettingsFromCredentials(
        string environmentKey, string sensitivity)
    {
        await Assert.That(SecretDefinitionRegistry.All.Values.Any(
            secret => secret.DefaultEnvironmentVariableName == environmentKey)).IsTrue();
        using var definition = JsonDocument.Parse(await File.ReadAllBytesAsync(
            ContextSystemHelpers.RepoPath("configurator", "definitions", "islamu-event", "definition.json")));
        JsonElement root = definition.RootElement;
        var bindings = root.GetProperty("artifacts").EnumerateArray()
            .Where(artifact => artifact.GetProperty("format").GetString() == "dotenv")
            .Select(artifact => artifact.GetProperty("projection").GetProperty("members"))
            .Where(members => members.TryGetProperty(environmentKey, out _))
            .Select(members => members.GetProperty(environmentKey)).ToArray();
        await Assert.That(bindings.Length).IsGreaterThan(0);
        foreach (var binding in bindings)
        {
            string path = binding.GetProperty("reference").GetProperty("path").GetString()!;
            var field = root.GetProperty("configuration");
            foreach (string part in path.Split('/').Skip(1))
                field = field.GetProperty("properties").GetProperty(part);
            await Assert.That(field.GetProperty("x-configurator").GetProperty("sensitivity").GetString())
                .IsEqualTo(sensitivity).Because(environmentKey);
        }
    }

    private static (HashSet<string> Live, HashSet<string> Emitted) ReadContracts()
    {
        string directory = ContextSystemHelpers.RepoPath("configurator", "definitions", "islamu-event");
        using var definition = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "definition.json")));
        var emitted = definition.RootElement.GetProperty("artifacts").EnumerateArray()
            .Where(artifact => artifact.GetProperty("format").GetString() == "dotenv")
            .SelectMany(artifact => artifact.GetProperty("projection").GetProperty("members").EnumerateObject())
            .Select(member => member.Name).ToHashSet(StringComparer.Ordinal);

        var live = SecretDefinitionRegistry.All.Values.Select(definition => definition.DefaultEnvironmentVariableName)
            .OfType<string>().Where(key => FlatKey().IsMatch(key)).ToHashSet(StringComparer.Ordinal);
        live.UnionWith(DotenvAssignment().Matches(File.ReadAllText(ContextSystemHelpers.RepoPath(".env.example")))
            .Select(match => match.Groups["key"].Value));
        using var composeFile = File.OpenText(ContextSystemHelpers.RepoPath("docker-compose.yml"));
        var compose = new YamlStream();
        compose.Load(composeFile);
        var visited = new HashSet<YamlNode>(ReferenceEqualityComparer.Instance);
        live.UnionWith(ComposeInputs(compose.Documents.Single().RootNode, visited));
        foreach (var path in FlatBinderPaths)
            live.UnionWith(ReadFlatBinderKeys(File.ReadAllText(ContextSystemHelpers.RepoPath(path))));
        return (live, emitted);
    }

    private static IEnumerable<string> ComposeInputs(YamlNode node, HashSet<YamlNode> visited)
    {
        if (!visited.Add(node))
            yield break;

        if (node is YamlScalarNode { Value: { } value })
        {
            foreach (Match match in ComposeReference().Matches(value))
                yield return match.Groups["key"].Value;
            yield break;
        }

        IEnumerable<YamlNode> children = node switch
        {
            YamlMappingNode map => map.Children.Values,
            YamlSequenceNode sequence => sequence.Children,
            _ => []
        };
        foreach (var child in children)
            foreach (var key in ComposeInputs(child, visited))
                yield return key;
    }

    private static IEnumerable<string> ReadFlatBinderKeys(string source)
    {
        string active = string.Join('\n', source.Split('\n')
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        return CSharpFlatKeyRead().Matches(active).Select(match => match.Groups["key"].Value)
            .Concat(CSharpBinderCall().Matches(active)
                .SelectMany(call => CSharpFlatKeyLiteral().Matches(call.Groups["args"].Value))
                .Select(match => match.Groups["key"].Value));
    }

    private static string[] FindUnmapped(IEnumerable<string> live, HashSet<string> emitted) =>
        live.Where(key => !ExcludedEnvironmentKeys.ContainsKey(key) && !emitted.Contains(key))
            .Order(StringComparer.Ordinal).ToArray();

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]*$")]
    private static partial Regex FlatKey();

    [GeneratedRegex(@"(?m)^[ \t]*(?:#[ \t]*)?(?<key>[A-Z][A-Z0-9_]*)=")]
    private static partial Regex DotenvAssignment();

    [GeneratedRegex(@"(?<!\$)\$\{(?<key>[A-Z][A-Z0-9_]*)(?=[:?+\-}])")]
    private static partial Regex ComposeReference();

    [GeneratedRegex("\"(?<key>[A-Z][A-Z0-9]*_[A-Z0-9_]+)\"")]
    private static partial Regex CSharpFlatKeyLiteral();

    [GeneratedRegex("""\b(?:config|configuration|ordinary|ordinaryConfiguration|runtimeConfiguration|testingInputs|Configuration)\s*\[\s*"(?<key>[A-Z][A-Z0-9_]+)"\s*\]""")]
    private static partial Regex CSharpFlatKeyRead();

    [GeneratedRegex(@"\b(?:ReadFirst|ConfiguredValue|GetEnvironmentVariable)\s*\((?<args>[^()]*)\)")]
    private static partial Regex CSharpBinderCall();
}
