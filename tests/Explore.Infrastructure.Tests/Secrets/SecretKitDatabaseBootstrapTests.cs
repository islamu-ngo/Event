using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Identity;
using Explore.Persistence.Privacy.ErasureAuthority;
using Explore.ServiceDefaults.Secrets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Explore.Infrastructure.Tests.Secrets;

public sealed class SecretKitDatabaseBootstrapTests
{
    [Test]
    [Arguments("DataProtection")]
    [Arguments("ExternalErasure")]
    [Arguments("CoLocatedErasure")]
    [Arguments("Application")]
    [Arguments("Identity")]
    public async Task ExplicitModelOnlyFactoryCannotAcquireCredentialAuthority(string family)
    {
        string[] arguments =
        [
            "--DesignTime:ModelOnly=true",
            "--DOTNET_ENVIRONMENT=Testing",
            "--Database:Provider=PostgreSql",
            "--IdentityDatabase:Provider=PostgreSql",
            "--IdentityDatabase:Schema=islamu_identity",
            "--SecretProvider:Provider=UnavailableForModelScaffolding"
        ];
        await using DbContext context = family switch
        {
            "DataProtection" => new DataProtectionKeyContextFactory().CreateDbContext(arguments),
            "ExternalErasure" => new PrivacyErasureAuthorityDbContextFactory().CreateDbContext(arguments),
            "Application" => new ExploreDbContextFactory().CreateDbContext(arguments),
            "Identity" => new ExternalIdentityDbContextFactory().CreateDbContext(arguments),
            _ => new CoLocatedPrivacyErasureAuthorityDbContextFactory().CreateDbContext(arguments)
        };

        await Assert.That(context.Database.GetConnectionString()).IsNull();
        await Assert.That(context.Database.IsNpgsql()).IsTrue();
        await Assert.That(context.Model.GetEntityTypes().Any()).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MigrationAcquisitionUsesOnlySelectedAuthorityAndPreservesDedicatedRoles(bool flatAliases)
    {
        var roles = new Dictionary<string, string>
        {
            ["Runtime"] = "RUNTIME",
            ["Migrator"] = "MIGRATOR",
            ["Global"] = "GLOBAL",
            ["InstanceKeyRead"] = "INSTANCE_KEY_READ",
            ["InstanceKeyWrite"] = "INSTANCE_KEY_WRITE",
            ["InstanceKeyIssuance"] = "INSTANCE_KEY_ISSUANCE",
            ["PlatformKeyReport"] = "PLATFORM_KEY_REPORT",
            ["EmailPolicyInstanceMutation"] = "EMAIL_POLICY_INSTANCE_MUTATION",
            ["EmailPolicyTenantMutation"] = "EMAIL_POLICY_TENANT_MUTATION",
            ["LocalIdentityWriter"] = "LOCAL_IDENTITY_WRITER",
            ["TenantRetirement"] = "TENANT_RETIREMENT",
            ["EventTagMutation"] = "EVENT_TAG_MUTATION",
            ["AtprotoSignIn"] = "ATPROTO_SIGN_IN",
            ["AtprotoEnrollment"] = "ATPROTO_ENROLLMENT",
            ["ConfiguredSetup"] = "CONFIGURED_SETUP"
        };
        var usernames = roles.ToDictionary(pair => pair.Key, _ => Guid.NewGuid().ToString("N"));
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Sqlite",
            ["Database:Name"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db")
        };
        foreach (var role in roles)
            values[flatAliases ? $"DATABASE_{role.Value}_USERNAME" : $"Database:{role.Key}:Username"]
                = usernames[role.Key];
        values[flatAliases ? "DATABASE_EVENT_TAG_MUTATION_PASSWORD" : "Database:EventTagMutation:Password"]
            = Guid.NewGuid().ToString("N");
        values[flatAliases ? "DATABASE_ATPROTO_SIGN_IN_PASSWORD" : "Database:AtprotoSignIn:Password"]
            = Guid.NewGuid().ToString("N");
        values[flatAliases ? "DATABASE_ATPROTO_ENROLLMENT_PASSWORD" : "Database:AtprotoEnrollment:Password"]
            = Guid.NewGuid().ToString("N");
        values[flatAliases ? "DATABASE_CONFIGURED_SETUP_PASSWORD" : "Database:ConfiguredSetup:Password"]
            = Guid.NewGuid().ToString("N");
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["SecretProvider:Provider"] = "Environment",
                ["Database:Provider"] = "PostgreSql",
                ["Database:Migrator:Password"] = Guid.NewGuid().ToString("N")
            }).Build();

        await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
            bootstrap, "Testing", ["/database"], testingAuthority: selected);

        await Assert.That(acquisition.Configuration["Database:Provider"]).IsEqualTo("Sqlite");
        await Assert.That(acquisition.Configuration["Database:Migrator:Password"]).IsNull();
        await Assert.That(acquisition.Configuration["Database:EventTagMutation:Password"]).IsNull();
        await Assert.That(acquisition.Configuration["Database:AtprotoSignIn:Password"]).IsNull();
        await Assert.That(acquisition.Configuration["Database:AtprotoEnrollment:Password"]).IsNull();
        await Assert.That(acquisition.Configuration["Database:ConfiguredSetup:Password"]).IsNull();
        foreach (string role in roles.Keys)
            await Assert.That(PrimaryDatabaseConfiguration.BindUsername(
                acquisition.Configuration, Enum.Parse<PrimaryDatabaseRole>(role)))
                .IsEqualTo(usernames[role]);
        IConfiguration overlaid = acquisition.ApplyTo(
            new ConfigurationBuilder().AddConfiguration(bootstrap)).Build();
        await Assert.That(overlaid["Database:Migrator:Password"]).IsNull();
        await Assert.That(overlaid["Database:EventTagMutation:Password"]).IsNull();
        await Assert.That(overlaid["Database:AtprotoSignIn:Password"]).IsNull();
        await Assert.That(overlaid["Database:AtprotoEnrollment:Password"]).IsNull();
        await Assert.That(overlaid["Database:ConfiguredSetup:Password"]).IsNull();
    }

    [Test]
    public async Task MigrationAcquisitionDoesNotRequireServerCredentialsForSqlite()
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SecretProvider:Provider"] = "Environment" }).Build();
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["DATABASE_PROVIDER"] = "Sqlite",
                ["DATABASE_NAME"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db")
            }).Build();
        await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
            bootstrap, "Testing", ["/database"], testingAuthority: selected);
        PrimaryDatabaseConnectionOptions options = PrimaryDatabaseConfiguration.BindMigrator(acquisition.Configuration);

        await Assert.That(options.Role).IsEqualTo(PrimaryDatabaseRole.Migrator);
        await Assert.That(options.Provider).IsEqualTo(PrimaryDatabaseProvider.Sqlite);
        await Assert.That(options.Username).IsNull();
        await Assert.That(options.Password).IsNull();
    }

    [Test]
    public async Task MigrationAcquisitionCannotSubstituteRawConnectionsForStructuredAuthority()
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SecretProvider:Provider"] = "Environment" }).Build();
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = Guid.NewGuid().ToString("N")
            }).Build();
        await Assert.That(async () =>
        {
            await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
                bootstrap, "Testing", ["/database"], testingAuthority: selected);
        }).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("DATABASE_LOCAL_IDENTITY_WRITER_PASSWORD")]
    [Arguments("Database__LocalIdentityWriter__Password")]
    [Arguments("IDENTITY_DATABASE_LOCAL_IDENTITY_WRITER_PASSWORD")]
    [Arguments("IdentityDatabase__LocalIdentityWriter__Password")]
    public async Task MigrationAcquisitionDoesNotAcquireMaskedServingWriterPassword(string inheritedName)
    {
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["DATABASE_PROVIDER"] = "Sqlite",
                ["DATABASE_NAME"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db")
            }).Build();
        var projected = new Dictionary<string, object>();
        RuntimeSecretEnvironment.Apply(projected, selected, [inheritedName],
            SecretConsumerRole.Migration, SecretAuthorityKind.Environment,
            [
                new("/database", "DATABASE_PROVIDER", "DATABASE_PROVIDER"),
                new("/database", "DATABASE_NAME", "DATABASE_NAME")
            ]);
        await Assert.That(projected[inheritedName]).IsEqualTo(string.Empty);
        IConfiguration authority = new ConfigurationBuilder().AddInMemoryCollection(
            projected.Select(pair => new KeyValuePair<string, string?>(
                pair.Key.Replace("__", ":", StringComparison.Ordinal), (string?)pair.Value))).Build();

        await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
            authority, "Testing", ["/database", "/database/identity"], testingAuthority: authority);

        await Assert.That(PrimaryDatabaseConfiguration.BindMigrator(acquisition.Configuration).Provider)
            .IsEqualTo(PrimaryDatabaseProvider.Sqlite);
        await Assert.That(acquisition.Configuration["Database:LocalIdentityWriter:Password"]).IsNull();
        await Assert.That(acquisition.Configuration["IdentityDatabase:LocalIdentityWriter:Password"]).IsNull();
        var lowerValues = new Dictionary<string, string?>
        {
            ["Database:LocalIdentityWriter:Password"] = Guid.NewGuid().ToString("N"),
            ["IdentityDatabase:LocalIdentityWriter:Password"] = Guid.NewGuid().ToString("N")
        };
        string inheritedKey = inheritedName.Replace("__", ":", StringComparison.Ordinal);
        lowerValues[inheritedKey] = Guid.NewGuid().ToString("N");
        IConfiguration overlaid = acquisition.ApplyTo(
            new ConfigurationBuilder().AddInMemoryCollection(lowerValues)).Build();
        await Assert.That(overlaid["Database:LocalIdentityWriter:Password"] is null).IsTrue();
        await Assert.That(overlaid["IdentityDatabase:LocalIdentityWriter:Password"] is null).IsTrue();
        await Assert.That(overlaid[inheritedKey] is null).IsTrue();
    }

    [Test]
    public async Task ExplicitEmptyRoleCredentialCannotActivateAnotherAlias()
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SecretProvider:Provider"] = "Environment" }).Build();
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Database:Migrator:Password"] = string.Empty,
                ["DATABASE_MIGRATOR_PASSWORD"] = Guid.NewGuid().ToString("N")
            }).Build();

        await Assert.That(async () =>
        {
            await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
                bootstrap, "Testing", ["/database"], testingAuthority: selected);
        }).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("Database:ServerFlavor")]
    [Arguments("DATABASE_SERVER_VERSION")]
    [Arguments("IdentityDatabase:Host")]
    [Arguments("Database:InstanceKeyRead:Username")]
    [Arguments("DATABASE_RUNTIME_PASSWORD")]
    [Arguments("DATABASE_MIGRATOR_PASSWORD")]
    public async Task MigrationAcquisitionTreatsABlankUnusedSettingAsUnset(string blankSetting)
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SecretProvider:Provider"] = "Environment" }).Build();
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["DATABASE_PROVIDER"] = "Sqlite",
                ["DATABASE_NAME"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db"),
                [blankSetting] = string.Empty
            }).Build();

        await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
            bootstrap, "Testing", ["/database", "/database/erasure", "/database/identity"],
            testingAuthority: selected);

        await Assert.That(PrimaryDatabaseConfiguration.BindMigrator(acquisition.Configuration).Provider)
            .IsEqualTo(PrimaryDatabaseProvider.Sqlite);
        var overlaid = acquisition.ApplyTo(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [blankSetting] = Guid.NewGuid().ToString("N") })).Build();
        await Assert.That(overlaid[blankSetting]).IsNull();
    }

    [Test]
    [Arguments("DATABASE_PROVIDER", "")]
    [Arguments("DATABASE_PROVIDER", "   ")]
    [Arguments("DATABASE_PROVIDER", "SqlServer")]
    [Arguments("Database:Database", "other.db")]
    [Arguments("DATABASE_DATABASE", "")]
    public async Task MigrationRejectsConflictingAliases(string alias, string value)
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SecretProvider:Provider"] = "Environment" }).Build();
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["DATABASE_NAME"] = "primary.db",
                [alias] = value
            }).Build();

        await Assert.That(async () =>
        {
            await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
                bootstrap, "Testing", ["/database"], testingAuthority: selected);
        }).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("PostgreSql")]
    [Arguments("SqlServer")]
    [Arguments("MariaDb")]
    [Arguments("MySql")]
    public async Task MigrationCannotRecoverBlankRequiredPasswordFromHost(string provider)
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["SecretProvider:Provider"] = "Environment",
                ["Database:Migrator:Password"] = Guid.NewGuid().ToString("N")
            }).Build();
        IConfiguration selected = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["DATABASE_PROVIDER"] = provider,
                ["Database:Provider"] = provider,
                ["DATABASE_HOST"] = "localhost",
                ["DATABASE_NAME"] = "migration",
                ["DATABASE_MIGRATOR_USERNAME"] = "migrator",
                ["DATABASE_MIGRATOR_PASSWORD"] = "  "
            }).Build();

        await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
            bootstrap, "Testing", ["/database"], testingAuthority: selected);
        var overlaid = acquisition.ApplyTo(new ConfigurationBuilder().AddConfiguration(bootstrap)).Build();
        await Assert.That(overlaid["Database:Migrator:Password"]).IsNull();
        var error = Assert.Throws<OptionsValidationException>(() => PrimaryDatabaseConfiguration.BindMigrator(overlaid));
        await Assert.That(error!.Failures).Contains($"{provider} requires Password.");
    }

    [Test]
    public async Task MigrationAcquisitionCannotUseServingConsumerRoots()
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SecretProvider:Provider"] = "Environment" }).Build();
        IConfiguration selected = new ConfigurationBuilder().Build();

        await Assert.That(async () =>
        {
            await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
                bootstrap, "Testing", ["/runtime/bff/oidc/keycloak"], testingAuthority: selected);
        }).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task MigrationAcquisitionRejectsProductionUserSecretsBeforeReading()
    {
        IConfiguration bootstrap = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SecretProvider:Provider"] = "UserSecrets" }).Build();

        await Assert.That(async () =>
        {
            await using var acquisition = await MigrationDatabaseAcquisition.OpenAsync(
                bootstrap, "Production", ["/database"]);
        }).Throws<InvalidOperationException>();
    }
}
