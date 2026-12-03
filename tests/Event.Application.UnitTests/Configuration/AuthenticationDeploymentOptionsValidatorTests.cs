using Explore.Application.Configuration;
using Explore.ServiceDefaults.Configuration;
using Microsoft.Extensions.Configuration;

namespace Event.Application.UnitTests.Configuration;

public sealed class AuthenticationDeploymentOptionsValidatorTests
{
    [Test]
    [Arguments(null, null, "local", false)]
    [Arguments("LOCAL", "true", "local", true)]
    [Arguments("keycloak", "false", "keycloak", false)]
    [Arguments("keycloak", "true", "keycloak", true)]
    [Arguments("none", "true", "none", true)]
    public async Task BindingKeepsCredentialAuthorityAndAtprotoIndependent(
        string? flatAuthority, string? flatEnabled, string authority, bool enabled)
    {
        var source = new Dictionary<string, string?>();
        if (flatAuthority is not null)
            source["AUTHENTICATION_CREDENTIAL_AUTHORITY"] = flatAuthority;
        if (flatEnabled is not null)
            source["AUTHENTICATION_ATPROTO_ENABLED"] = flatEnabled;
        var options = AuthenticationDeploymentOptions.BindFrom(
            new ConfigurationBuilder().AddInMemoryCollection(source).Build());

        await Assert.That(new AuthenticationDeploymentOptionsValidator().Validate(null, options).Succeeded).IsTrue();
        await Assert.That(options.AllowsSignIn("local")).IsEqualTo(authority == "local");
        await Assert.That(options.AllowsSignIn("keycloak")).IsEqualTo(authority == "keycloak");
        await Assert.That(options.AllowsSignIn("atproto")).IsEqualTo(enabled);
    }

    [Test]
    [Arguments("both", false)]
    [Arguments("atproto", true)]
    [Arguments("none", false)]
    [Arguments("local", null)]
    public async Task InvalidDeploymentAxesFailValidation(string authority, bool? enabled)
    {
        var options = new AuthenticationDeploymentOptions { CredentialAuthority = authority, AtprotoEnabled = enabled };
        await Assert.That(new AuthenticationDeploymentOptionsValidator().Validate(null, options).Failed).IsTrue();
    }

    [Test]
    public async Task LocalIdentitySecurityBoundsRejectUnsafeValues()
    {
        await Assert.That(LocalIdentityOptions.IsValid(new LocalIdentityOptions())).IsTrue();
        await Assert.That(LocalIdentityOptions.IsValid(new LocalIdentityOptions { LockoutThreshold = 0 })).IsFalse();
        await Assert.That(LocalIdentityOptions.IsValid(new LocalIdentityOptions { LockoutDurationMinutes = 0 })).IsFalse();
        await Assert.That(LocalIdentityOptions.IsValid(new LocalIdentityOptions { AccessTokenLifetimeMinutes = 61 })).IsFalse();
    }
}
