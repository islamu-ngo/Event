using System.Text.Json;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain;
using Explore.Domain.Enums;

namespace Event.Application.UnitTests.Features.InstanceOnboarding;

public sealed class AuthenticationProviderLockoutPolicyTests
{
    [Test]
    [Arguments("none", true, AuthenticationProviderKind.Local, false)]
    [Arguments("none", true, AuthenticationProviderKind.Atproto, true)]
    [Arguments("keycloak", true, AuthenticationProviderKind.Local, false)]
    [Arguments("keycloak", true, AuthenticationProviderKind.Keycloak, true)]
    [Arguments("keycloak", true, AuthenticationProviderKind.Atproto, true)]
    [Arguments("local", false, AuthenticationProviderKind.Atproto, false)]
    public async Task CurrentAdministratorKeepsAnExactBindingToAnEnabledAxis(
        string authority, bool atprotoEnabled, AuthenticationProviderKind binding, bool expected)
    {
        string payload = JsonSerializer.Serialize(new
        {
            CredentialAuthority = authority,
            AtprotoEnabled = atprotoEnabled
        }, JsonSerializerOptions.Web);
        var proposed = JsonSerializer.Deserialize<AuthProviderConfigurationDto>(payload, JsonSerializerOptions.Web)!;

        bool preservesAccess = AuthenticationProviderLockoutPolicy.PreservesCurrentAdministratorAccess(
            [Login(binding)], proposed);

        await Assert.That(preservesAccess).IsEqualTo(expected);
    }

    [Test]
    public async Task MissingProviderBindingsFailClosed()
    {
        bool result =
            AuthenticationProviderLockoutPolicy
                .PreservesCurrentAdministratorAccess(
                    [],
                    new AuthProviderConfigurationDto
                    {
                        CredentialAuthority = "local"
                    });

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task AtprotoOnlyPreservesExactAtprotoBinding()
    {
        bool result =
            AuthenticationProviderLockoutPolicy
                .PreservesCurrentAdministratorAccess(
                    [Login(AuthenticationProviderKind.Atproto)],
                    new AuthProviderConfigurationDto
                    {
                        CredentialAuthority = "none",
                        AtprotoEnabled = true
                    });

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task UnrelatedBindingCannotAuthorizeProviderSwitch()
    {
        bool result =
            AuthenticationProviderLockoutPolicy
                .PreservesCurrentAdministratorAccess(
                    [Login(AuthenticationProviderKind.Keycloak)],
                    new AuthProviderConfigurationDto
                    {
                        CredentialAuthority = "local"
                    });

        await Assert.That(result).IsFalse();
    }

    private static UserExternalLogin Login(
        AuthenticationProviderKind provider) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            UserId = Guid.CreateVersion7(),
            User = null!,
            AuthenticationProviderId = (int)provider,
            AuthenticationProvider = null!,
            ProviderKey = $"provider-{Guid.CreateVersion7():N}"
        };
}
