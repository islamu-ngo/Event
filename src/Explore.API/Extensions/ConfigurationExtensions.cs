namespace Explore.API.Extensions;

using Explore.Application.Configuration;
using Explore.Domain.Constants;
using Explore.Domain.Secrets;
using Explore.Persistence.Database;
using Explore.ServiceDefaults.Configuration;

public static class ConfigurationExtensions
{
    /// <summary>Awaits selected startup groups before publishing authoritative API mappings.</summary>
    public static async ValueTask AddPreparedApiConfigurationAsync(
        this IConfigurationBuilder configBuilder,
        Explore.ServiceDefaults.Secrets.SecretAuthorityAcquisition owner,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configBuilder);
        ArgumentNullException.ThrowIfNull(owner);
        var bootstrapConfiguration = configBuilder.Build();
        _ = PrivacyErasureDurabilityOptions.FromConfiguration(bootstrapConfiguration);
        var staged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string[] requiredRoots = Explore.ServiceDefaults.Secrets.SecretAcquisitionPolicy
            .Roots(Explore.ServiceDefaults.Secrets.SecretConsumerRole.Api)
            .Where(root => root is not ("/smtp" or "/analytics")).ToArray();
        IReadOnlyList<string>[] groups = [requiredRoots, ["/smtp"], ["/analytics"]];
        for (int index = 0; index < groups.Length; index++)
        {
            var prepared = await owner.PrepareConfigurationGroupAsync(groups[index], cancellationToken).ConfigureAwait(false);
            if (!prepared.IsSuccess)
            {
                if (prepared.Status == SecretKit.Core.SecretStatus.Absent)
                    continue;
                throw new InvalidOperationException("secret_api_configuration_unavailable");
            }
            foreach (var pair in prepared.Value)
            {
                if (!staged.TryAdd(pair.Key, pair.Value))
                    throw new InvalidOperationException("secret_api_configuration_collision");
            }
        }
        var authorityBuilder = new ConfigurationBuilder().AddInMemoryCollection(staged);
        PrivacyErasureAuthorityDatabaseConfiguration.ProjectDiscreteConfiguration(authorityBuilder);
        using var authority = (ConfigurationRoot)authorityBuilder.Build();
        _ = PrivacyErasureDurabilityOptions.FromConfiguration(authority);
        cancellationToken.ThrowIfCancellationRequested();
        ApplyMapping(configBuilder, authority, bootstrapConfiguration);
    }

    /// <summary>
    /// Maps Infisical secret names to .NET configuration keys.
    /// </summary>
    /// <remarks>
    /// Authoritative Infisical keys:
    ///   /database: DATABASE_PROVIDER, DATABASE_HOST, DATABASE_PORT, DATABASE_NAME, DATABASE_SCHEMA, etc.
    ///   /api:      DEPLOYMENT_MODE (single_tenant or multi_tenant)
    ///   /runtime/api/authentication/keycloak: KEYCLOAK_ENDPOINT, KEYCLOAK_REALM
    ///   /runtime/api/authorization/cerbos: CERBOS_GRPC_ENDPOINT, CERBOS_HTTP_ENDPOINT, CERBOS_USE_POLICY_SCOPE
    ///   /api|/mcp: MCP_ENABLED, MCP_ENDPOINT_PATH, MCP_STATELESS, MCP_ENABLE_LEGACY_SSE
    ///   /ai:       AI_ENDPOINT, AI_MODEL_ID, AI_PROVIDER
    ///   /storage:  STORAGE_S3_ENDPOINT, STORAGE_S3_BUCKET_NAME, STORAGE_S3_ACCESS_KEY_ID, etc.
    ///   /smtp:     MAIL_SMTP_HOST, MAIL_SMTP_PORT, MAIL_SMTP_USERNAME, MAIL_SMTP_PASSWORD, etc.
    ///   /api:      VAPID_PUBLIC_KEY, VAPID_PRIVATE_KEY, VAPID_SUBJECT
    /// </remarks>
    private static void ApplyMapping(IConfigurationBuilder configBuilder, IConfiguration config,
        IConfiguration runtimeConfiguration)
    {
        var rawRealm = config["KEYCLOAK_REALM"] ?? config["Keycloak:Realm"];
        var baseUrl = config["KEYCLOAK_ENDPOINT"];
        var explicitAuthority = config["Keycloak:Authority"];
        var rawKeycloakClientId = ReadFirst(
            config,
            "Keycloak:ClientId",
            "KEYCLOAK_CLIENT_ID");

        string? keycloakAuthority = null;
        if (!string.IsNullOrEmpty(explicitAuthority))
        {
            keycloakAuthority = explicitAuthority;
        }
        else if (!string.IsNullOrWhiteSpace(baseUrl) && !string.IsNullOrWhiteSpace(rawRealm))
        {
            keycloakAuthority = $"{baseUrl.TrimEnd('/')}/realms/{rawRealm}";
        }

        var metadataAddress = keycloakAuthority != null
            ? $"{keycloakAuthority}/.well-known/openid-configuration"
            : null;
        var keycloakClientId = !string.IsNullOrWhiteSpace(rawKeycloakClientId)
            ? rawKeycloakClientId
            : keycloakAuthority is null
                ? null
                : "islamu-event-blazor";
        // Preserve the operator's raw input (bare host:port or full URL). Normalization happens only
        // at gRPC channel creation time so we don't surface a misleading scheme back to the UI/storage.
        var cerbosGrpcEndpoint = ReadFirst(config, "Cerbos:GrpcEndpoint", "CERBOS_GRPC_ENDPOINT")?.Trim();
        var cerbosHttpEndpoint = ReadFirst(config, "Cerbos:HttpEndpoint", "CERBOS_HTTP_ENDPOINT")?.Trim();
        var cerbosUsePolicyScope = NormalizeBoolean(
            ReadFirst(
                config,
                "Cerbos:UsePolicyScope",
                "CERBOS_USE_POLICY_SCOPE",
                "CERBOS__USE_POLICY_SCOPE"));
        var cerbosUseTls = NormalizeBoolean(
            ReadFirst(
                config,
                "Cerbos:UseTls",
                "CERBOS_USE_TLS",
                "CERBOS__USE_TLS"));
        var cerbosPlaintextMode = NormalizeBoolean(
            ReadFirst(
                config,
                "Cerbos:PlaintextMode",
                "CERBOS_PLAINTEXT_MODE",
                "CERBOS__PLAINTEXT_MODE"));
        var authorizationProvider = ReadFirst(config, "Authorization:Provider", "AUTHORIZATION_PROVIDER")?.Trim();
        var deploymentMode = NormalizeDeploymentMode(config["DEPLOYMENT_MODE"]);
        var managedControlPlaneEnabled = NormalizeBoolean(ReadFirst(
            config,
            "CONTROL_PLANE_MANAGED_MODE",
            "CONTROL_PLANE_ENABLED",
            "ManagedControlPlane:Enabled"));
        var managedControlPlaneUrl = ReadFirst(
            config,
            "CONTROL_PLANE_URL",
            "ManagedControlPlane:ControlPlaneUrl");
        var managedInstanceId = ReadFirst(
            config,
            "CONTROL_PLANE_INSTANCE_ID",
            "ManagedControlPlane:ManagedInstanceId");
        var managedRegistrationToken = ReadFirst(
            config,
            "CONTROL_PLANE_REGISTRATION_TOKEN",
            "ManagedControlPlane:RegistrationToken");
        var managedRegistrationCredentials = ReadFirst(
            config,
            "CONTROL_PLANE_REGISTRATION_CREDENTIALS",
            "ManagedControlPlane:RegistrationCredentials");
        var managedMaximumTenantCount = ReadFirst(
            config,
            "CONTROL_PLANE_MAXIMUM_TENANT_COUNT",
            "ManagedControlPlane:MaximumTenantCount");
        var managedTenantAdministratorSignInUrl = ReadFirst(
            config,
            "CONTROL_PLANE_TENANT_ADMINISTRATOR_SIGN_IN_URL",
            "ManagedControlPlane:TenantAdministratorSignInUrl");
        var mcpEnabled = NormalizeBoolean(
            ReadFirst(
                config,
                "MCP_ENABLED",
                "MCP__ENABLED",
                "Api:McpEnabled",
                "Api:Mcp:Enabled")) ?? "true";
        var mcpEndpointPath = NormalizeMcpEndpointPath(
            ReadFirst(
                config,
                "MCP_ENDPOINT_PATH",
                "MCP__ENDPOINT_PATH",
                "Api:McpEndpointPath",
                "Api:Mcp:EndpointPath")) ?? "/mcp";
        var mcpStateless = NormalizeBoolean(
            ReadFirst(
                config,
                "MCP_STATELESS",
                "MCP__STATELESS",
                "Api:McpStateless",
                "Api:Mcp:Stateless")) ?? "true";
        var mcpEnableLegacySse = NormalizeBoolean(
            ReadFirst(
                config,
                "MCP_ENABLE_LEGACY_SSE",
                "MCP__ENABLE_LEGACY_SSE",
                "Api:McpEnableLegacySse",
                "Api:Mcp:EnableLegacySse")) ?? "true";
        var aiEndpointUrl = ReadFirst(config, "AI_ENDPOINT", "AI__ENDPOINT", "AiProvider:EndpointUrl");
        var aiModelId = ReadFirst(config, "AI_MODEL_ID", "AI__MODEL_ID", "AiProvider:ModelId");
        var aiProviderMasterCode = ReadFirst(config, "AI_PROVIDER", "AI__PROVIDER", "AiProvider:Provider")?.Trim().ToUpperInvariant().Replace('-', '_');
        var aiProviderId = MapProviderMasterCodeToId(aiProviderMasterCode);
        var aiProviderDefaultsAvailable = aiProviderMasterCode is "OPENAI" or "ANTHROPIC"
            ? !string.IsNullOrWhiteSpace(aiModelId)
            : !string.IsNullOrWhiteSpace(aiEndpointUrl) && !string.IsNullOrWhiteSpace(aiModelId);
        var smtpHost = ReadFirst(config, "MAIL_SMTP_HOST", "SMTP_HOST", "Smtp:Host");
        var smtpPort = ReadFirst(config, "MAIL_SMTP_PORT", "SMTP_PORT", "Smtp:Port");
        var smtpEncryption = ReadFirst(config, "MAIL_SMTP_ENCRYPTION", "SMTP_SECURITY", "Smtp:Encryption");
        var smtpFromAddress = ReadFirst(config, "MAIL_SMTP_FROM_ADDRESS", "SMTP_FROM_ADDRESS", "Smtp:FromAddress");
        var smtpFromName = ReadFirst(config, "MAIL_SMTP_FROM_NAME", "SMTP_FROM_NAME", "Smtp:FromName");
        var listmonkEnabled = NormalizeBoolean(ReadFirst(config, "LISTMONK_ENABLED", GovernanceSettingKeys.Integrations.Listmonk.Enabled));
        var listmonkInstanceUrl = ReadFirst(config, "LISTMONK_INSTANCE_URL", GovernanceSettingKeys.Integrations.Listmonk.InstanceUrl);
        var listmonkDefaultListId = ReadFirst(config, "LISTMONK_DEFAULT_LIST_ID", GovernanceSettingKeys.Integrations.Listmonk.DefaultListId);
        var listmonkPreconfirmSubscriptions = NormalizeBoolean(ReadFirst(config, "LISTMONK_PRECONFIRM_SUBSCRIPTIONS", GovernanceSettingKeys.Integrations.Listmonk.PreconfirmSubscriptions));
        var listmonkSyncOnRegistration = NormalizeBoolean(ReadFirst(config, "LISTMONK_SYNC_ON_REGISTRATION", GovernanceSettingKeys.Integrations.Listmonk.SyncOnRegistration));
        var listmonkApiUsername = ReadFirst(config, "LISTMONK_API_USERNAME", SecretDefinitionRegistry.Keys.Integrations.Listmonk.ApiUsername);
        var listmonkApiKey = ReadFirst(config, "LISTMONK_API_KEY", SecretDefinitionRegistry.Keys.Integrations.Listmonk.ApiKey);
        var vapidPublicKey = ReadFirst(config, "VAPID_PUBLIC_KEY", "WebPush:VapidPublicKey");
        var vapidPrivateKey = ReadFirst(config, "VAPID_PRIVATE_KEY", "WebPush:VapidPrivateKey");
        var vapidSubject = ReadFirst(config, "VAPID_SUBJECT", "WebPush:VapidSubject");
        var webPushEnabled = NormalizeBoolean(ReadFirst(config, "WEB_PUSH_ENABLED", "WebPush:Enabled"))
            ?? (!string.IsNullOrWhiteSpace(vapidPublicKey)
                && !string.IsNullOrWhiteSpace(vapidPrivateKey)
                && !string.IsNullOrWhiteSpace(vapidSubject)
                    ? "true"
                    : null);

        var mappedConfig = new Dictionary<string, string?>
        {
            ["SETUP_SECRET"] = config["SETUP_SECRET"],
            ["Keycloak:Realm"] = null,
            ["Keycloak:Authority"] = null,
            ["Keycloak:MetadataAddress"] = null,
            ["Keycloak:ClientId"] = null,
            ["Keycloak:ClientSecret"] = null,
            ["Authentication:Local:JwtKey"] = null,
            ["IdentityDatabase:Runtime:Password"] = null,
            ["IdentityDatabase:Migrator:Password"] = null,
            ["IdentityDatabase:LocalIdentityWriter:Password"] = null,
            ["IDENTITY_DATABASE_LOCAL_IDENTITY_WRITER_USERNAME"] = null,
            ["IDENTITY_DATABASE_LOCAL_IDENTITY_WRITER_PASSWORD"] = null,
            ["IDENTITY_DATABASE_SERVER_VERSION"] = null,
            ["Database:Provider"] = null,
            ["Database:Host"] = null,
            ["Database:Port"] = null,
            ["Database:Database"] = null,
            ["Database:Name"] = null,
            ["Database:Schema"] = null,
            ["Database:Runtime:Username"] = null,
            ["Database:Runtime:Password"] = null,
            ["DATABASE_GLOBAL_USERNAME"] = null,
            ["DATABASE_GLOBAL_PASSWORD"] = null,
            ["Database:Global:Username"] = null,
            ["Database:Global:Password"] = null,
            ["DATABASE_LOCAL_IDENTITY_WRITER_USERNAME"] = null,
            ["DATABASE_LOCAL_IDENTITY_WRITER_PASSWORD"] = null,
            ["Database:LocalIdentityWriter:Username"] = null,
            ["Database:LocalIdentityWriter:Password"] = null,
            ["DATABASE_INSTANCE_KEY_READ_USERNAME"] = null,
            ["DATABASE_INSTANCE_KEY_READ_PASSWORD"] = null,
            ["Database:InstanceKeyRead:Username"] = null,
            ["Database:InstanceKeyRead:Password"] = null,
            ["DATABASE_INSTANCE_KEY_WRITE_USERNAME"] = null,
            ["DATABASE_INSTANCE_KEY_WRITE_PASSWORD"] = null,
            ["Database:InstanceKeyWrite:Username"] = null,
            ["Database:InstanceKeyWrite:Password"] = null,
            ["DATABASE_INSTANCE_KEY_ISSUANCE_USERNAME"] = null,
            ["DATABASE_INSTANCE_KEY_ISSUANCE_PASSWORD"] = null,
            ["Database:InstanceKeyIssuance:Username"] = null,
            ["Database:InstanceKeyIssuance:Password"] = null,
            ["DATABASE_PLATFORM_KEY_REPORT_USERNAME"] = null,
            ["DATABASE_PLATFORM_KEY_REPORT_PASSWORD"] = null,
            ["Database:PlatformKeyReport:Username"] = null,
            ["Database:PlatformKeyReport:Password"] = null,
            ["DATABASE_EMAIL_POLICY_INSTANCE_MUTATION_USERNAME"] = null,
            ["DATABASE_EMAIL_POLICY_INSTANCE_MUTATION_PASSWORD"] = null,
            ["DATABASE_EMAIL_POLICY_TENANT_MUTATION_USERNAME"] = null,
            ["DATABASE_EMAIL_POLICY_TENANT_MUTATION_PASSWORD"] = null,
            ["DATABASE_TENANT_RETIREMENT_USERNAME"] = null,
            ["DATABASE_TENANT_RETIREMENT_PASSWORD"] = null,
            ["Database:TenantRetirement:Username"] = null,
            ["Database:TenantRetirement:Password"] = null,
            ["DATABASE_CONFIGURED_SETUP_USERNAME"] = null,
            ["DATABASE_EVENT_TAG_MUTATION_USERNAME"] = null,
            ["DATABASE_ATPROTO_SIGN_IN_USERNAME"] = null,
            ["DATABASE_ATPROTO_ENROLLMENT_USERNAME"] = null,
            ["DATABASE_CONFIGURED_SETUP_PASSWORD"] = null,
            ["DATABASE_EVENT_TAG_MUTATION_PASSWORD"] = null,
            ["DATABASE_ATPROTO_SIGN_IN_PASSWORD"] = null,
            ["DATABASE_ATPROTO_ENROLLMENT_PASSWORD"] = null,
            ["Database:ConfiguredSetup:Username"] = null,
            ["Database:EventTagMutation:Username"] = null,
            ["Database:AtprotoSignIn:Username"] = null,
            ["Database:AtprotoEnrollment:Username"] = null,
            ["Database:ConfiguredSetup:Password"] = null,
            ["Database:EventTagMutation:Password"] = null,
            ["Database:AtprotoSignIn:Password"] = null,
            ["Database:AtprotoEnrollment:Password"] = null,
            ["Database:Migrator:Username"] = null,
            ["Database:Migrator:Password"] = null,
            ["Database:TlsMode"] = null,
            ["Database:TrustServerCertificate"] = null,
            ["Database:ServerFlavor"] = null,
            ["Database:ServerVersion"] = null,
            ["Database:Erasure:Provider"] = null,
            ["Database:Erasure:Host"] = null,
            ["Database:Erasure:Port"] = null,
            ["Database:Erasure:Database"] = null,
            ["Database:Erasure:Name"] = null,
            ["Database:Erasure:Runtime:Username"] = null,
            ["Database:Erasure:Runtime:Password"] = null,
            ["Database:Erasure:Migrator:Username"] = null,
            ["Database:Erasure:Migrator:Password"] = null,
            ["Database:Erasure:TlsMode"] = null,
            ["Database:Erasure:TrustServerCertificate"] = null,
            ["PrivacyErasureAuthorityDatabase:Provider"] = null,
            ["PrivacyErasureAuthorityDatabase:Host"] = null,
            ["PrivacyErasureAuthorityDatabase:Port"] = null,
            ["PrivacyErasureAuthorityDatabase:Database"] = null,
            ["PrivacyErasureAuthorityDatabase:Runtime:Username"] = null,
            ["PrivacyErasureAuthorityDatabase:Runtime:Password"] = null,
            ["PrivacyErasureAuthorityDatabase:Migrator:Username"] = null,
            ["PrivacyErasureAuthorityDatabase:Migrator:Password"] = null,
            ["PrivacyErasureAuthorityDatabase:TlsMode"] = null,
            ["PrivacyErasureAuthorityDatabase:TrustServerCertificate"] = null,
            ["ManagedControlPlane:RegistrationToken"] = null,
            ["ManagedControlPlane:RegistrationCredentials"] = null,
            ["AiProvider:ApiKey"] = null,
            [SecretDefinitionRegistry.Keys.Integrations.Listmonk.ApiUsername] = null,
            [SecretDefinitionRegistry.Keys.Integrations.Listmonk.ApiKey] = null,
            ["WebPush:VapidPublicKey"] = null,
            ["WebPush:VapidPrivateKey"] = null,
            ["WebPush:VapidSubject"] = null,
        };

        static void TrySet(IDictionary<string, string?> dict, IConfiguration root, string key, string? value)
        {
            if (root[key] is not null)
            {
                dict[key] = root[key];
                return;
            }

            if (string.IsNullOrWhiteSpace(value))
                return;
            dict[key] = value;
        }

        static void TrySetCollection(
            IDictionary<string, string?> dict,
            IConfiguration root,
            string key,
            string? value)
        {
            if (string.IsNullOrWhiteSpace(value)
                || root.GetSection(key).GetChildren().Any())
            {
                return;
            }

            string[] values = value.Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToArray();
            for (var index = 0; index < values.Length; index++)
            {
                dict[$"{key}:{index}"] = values[index];
            }
        }

        // Keycloak
        TrySet(mappedConfig, config, "Keycloak:Realm", rawRealm);
        TrySet(mappedConfig, config, "Keycloak:Authority", keycloakAuthority);
        TrySet(mappedConfig, config, "Keycloak:MetadataAddress", metadataAddress);
        TrySet(mappedConfig, config, "Keycloak:ClientId", keycloakClientId);
        TrySet(mappedConfig, config, "Keycloak:Audience",
            AuthenticationDeploymentOptions.GetKeycloakAudience(runtimeConfiguration));
        var permittedClients = config.GetSection("Keycloak:PermittedClients").GetChildren().ToArray();
        if (permittedClients.Length != 0)
        {
            foreach (var previous in runtimeConfiguration.GetSection("Keycloak:PermittedClients").GetChildren())
                mappedConfig[previous.Path] = null;
            foreach (var client in permittedClients)
                mappedConfig[client.Path] = client.Value;
        }
        TrySet(mappedConfig, config, "Keycloak:RequireHttpsMetadata", "true");

        TrySet(mappedConfig, config, "Smtp:Host", smtpHost);
        TrySet(mappedConfig, config, "Smtp:Port", smtpPort);
        TrySet(mappedConfig, config, "Smtp:Encryption", smtpEncryption);
        TrySet(mappedConfig, config, "Smtp:FromAddress", smtpFromAddress);
        TrySet(mappedConfig, config, "Smtp:FromName", smtpFromName);

        TrySet(mappedConfig, config, GovernanceSettingKeys.Integrations.Listmonk.Enabled, listmonkEnabled);
        TrySet(mappedConfig, config, GovernanceSettingKeys.Integrations.Listmonk.InstanceUrl, listmonkInstanceUrl);
        TrySet(mappedConfig, config, GovernanceSettingKeys.Integrations.Listmonk.DefaultListId, listmonkDefaultListId);
        TrySet(mappedConfig, config, GovernanceSettingKeys.Integrations.Listmonk.PreconfirmSubscriptions, listmonkPreconfirmSubscriptions);
        TrySet(mappedConfig, config, GovernanceSettingKeys.Integrations.Listmonk.SyncOnRegistration, listmonkSyncOnRegistration);
        TrySet(mappedConfig, config, SecretDefinitionRegistry.Keys.Integrations.Listmonk.ApiUsername, listmonkApiUsername);
        TrySet(mappedConfig, config, SecretDefinitionRegistry.Keys.Integrations.Listmonk.ApiKey, listmonkApiKey);

        TrySet(mappedConfig, config, "WebPush:Enabled", webPushEnabled);
        TrySet(mappedConfig, config, "WebPush:VapidPublicKey", vapidPublicKey);
        TrySet(mappedConfig, config, "WebPush:VapidPrivateKey", vapidPrivateKey);
        TrySet(mappedConfig, config, "WebPush:VapidSubject", vapidSubject);

        // Primary Database (agnostic /database or DATABASE_* in Infisical)
        var dbName = ReadFirst(config, "DATABASE_NAME", "DATABASE_DATABASE", "Database:Name", "Database:Database");
        TrySet(mappedConfig, config, "Database:Provider", ReadFirst(config, "DATABASE_PROVIDER", "Database:Provider"));
        TrySet(mappedConfig, config, "Database:Host", ReadFirst(config, "DATABASE_HOST", "Database:Host"));
        TrySet(mappedConfig, config, "Database:Port", ReadFirst(config, "DATABASE_PORT", "Database:Port"));
        TrySet(mappedConfig, config, "Database:Database", dbName);
        TrySet(mappedConfig, config, "Database:Name", dbName);
        TrySet(mappedConfig, config, "Database:Schema", ReadFirst(config, "DATABASE_SCHEMA", "Database:Schema"));
        TrySet(mappedConfig, config, "Database:Runtime:Username", ReadFirst(config, "DATABASE_RUNTIME_USERNAME", "Database:Runtime:Username", "DATABASE_USERNAME", "Database:Username"));
        TrySet(mappedConfig, config, "Database:Runtime:Password", ReadFirst(config, "DATABASE_RUNTIME_PASSWORD", "Database:Runtime:Password", "DATABASE_PASSWORD", "Database:Password"));
        TrySet(mappedConfig, config, "Database:Global:Username", ReadFirst(config, "DATABASE_GLOBAL_USERNAME", "Database:Global:Username"));
        TrySet(mappedConfig, config, "Database:Global:Password", ReadFirst(config, "DATABASE_GLOBAL_PASSWORD", "Database:Global:Password"));
        mappedConfig["Database:LocalIdentityWriter:Username"] = config["Database:LocalIdentityWriter:Username"] ?? config["DATABASE_LOCAL_IDENTITY_WRITER_USERNAME"];
        mappedConfig["Database:LocalIdentityWriter:Password"] = config["Database:LocalIdentityWriter:Password"] ?? config["DATABASE_LOCAL_IDENTITY_WRITER_PASSWORD"];
        TrySet(mappedConfig, config, "Database:InstanceKeyRead:Username", config["DATABASE_INSTANCE_KEY_READ_USERNAME"] ?? config["Database:InstanceKeyRead:Username"]);
        TrySet(mappedConfig, config, "Database:InstanceKeyRead:Password", config["DATABASE_INSTANCE_KEY_READ_PASSWORD"] ?? config["Database:InstanceKeyRead:Password"]);
        TrySet(mappedConfig, config, "Database:InstanceKeyWrite:Username", config["DATABASE_INSTANCE_KEY_WRITE_USERNAME"] ?? config["Database:InstanceKeyWrite:Username"]);
        TrySet(mappedConfig, config, "Database:InstanceKeyWrite:Password", config["DATABASE_INSTANCE_KEY_WRITE_PASSWORD"] ?? config["Database:InstanceKeyWrite:Password"]);
        TrySet(mappedConfig, config, "Database:InstanceKeyIssuance:Username", config["DATABASE_INSTANCE_KEY_ISSUANCE_USERNAME"] ?? config["Database:InstanceKeyIssuance:Username"]);
        TrySet(mappedConfig, config, "Database:InstanceKeyIssuance:Password", config["DATABASE_INSTANCE_KEY_ISSUANCE_PASSWORD"] ?? config["Database:InstanceKeyIssuance:Password"]);
        TrySet(mappedConfig, config, "Database:PlatformKeyReport:Username", config["DATABASE_PLATFORM_KEY_REPORT_USERNAME"] ?? config["Database:PlatformKeyReport:Username"]);
        TrySet(mappedConfig, config, "Database:PlatformKeyReport:Password", config["DATABASE_PLATFORM_KEY_REPORT_PASSWORD"] ?? config["Database:PlatformKeyReport:Password"]);
        mappedConfig["Database:EmailPolicyInstanceMutation:Username"] = config["Database:EmailPolicyInstanceMutation:Username"] ?? config["DATABASE_EMAIL_POLICY_INSTANCE_MUTATION_USERNAME"];
        mappedConfig["Database:EmailPolicyInstanceMutation:Password"] = config["Database:EmailPolicyInstanceMutation:Password"] ?? config["DATABASE_EMAIL_POLICY_INSTANCE_MUTATION_PASSWORD"];
        mappedConfig["Database:EmailPolicyTenantMutation:Username"] = config["Database:EmailPolicyTenantMutation:Username"] ?? config["DATABASE_EMAIL_POLICY_TENANT_MUTATION_USERNAME"];
        mappedConfig["Database:EmailPolicyTenantMutation:Password"] = config["Database:EmailPolicyTenantMutation:Password"] ?? config["DATABASE_EMAIL_POLICY_TENANT_MUTATION_PASSWORD"];
        mappedConfig["Database:TenantRetirement:Username"] = config["Database:TenantRetirement:Username"] ?? config["DATABASE_TENANT_RETIREMENT_USERNAME"];
        mappedConfig["Database:TenantRetirement:Password"] = config["Database:TenantRetirement:Password"] ?? config["DATABASE_TENANT_RETIREMENT_PASSWORD"];
        mappedConfig["Database:ConfiguredSetup:Username"] = config["Database:ConfiguredSetup:Username"] ?? config["DATABASE_CONFIGURED_SETUP_USERNAME"];
        mappedConfig["Database:EventTagMutation:Username"] = config["Database:EventTagMutation:Username"] ?? config["DATABASE_EVENT_TAG_MUTATION_USERNAME"];
        mappedConfig["Database:AtprotoSignIn:Username"] = config["Database:AtprotoSignIn:Username"] ?? config["DATABASE_ATPROTO_SIGN_IN_USERNAME"];
        mappedConfig["Database:AtprotoEnrollment:Username"] = config["Database:AtprotoEnrollment:Username"] ?? config["DATABASE_ATPROTO_ENROLLMENT_USERNAME"];
        mappedConfig["Database:ConfiguredSetup:Password"] = config["Database:ConfiguredSetup:Password"] ?? config["DATABASE_CONFIGURED_SETUP_PASSWORD"];
        mappedConfig["Database:EventTagMutation:Password"] = config["Database:EventTagMutation:Password"] ?? config["DATABASE_EVENT_TAG_MUTATION_PASSWORD"];
        mappedConfig["Database:AtprotoSignIn:Password"] = config["Database:AtprotoSignIn:Password"] ?? config["DATABASE_ATPROTO_SIGN_IN_PASSWORD"];
        mappedConfig["Database:AtprotoEnrollment:Password"] = config["Database:AtprotoEnrollment:Password"] ?? config["DATABASE_ATPROTO_ENROLLMENT_PASSWORD"];
        TrySet(mappedConfig, config, "Database:Migrator:Username", ReadFirst(config, "DATABASE_MIGRATOR_USERNAME", "Database:Migrator:Username"));
        TrySet(mappedConfig, config, "Database:Migrator:Password", ReadFirst(config, "DATABASE_MIGRATOR_PASSWORD", "Database:Migrator:Password"));
        TrySet(mappedConfig, config, "Database:TlsMode", ReadFirst(config, "DATABASE_TLS_MODE", "Database:TlsMode"));
        TrySet(mappedConfig, config, "Database:TrustServerCertificate", NormalizeBoolean(ReadFirst(config, "DATABASE_TRUST_SERVER_CERTIFICATE", "Database:TrustServerCertificate")));
        TrySet(mappedConfig, config, "Database:ServerFlavor", ReadFirst(config, "DATABASE_SERVER_FLAVOR", "Database:ServerFlavor"));
        TrySet(mappedConfig, config, "Database:ServerVersion", ReadFirst(config, "DATABASE_SERVER_VERSION", "Database:ServerVersion"));

        // Privacy Erasure Authority Database (/database/erasure)
        var erasureDbName = ReadFirst(config, "ERASURE_DATABASE_NAME", "Database:Erasure:Name", "Database:Erasure:Database");
        TrySet(mappedConfig, config, "Database:Erasure:Provider", ReadFirst(config, "ERASURE_DATABASE_PROVIDER", "Database:Erasure:Provider"));
        TrySet(mappedConfig, config, "Database:Erasure:Host", ReadFirst(config, "ERASURE_DATABASE_HOST", "Database:Erasure:Host"));
        TrySet(mappedConfig, config, "Database:Erasure:Port", ReadFirst(config, "ERASURE_DATABASE_PORT", "Database:Erasure:Port"));
        TrySet(mappedConfig, config, "Database:Erasure:Database", erasureDbName);
        TrySet(mappedConfig, config, "Database:Erasure:Name", erasureDbName);
        TrySet(mappedConfig, config, "Database:Erasure:Runtime:Username", ReadFirst(config, "ERASURE_DATABASE_RUNTIME_USERNAME", "Database:Erasure:Runtime:Username"));
        TrySet(mappedConfig, config, "Database:Erasure:Runtime:Password", ReadFirst(config, "ERASURE_DATABASE_RUNTIME_PASSWORD", "Database:Erasure:Runtime:Password"));
        TrySet(mappedConfig, config, "Database:Erasure:Migrator:Username", ReadFirst(config, "ERASURE_DATABASE_MIGRATOR_USERNAME", "Database:Erasure:Migrator:Username"));
        TrySet(mappedConfig, config, "Database:Erasure:Migrator:Password", ReadFirst(config, "ERASURE_DATABASE_MIGRATOR_PASSWORD", "Database:Erasure:Migrator:Password"));
        TrySet(mappedConfig, config, "Database:Erasure:TlsMode", ReadFirst(config, "ERASURE_DATABASE_TLS_MODE", "Database:Erasure:TlsMode"));
        TrySet(mappedConfig, config, "Database:Erasure:TrustServerCertificate", NormalizeBoolean(ReadFirst(config, "ERASURE_DATABASE_TRUST_SERVER_CERTIFICATE", "Database:Erasure:TrustServerCertificate")));
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Provider", config["PrivacyErasureAuthorityDatabase:Provider"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Host", config["PrivacyErasureAuthorityDatabase:Host"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Port", config["PrivacyErasureAuthorityDatabase:Port"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Database", config["PrivacyErasureAuthorityDatabase:Database"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Runtime:Username", config["PrivacyErasureAuthorityDatabase:Runtime:Username"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Runtime:Password", config["PrivacyErasureAuthorityDatabase:Runtime:Password"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Migrator:Username", config["PrivacyErasureAuthorityDatabase:Migrator:Username"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:Migrator:Password", config["PrivacyErasureAuthorityDatabase:Migrator:Password"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:TlsMode", config["PrivacyErasureAuthorityDatabase:TlsMode"]);
        TrySet(mappedConfig, config, "PrivacyErasureAuthorityDatabase:TrustServerCertificate", config["PrivacyErasureAuthorityDatabase:TrustServerCertificate"]);

        // Cerbos
        if (!string.IsNullOrWhiteSpace(cerbosGrpcEndpoint))
        {
            mappedConfig["Cerbos:GrpcEndpoint"] = cerbosGrpcEndpoint;
        }
        if (!string.IsNullOrWhiteSpace(cerbosHttpEndpoint))
        {
            mappedConfig["Cerbos:HttpEndpoint"] = cerbosHttpEndpoint;
            mappedConfig["Cerbos:AdminApi:Endpoints:0"] = cerbosHttpEndpoint;
        }
        TrySet(mappedConfig, config, "Cerbos:UsePolicyScope", cerbosUsePolicyScope);
        TrySet(mappedConfig, config, "Cerbos:UseTls", cerbosUseTls);
        TrySet(mappedConfig, config, "Cerbos:PlaintextMode", cerbosPlaintextMode);
        TrySet(mappedConfig, config, "Authorization:Provider", authorizationProvider);

        TrySet(mappedConfig, runtimeConfiguration, "Atproto:PublicUrl",
            AuthenticationDeploymentOptions.GetAtprotoPublicUrl(runtimeConfiguration));
        mappedConfig["Authentication:Local:JwtKey"] =
            config["Authentication:Local:JwtKey"] ?? config["AUTHENTICATION_LOCAL_JWT_KEY"];
        TrySet(mappedConfig, config, "Authentication:Local:LockoutThreshold",
            ReadFirst(config, "Authentication:Local:LockoutThreshold", "AUTHENTICATION_LOCAL_LOCKOUT_THRESHOLD"));
        TrySet(mappedConfig, config, "Authentication:Local:LockoutDurationMinutes",
            ReadFirst(config, "Authentication:Local:LockoutDurationMinutes", "AUTHENTICATION_LOCAL_LOCKOUT_DURATION_MINUTES"));
        TrySet(mappedConfig, config, "Authentication:Local:PasswordBlocklistPath",
            ReadFirst(config, "Authentication:Local:PasswordBlocklistPath", "AUTHENTICATION_LOCAL_PASSWORD_BLOCKLIST_PATH"));
        TrySet(mappedConfig, config, "Authentication:Local:PasswordBlocklistSha256",
            ReadFirst(config, "Authentication:Local:PasswordBlocklistSha256", "AUTHENTICATION_LOCAL_PASSWORD_BLOCKLIST_SHA256"));
        TrySet(mappedConfig, config, "Authentication:Local:PasswordHashIterations",
            ReadFirst(config, "Authentication:Local:PasswordHashIterations", "AUTHENTICATION_LOCAL_PASSWORD_HASH_ITERATIONS"));
        TrySet(mappedConfig, config, "IdentityDatabase:Topology",
            ReadFirst(config, "IdentityDatabase:Topology", "IDENTITY_DATABASE_TOPOLOGY"));
        TrySet(mappedConfig, config, "IdentityDatabase:Provider",
            ReadFirst(config, "IdentityDatabase:Provider", "IDENTITY_DATABASE_PROVIDER"));
        TrySet(mappedConfig, config, "IdentityDatabase:Host",
            ReadFirst(config, "IdentityDatabase:Host", "IDENTITY_DATABASE_HOST"));
        TrySet(mappedConfig, config, "IdentityDatabase:Port",
            ReadFirst(config, "IdentityDatabase:Port", "IDENTITY_DATABASE_PORT"));
        TrySet(mappedConfig, config, "IdentityDatabase:Name",
            ReadFirst(config, "IdentityDatabase:Name", "IDENTITY_DATABASE_NAME"));
        TrySet(mappedConfig, config, "IdentityDatabase:Schema",
            ReadFirst(config, "IdentityDatabase:Schema", "IDENTITY_DATABASE_SCHEMA"));
        mappedConfig["IdentityDatabase:ServerVersion"] =
            config["IdentityDatabase:ServerVersion"] ?? config["IDENTITY_DATABASE_SERVER_VERSION"];
        TrySet(mappedConfig, config, "IdentityDatabase:TlsMode",
            ReadFirst(config, "IdentityDatabase:TlsMode", "IDENTITY_DATABASE_TLS_MODE"));
        TrySet(mappedConfig, config, "IdentityDatabase:TrustServerCertificate",
            NormalizeBoolean(ReadFirst(
                config,
                "IdentityDatabase:TrustServerCertificate",
                "IDENTITY_DATABASE_TRUST_SERVER_CERTIFICATE")));
        mappedConfig["IdentityDatabase:Runtime:Username"] =
            config["IdentityDatabase:Runtime:Username"] ?? config["IDENTITY_DATABASE_RUNTIME_USERNAME"];
        mappedConfig["IdentityDatabase:Runtime:Password"] =
            config["IdentityDatabase:Runtime:Password"] ?? config["IDENTITY_DATABASE_RUNTIME_PASSWORD"];
        mappedConfig["IdentityDatabase:Migrator:Username"] =
            config["IdentityDatabase:Migrator:Username"] ?? config["IDENTITY_DATABASE_MIGRATOR_USERNAME"];
        mappedConfig["IdentityDatabase:Migrator:Password"] =
            config["IdentityDatabase:Migrator:Password"] ?? config["IDENTITY_DATABASE_MIGRATOR_PASSWORD"];
        mappedConfig["IdentityDatabase:LocalIdentityWriter:Username"] =
            config["IdentityDatabase:LocalIdentityWriter:Username"] ?? config["IDENTITY_DATABASE_LOCAL_IDENTITY_WRITER_USERNAME"];
        mappedConfig["IdentityDatabase:LocalIdentityWriter:Password"] =
            config["IdentityDatabase:LocalIdentityWriter:Password"] ?? config["IDENTITY_DATABASE_LOCAL_IDENTITY_WRITER_PASSWORD"];

        // Deployment
        TrySet(mappedConfig, config, "Deployment:Mode", deploymentMode);
        TrySet(mappedConfig, config, "PrivacyErasure:Authority:Topology",
            ReadFirst(config, "PrivacyErasure:Authority:Topology", "ERASURE_DATABASE_TOPOLOGY"));
        TrySet(mappedConfig, config, "ManagedControlPlane:Enabled", managedControlPlaneEnabled);
        TrySet(mappedConfig, config, "ManagedControlPlane:ControlPlaneUrl", managedControlPlaneUrl);
        TrySet(mappedConfig, config, "ManagedControlPlane:ManagedInstanceId", managedInstanceId);
        TrySet(mappedConfig, config, "ManagedControlPlane:RegistrationToken", managedRegistrationToken);
        TrySet(mappedConfig, config, "ManagedControlPlane:RegistrationCredentials", managedRegistrationCredentials);
        TrySet(mappedConfig, config, "ManagedControlPlane:MaximumTenantCount", managedMaximumTenantCount);
        TrySet(mappedConfig, config, "ManagedControlPlane:TenantAdministratorSignInUrl", managedTenantAdministratorSignInUrl);

        // Optional server-side address geocoding.
        TrySet(mappedConfig, config, "Geocoding:Provider",
            ReadFirst(config, "GEOCODING_PROVIDER", "Geocoding:Provider"));
        TrySet(mappedConfig, config, "Geocoding:Endpoint",
            ReadFirst(config, "GEOCODING_ENDPOINT", "Geocoding:Endpoint"));
        TrySet(mappedConfig, config, "Geocoding:Language",
            ReadFirst(config, "GEOCODING_LANGUAGE", "Geocoding:Language"));
        TrySetCollection(mappedConfig, config, "Geocoding:CountryCodes",
            ReadFirst(config, "GEOCODING_COUNTRY_CODES"));
        TrySet(mappedConfig, config, "Geocoding:DatasetVersion",
            ReadFirst(config, "GEOCODING_DATASET_VERSION", "Geocoding:DatasetVersion"));
        TrySet(mappedConfig, config, "Geocoding:MaximumResults",
            ReadFirst(config, "GEOCODING_MAXIMUM_RESULTS", "Geocoding:MaximumResults"));
        TrySet(mappedConfig, config, "Geocoding:MaximumResponseBytes",
            ReadFirst(config, "GEOCODING_MAXIMUM_RESPONSE_BYTES", "Geocoding:MaximumResponseBytes"));
        TrySet(mappedConfig, config, "Geocoding:TotalTimeoutMilliseconds",
            ReadFirst(config, "GEOCODING_TOTAL_TIMEOUT_MILLISECONDS", "Geocoding:TotalTimeoutMilliseconds"));
        TrySet(mappedConfig, config, "Geocoding:MaximumRetryCount",
            ReadFirst(config, "GEOCODING_MAXIMUM_RETRY_COUNT", "Geocoding:MaximumRetryCount"));
        TrySetCollection(mappedConfig, config, "Geocoding:RetryDelaysMilliseconds",
            ReadFirst(config, "GEOCODING_RETRY_DELAYS_MILLISECONDS"));
        TrySet(mappedConfig, config, "Geocoding:ReadinessTimeoutMilliseconds",
            ReadFirst(config, "GEOCODING_READINESS_TIMEOUT_MILLISECONDS", "Geocoding:ReadinessTimeoutMilliseconds"));
        TrySet(mappedConfig, config, "Geocoding:SelectionLifetimeSeconds",
            ReadFirst(config, "GEOCODING_SELECTION_LIFETIME_SECONDS", "Geocoding:SelectionLifetimeSeconds"));

        // MCP
        TrySet(mappedConfig, config, "Mcp:Enabled", mcpEnabled);
        TrySet(mappedConfig, config, "Mcp:EndpointPath", mcpEndpointPath);
        TrySet(mappedConfig, config, "Mcp:Stateless", mcpStateless);
        TrySet(mappedConfig, config, "Mcp:EnableLegacySse", mcpEnableLegacySse);

        // AI deployment metadata selects a credential reference, never secret material.
        TrySet(mappedConfig, config, "AiProvider:EndpointUrl", aiEndpointUrl);
        TrySet(mappedConfig, config, "AiProvider:ModelId", aiModelId);
        TrySet(mappedConfig, config, "AiProvider:CredentialScope",
            ReadFirst(config, "AI_CREDENTIAL_SCOPE", "AiProvider:CredentialScope")
                ?? (aiProviderMasterCode is "OPENAI" or "ANTHROPIC"
                    || aiProviderMasterCode == "AZURE_OPENAI"
                        && !string.Equals(config["AiProvider:AzureCredentialMode"], "default-azure-credential", StringComparison.OrdinalIgnoreCase)
                    ? "instance" : "none"));
        if (aiProviderDefaultsAvailable)
        {
            TrySet(mappedConfig, config, "AiProvider:Enabled", "true");
            TrySet(mappedConfig, config, "AiProvider:Provider", aiProviderId ?? "3");
        }

        // Instance Operator Identity (/api/operator-identity, /api/operatoridentity, or flat /api)
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:OperatorId",
            ReadFirst(config, "Instance:OperatorIdentity:OperatorId", "INSTANCE__OPERATORIDENTITY__OPERATORID"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:PublicName",
            ReadFirst(config, "Instance:OperatorIdentity:PublicName", "INSTANCE__OPERATORIDENTITY__PUBLICNAME"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:LegalName",
            ReadFirst(config, "Instance:OperatorIdentity:LegalName", "INSTANCE__OPERATORIDENTITY__LEGALNAME"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:IsOfficialInstance",
            NormalizeBoolean(ReadFirst(config, "Instance:OperatorIdentity:IsOfficialInstance", "INSTANCE__OPERATORIDENTITY__ISOFFICIALINSTANCE")));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:OfficialOrigin",
            ReadFirst(config, "Instance:OperatorIdentity:OfficialOrigin", "INSTANCE__OPERATORIDENTITY__OFFICIALORIGIN"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:OperatorKindCode",
            ReadFirst(config, "Instance:OperatorIdentity:OperatorKindCode", "INSTANCE__OPERATORIDENTITY__OPERATORKINDCODE"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:JurisdictionCountryCode",
            ReadFirst(config, "Instance:OperatorIdentity:JurisdictionCountryCode", "INSTANCE__OPERATORIDENTITY__JURISDICTIONCOUNTRYCODE"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:RegistrationIdentifier",
            ReadFirst(config, "Instance:OperatorIdentity:RegistrationIdentifier", "INSTANCE__OPERATORIDENTITY__REGISTRATIONIDENTIFIER"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:PublicContactEmail",
            ReadFirst(config, "Instance:OperatorIdentity:PublicContactEmail", "INSTANCE__OPERATORIDENTITY__PUBLICCONTACTEMAIL"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:WebsiteUrl",
            ReadFirst(config, "Instance:OperatorIdentity:WebsiteUrl", "INSTANCE__OPERATORIDENTITY__WEBSITEURL"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:LegalNoticeUrl",
            ReadFirst(config, "Instance:OperatorIdentity:LegalNoticeUrl", "INSTANCE__OPERATORIDENTITY__LEGALNOTICEURL"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:TermsUrl",
            ReadFirst(config, "Instance:OperatorIdentity:TermsUrl", "INSTANCE__OPERATORIDENTITY__TERMSURL"));
        TrySet(mappedConfig, config, "Instance:OperatorIdentity:PrivacyUrl",
            ReadFirst(config, "Instance:OperatorIdentity:PrivacyUrl", "INSTANCE__OPERATORIDENTITY__PRIVACYURL"));

        // Instance Bootstrap (/api/bootstrap, /api/instance-bootstrap, or flat /api)
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_MODE",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_MODE", "Instance:Bootstrap:Mode"));
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_ADMIN_PROVIDER",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_ADMIN_PROVIDER", "Instance:Bootstrap:AdminProvider"));
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_ADMIN_SUBJECT",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_ADMIN_SUBJECT", "Instance:Bootstrap:AdminSubject"));
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_BINDING_GENERATION",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_BINDING_GENERATION", "Instance:Bootstrap:BindingGeneration"));
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_ADMIN_EMAIL",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_ADMIN_EMAIL", "Instance:Bootstrap:AdminEmail"));
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_ADMIN_FIRST_NAME",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_ADMIN_FIRST_NAME", "Instance:Bootstrap:AdminFirstName"));
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_ADMIN_LAST_NAME",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_ADMIN_LAST_NAME", "Instance:Bootstrap:AdminLastName"));
        TrySet(mappedConfig, config, "INSTANCE_BOOTSTRAP_LOCAL_PASSWORD",
            ReadFirst(config, "INSTANCE_BOOTSTRAP_LOCAL_PASSWORD", "Instance:Bootstrap:LocalPassword"));

        // Modular Infisical rate-limit keys must reach the same section consumed by the API policies.
        foreach (var pair in config.GetSection("RateLimiting").AsEnumerable())
            mappedConfig[pair.Key] = pair.Value;

        configBuilder.AddInMemoryCollection(mappedConfig);
    }

    private static string? NormalizeDeploymentMode(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var normalized = rawValue.Trim()
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        return normalized.Equals("MultiTenant", StringComparison.OrdinalIgnoreCase)
            ? "MultiTenant"
            : normalized.Equals("SingleTenant", StringComparison.OrdinalIgnoreCase)
                ? "SingleTenant"
                : null;
    }

    private static string? ReadFirst(IConfiguration config, params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = config[key];
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private static string? NormalizeBoolean(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var value = rawValue.Trim();
        if (bool.TryParse(value, out var result))
        {
            return result ? "true" : "false";
        }

        return value.ToLowerInvariant() switch
        {
            "1" or "yes" or "on" => "true",
            "0" or "no" or "off" => "false",
            _ => null
        };
    }

    private static string? MapProviderMasterCodeToId(string? masterCode) => masterCode switch
    {
        "NONE" => "1",
        "FAKE" => "2",
        "OPENAI_COMPATIBLE" => "3",
        "ANTHROPIC_COMPATIBLE" => "4",
        "OPENAI" => "5",
        "AZURE_OPENAI" => "6",
        "ANTHROPIC" => "7",
        _ => null
    };

    private static string? NormalizeMcpEndpointPath(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var path = rawValue.Trim();

        return path.StartsWith('/')
            ? path
            : $"/{path}";
    }
}
