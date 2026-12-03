using Explore.Domain.Enums;
using Explore.Infrastructure.Authentication;
using Explore.ServiceDefaults.Configuration;
using Microsoft.Extensions.Options;

namespace Explore.Infrastructure.Tests.Authentication;

public sealed class RuntimeAuthenticationProviderDispatcherTests
{
    [Test]
    [Arguments("local", false, AuthenticationProviderKind.Local)]
    [Arguments("local", true, AuthenticationProviderKind.Local)]
    [Arguments("keycloak", false, AuthenticationProviderKind.Keycloak)]
    [Arguments("keycloak", true, AuthenticationProviderKind.Keycloak)]
    [Arguments("none", true, AuthenticationProviderKind.Atproto)]
    public async Task LegacyProviderInterfaceProjectsOnlyTheEnabledCredentialAuthority(
        string authority, bool atproto, AuthenticationProviderKind expected)
    {
        var dispatcher = new RuntimeAuthenticationProviderDispatcher(Options.Create(
            new AuthenticationDeploymentOptions { CredentialAuthority = authority, AtprotoEnabled = atproto }));

        await Assert.That(await dispatcher.GetActivePrimaryProviderAsync(CancellationToken.None)).IsEqualTo(expected);
    }

    [Test]
    public async Task DispatcherNeverFallsBackToLocalWhenNoProviderIsEnabled()
    {
        var dispatcher = new RuntimeAuthenticationProviderDispatcher(Options.Create(
            new AuthenticationDeploymentOptions { CredentialAuthority = "none", AtprotoEnabled = false }));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await dispatcher.GetActivePrimaryProviderAsync(CancellationToken.None));
    }
}
