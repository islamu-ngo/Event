using Explore.Blazor.Configuration;
using Explore.Blazor.Extensions;
using Explore.ServiceDefaults.Secrets;
using Microsoft.Extensions.Configuration;

namespace Explore.Blazor.IntegrationTests.Configuration;

[NotInParallel]
public sealed class SecretKitHostAdmissionTests
{
    [Test]
    public async Task ConflictingAuthoritiesCannotReachBffComposition()
    {
        await using var host = new BffSecretPreparationTestHost();
        host.Builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SECRET_PROVIDER"] = "Infisical"
        });

        Func<Task> prepare = () => host.PrepareLocalAsync();

        var failure = await Assert.That(prepare).Throws<InvalidOperationException>();
        await Assert.That(failure!.Message).IsEqualTo("secret_authority_selection_conflict");
        await Assert.That(host.LoginAttempt.Receipt).IsNull();
        await host.AssertNothingPublished();
    }

    [Test]
    [Arguments("GOOGLE_CLIENT_ID")]
    [Arguments("GOOGLE_CLIENT_SECRET")]
    public async Task RetiredGoogleCredentialsCannotPublishMaterialOrAcquisitionEvidence(string retiredKey)
    {
        var values = new Dictionary<string, string?>
        {
            ["GOOGLE_CLIENT_ID"] = Guid.NewGuid().ToString("N"),
            ["GOOGLE_CLIENT_SECRET"] = Guid.NewGuid().ToString("N")
        };
        values.Remove(retiredKey);
        using var authority = (ConfigurationRoot)new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        await using var owner = SecretAuthorityAcquisition.OpenLocal(
            new(SecretAuthorityKind.Environment, "Testing", SecretConsumerRole.Bff), authority);
        var builder = new ConfigurationBuilder().AddInMemoryCollection(values);
        var receipts = new AuthenticationCredentialAcquisitionReceipts();

        await builder.AddPreparedBffConfigurationAsync(owner, receipts);

        using var configuration = (ConfigurationRoot)builder.Build();
        await Assert.That(configuration["Google:ClientId"]).IsNull();
        await Assert.That(configuration["Google:ClientSecret"]).IsNull();
        await Assert.That(configuration["GOOGLE_CLIENT_ID"]).IsNull();
        await Assert.That(configuration["GOOGLE_CLIENT_SECRET"]).IsNull();
        await Assert.That(receipts.Snapshot()).IsEmpty();
    }

    [Test]
    [Arguments("KEYCLOAK_ENDPOINT")]
    [Arguments("KEYCLOAK_REALM")]
    [Arguments("KEYCLOAK_CLIENT_ID")]
    public async Task CredentialBearingPartialKeycloakGroupCannotPublishMaterialOrAcquisitionEvidence(string missingKey)
    {
        var values = KeycloakValues();
        values.Remove(missingKey);
        await AssertGroupRejected(values);
    }

    [Test]
    [Arguments("KEYCLOAK_BLAZOR_CLIENT_SECRET")]
    [Arguments("ATPROTO_OAUTH_CLIENT_PRIVATE_JWKS")]
    public async Task WhitespaceCredentialCannotProduceAcquisitionEvidence(string key)
    {
        var values = KeycloakValues();
        values["ATPROTO_OAUTH_CLIENT_PRIVATE_JWKS"] = Guid.NewGuid().ToString("N");
        values[key] = " ";
        await AssertGroupRejected(values);
    }

    [Test]
    [Arguments("KEYCLOAK_BLAZOR_CLIENT_SECRET", "")]
    [Arguments("KEYCLOAK_BLAZOR_CLIENT_SECRET", "${UNRESOLVED}")]
    [Arguments("ATPROTO_OAUTH_CLIENT_PRIVATE_JWKS", "")]
    [Arguments("ATPROTO_OAUTH_CLIENT_PRIVATE_JWKS", "${UNRESOLVED}")]
    public async Task InvalidCredentialCannotProduceAcquisitionEvidence(string key, string value)
    {
        var values = KeycloakValues();
        values["ATPROTO_OAUTH_CLIENT_PRIVATE_JWKS"] = Guid.NewGuid().ToString("N");
        values[key] = value;
        await AssertGroupRejected(values);
    }

    [Test]
    [Arguments("KEYCLOAK_ENDPOINT", " ")]
    [Arguments("KEYCLOAK_REALM", "${UNRESOLVED}")]
    public async Task InvalidMetadataCannotBecomeOptionalCredentialAbsence(string key, string value)
    {
        var values = KeycloakValues();
        values.Remove("KEYCLOAK_BLAZOR_CLIENT_SECRET");
        values[key] = value;
        await AssertGroupRejected(values);
    }

    [Test]
    public async Task LaterGroupFailureCannotPublishEarlierCompleteGroupOrReceipts()
    {
        var values = KeycloakValues();
        values["ATPROTO_OAUTH_CLIENT_PRIVATE_JWKS"] = "${UNRESOLVED}";
        await AssertGroupRejected(values);
    }

    [Test]
    public async Task EntirelyAbsentFrontendGroupsRemainAbsentWithRealDataProtectionPreparation()
    {
        await using var host = new BffSecretPreparationTestHost();
        await host.PrepareLocalAsync();

        await Assert.That(host.Receipts.Snapshot()).IsEmpty();
        await Assert.That(host.Builder.Configuration["Keycloak:ClientSecret"]).IsNull();
        await Assert.That(host.Builder.Configuration["Google:ClientSecret"]).IsNull();
        await Assert.That(host.Builder.Services.Single(descriptor =>
            descriptor.ServiceType == typeof(SecretAuthorityAcquisition)).ImplementationInstance)
            .IsSameReferenceAs(host.Owner);
    }

    private static async Task AssertGroupRejected(Dictionary<string, string?> values)
    {
        using var authority = (ConfigurationRoot)new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        await using var owner = SecretAuthorityAcquisition.OpenLocal(
            new(SecretAuthorityKind.Environment, "Testing", SecretConsumerRole.Bff), authority);
        var builder = new ConfigurationBuilder();
        var receipts = new AuthenticationCredentialAcquisitionReceipts();

        Func<Task> prepare = async () => await builder.AddPreparedBffConfigurationAsync(owner, receipts);

        var failure = await Assert.That(prepare).Throws<InvalidOperationException>();
        await Assert.That(failure!.Message).IsEqualTo("bff_secret_authority_unavailable");
        using var configuration = (ConfigurationRoot)builder.Build();
        await Assert.That(configuration.AsEnumerable().Any(pair => pair.Value is not null)).IsFalse();
        await Assert.That(receipts.Snapshot()).IsEmpty();
    }

    private static Dictionary<string, string?> KeycloakValues() => new()
    {
        ["KEYCLOAK_ENDPOINT"] = "https://identity.example.test",
        ["KEYCLOAK_REALM"] = "operators",
        ["KEYCLOAK_CLIENT_ID"] = Guid.NewGuid().ToString("N"),
        ["KEYCLOAK_BLAZOR_CLIENT_SECRET"] = Guid.NewGuid().ToString("N")
    };
}
