using System.Text.Json;
using Explore.Application.DTOs.Instance;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.DTOs.Onboarding.Validators;

namespace Event.Application.UnitTests.DTOs.Onboarding;

public class AuthProviderConfigurationDtoValidatorTests
{
    [Test]
    [Arguments("local", false, true)]
    [Arguments("local", true, true)]
    [Arguments("none", true, true)]
    [Arguments("none", false, false)]
    [Arguments("atproto", true, false)]
    public async Task OrthogonalWireSettingsValidateWithoutALegacyPrimaryProvider(
        string authority, bool atprotoEnabled, bool expectedValid)
    {
        string payload = JsonSerializer.Serialize(new
        {
            CredentialAuthority = authority,
            AtprotoEnabled = atprotoEnabled,
            AtprotoPublicUrl = "https://events.example.test"
        }, JsonSerializerOptions.Web);

        var write = JsonSerializer.Deserialize<AuthProviderConfigurationWriteDto>(payload, JsonSerializerOptions.Web);
        await Assert.That(write).IsNotNull();
        var projected = JsonSerializer.Deserialize<AuthProviderConfigurationDto>(
            JsonSerializer.Serialize(write, JsonSerializerOptions.Web), JsonSerializerOptions.Web);
        await Assert.That(projected).IsNotNull();
        var result = await new AuthProviderConfigurationDtoValidator().ValidateAsync(projected!);
        await Assert.That(result.IsValid).IsEqualTo(expectedValid);
    }

    [Test]
    [Arguments("googleSsoEnabled", "true")]
    [Arguments("googleClientId", "\"retired-client\"")]
    [Arguments("lockGoogleSsoEnabled", "true")]
    [Arguments("googlePublicOnboardingPolicy", "1")]
    [Arguments("googlePublicSignupUrl", "\"https://identity.example.test/signup\"")]
    [Arguments("primaryProviderId", "4")]
    [Arguments("atprotoLoginEnabled", "true")]
    public async Task RetiredFieldsCannotEnterTheProviderWriteContract(string field, string value)
    {
        string payload = $"{{\"{field}\":{value}}}";

        await Assert.ThrowsAsync<JsonException>(() => Task.FromResult(
            JsonSerializer.Deserialize<AuthProviderConfigurationWriteDto>(payload, JsonSerializerOptions.Web)));
    }

    [Test]
    public async Task PublicProviderMetadataDoesNotAdvertiseRetiredGoogleConfiguration()
    {
        using var metadata = JsonDocument.Parse(
            JsonSerializer.Serialize(new AuthProviderConfigurationDto(), JsonSerializerOptions.Web));
        string[] retiredFields = ["googleSsoEnabled", "googleClientId", "googleClientSecretOwnership",
            "lockGoogleSsoEnabled", "googlePublicOnboardingPolicy", "googlePublicSignupUrl",
            "primaryProviderId", "primaryProviderCode", "primaryProviderName", "atprotoLoginEnabled"];

        foreach (string field in retiredFields)
            await Assert.That(metadata.RootElement.TryGetProperty(field, out _)).IsFalse();
    }

    [Test]
    [Arguments("local", false)]
    [Arguments("keycloak", false)]
    [Arguments("none", true)]
    public async Task RetiredGoogleInputCannotBeRevivedByCredentialOwnershipMetadata(
        string authority, bool atprotoEnabled)
    {
        string payload = JsonSerializer.Serialize(new
        {
            CredentialAuthority = authority,
            AtprotoEnabled = atprotoEnabled,
            GoogleSsoEnabled = true,
            GoogleClientSecretOwnership = new { Configured = true }
        }, JsonSerializerOptions.Web);

        await Assert.ThrowsAsync<JsonException>(() => Task.FromResult(
            JsonSerializer.Deserialize<AuthProviderConfigurationWriteDto>(payload, JsonSerializerOptions.Web)));
    }

    [Test]
    public async Task Validate_KeycloakWithoutSecretAndNoConfiguredSecret_IsInvalid()
    {
        var validator = new AuthProviderConfigurationDtoValidator();

        var result = await validator.ValidateAsync(CreateKeycloakConfiguration());

        await Assert.That(result.IsValid).IsFalse();
        await Assert.That(result.Errors.Any(error =>
            error.PropertyName == nameof(AuthProviderConfigurationDto.KeycloakClientSecretOwnership))).IsTrue();
    }

    [Test]
    public async Task Validate_KeycloakWithoutSecretAndConfiguredSecret_IsValid()
    {
        var current = CreateKeycloakConfiguration();
        current = current with
        {
            KeycloakClientSecretOwnership = current.KeycloakClientSecretOwnership with { Configured = true }
        };
        var validator = new AuthProviderConfigurationDtoValidator(current);

        var result = await validator.ValidateAsync(CreateKeycloakConfiguration());

        await Assert.That(result.IsValid).IsTrue();
    }

    [Test]
    public async Task Validate_KeycloakWithoutSecretForDifferentClient_IsInvalid()
    {
        var current = CreateKeycloakConfiguration();
        current = current with
        {
            KeycloakClientSecretOwnership = current.KeycloakClientSecretOwnership with { Configured = true }
        };
        var validator = new AuthProviderConfigurationDtoValidator(current);
        var requested = CreateKeycloakConfiguration();
        requested = requested with { KeycloakClientId = "replacement-client" };

        var result = await validator.ValidateAsync(requested);

        await Assert.That(result.IsValid).IsFalse();
        await Assert.That(result.Errors.Any(error =>
            error.PropertyName == nameof(AuthProviderConfigurationDto.KeycloakClientSecretOwnership))).IsTrue();
    }

    [Test]
    public async Task Validate_LocalAuthorityWithoutKeycloakMetadata_IsValid()
    {
        var configuration = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "local"
        };

        var result = await new AuthProviderConfigurationDtoValidator()
            .ValidateAsync(configuration);

        await Assert.That(result.IsValid).IsTrue();
    }

    [Test]
    public async Task Validate_NoAuthorityWithAtprotoEnabledAndPublicUrl_IsValid()
    {
        var configuration = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "none",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://events.example.test"
        };

        var result = await new AuthProviderConfigurationDtoValidator()
            .ValidateAsync(configuration);

        await Assert.That(result.IsValid).IsTrue();
    }

    [Test]
    public async Task Validate_NoAuthorityWithAtprotoDisabled_IsInvalid()
    {
        var configuration = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "none",
            AtprotoEnabled = false,
            AtprotoPublicUrl = "https://events.example.test"
        };

        var result = await new AuthProviderConfigurationDtoValidator()
            .ValidateAsync(configuration);

        await Assert.That(result.IsValid).IsFalse();
        await Assert.That(result.Errors.Any(error =>
            error.PropertyName == nameof(AuthProviderConfigurationDto.AtprotoEnabled))).IsTrue();
    }

    [Test]
    public async Task Validate_UnsupportedDirectGoogleAuthority_IsInvalid()
    {
        var configuration = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "google"
        };

        var result = await new AuthProviderConfigurationDtoValidator()
            .ValidateAsync(configuration);

        await Assert.That(result.IsValid).IsFalse();
        await Assert.That(result.Errors.Any(error =>
            error.PropertyName == nameof(AuthProviderConfigurationDto.CredentialAuthority))).IsTrue();
    }

    [Test]
    public async Task Validate_AtprotoCanCoexistWithLocalAuthority()
    {
        var configuration = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "local",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://events.example.test"
        };

        var result = await new AuthProviderConfigurationDtoValidator()
            .ValidateAsync(configuration);

        await Assert.That(result.IsValid).IsTrue();
    }

    private static AuthProviderConfigurationDto CreateKeycloakConfiguration()
    {
        return new AuthProviderConfigurationDto
        {
            CredentialAuthority = "keycloak",
            KeycloakAuthority = "https://id.example.test/realms/event",
            KeycloakClientId = "islamu-event-blazor"
        };
    }
}
