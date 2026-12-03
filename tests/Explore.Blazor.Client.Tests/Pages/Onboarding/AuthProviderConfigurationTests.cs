using Bunit.TestDoubles;
using Explore.Blazor.Client.Components.Onboarding;
using Explore.Blazor.Client.Pages.Onboarding;
using Explore.Blazor.Client.Pages.Onboarding.Components;
using Explore.Blazor.Client.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Refit;

namespace Explore.Blazor.Client.Tests.Pages.Onboarding;

public sealed class AuthProviderConfigurationTests : IDisposable
{
    private readonly BlazorTestContext _context = new();
    private readonly IInstanceOnboardingService _onboarding =
        Substitute.For<IInstanceOnboardingService>();

    public AuthProviderConfigurationTests()
    {
        _context.Services.AddSingleton(_onboarding);
        _context.Services.AddSingleton(Substitute.For<IBffAuthApi>());
        _context.Services.AddSingleton(
            Substitute.For<ILogger<AuthProviderConfiguration>>());
        _onboarding.GetStatusAsync().Returns(
            new InstanceOnboardingStatusDto { IsCompleted = false });
        _onboarding.ShouldSkipAuthorizationProviderStepAsync().Returns(true);
    }

    public void Dispose() => _context.Dispose();

    [Test]
    public async Task RetainedUnsupportedConfigurationDisplaysActionableStatusWithoutProviderControls()
    {
        const string guidance = "Direct Google authentication is unsupported. Configure Google through Keycloak.";
        _onboarding.GetAuthProviderConfigurationAsync().Returns(new AuthProviderConfigurationDto
        {
            CredentialAuthority = "local",
            UnsupportedProviderMessage = guidance
        });

        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();

        await Assert.That(cut.Find("[data-testid=unsupported-auth-provider][role=status]").TextContent).IsEqualTo(guidance);
        await Assert.That(cut.FindAll("[data-testid=onboarding-google-public-policy]")).Count().IsEqualTo(0);
    }

    [Test]
    [Arguments("local")]
    [Arguments("keycloak")]
    public async Task CallableProviderControlsNeverOfferDirectGoogle(string authority)
    {
        _onboarding.GetAuthProviderConfigurationAsync().Returns(new AuthProviderConfigurationDto
        {
            CredentialAuthority = authority,
            KeycloakAuthority = "https://identity.example.test/realms/events",
            KeycloakClientId = "event-bff"
        });

        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();

        await Assert.That(cut.FindAll("[data-testid=onboarding-google-public-policy]")).Count().IsEqualTo(0);
        await Assert.That(cut.FindAll("[data-testid=onboarding-primary-local]")).Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=onboarding-primary-keycloak]")).Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=onboarding-authority-none]")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ServerDefaultLocalAuthorityShowsIndependentAtprotoChoice()
    {
        _onboarding.GetAuthProviderConfigurationAsync()
            .Returns(new AuthProviderConfigurationDto { CredentialAuthority = "local", AtprotoEnabled = false });

        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();
        var providerGroup = cut.FindComponent<MudRadioGroup<string>>();

        await Assert.That(providerGroup.Instance.Value).IsEqualTo("local");
        await Assert.That(cut.FindAll("[data-testid=onboarding-primary-local]"))
            .Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=onboarding-primary-keycloak]"))
            .Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=onboarding-authority-none]"))
            .Count().IsEqualTo(1);
        await Assert.That(FindAtprotoToggle(cut).HasAttribute("checked")).IsFalse();
        await Assert.That(FindAtprotoToggle(cut).HasAttribute("disabled")).IsFalse();
        await Assert.That(cut.FindAll("[data-testid=authentication-topology-error]")).IsEmpty();
        await Assert.That(cut.FindAll("h1")).Count().IsEqualTo(1);
        await Assert.That(cut.FindComponent<OnboardingWorkspace>()).IsNotNull();
    }

    [Test]
    public async Task KeycloakSetupUsesSharedOperatorPanel()
    {
        _onboarding.GetAuthProviderConfigurationAsync().Returns(
            new AuthProviderConfigurationDto
            {
                CredentialAuthority = "keycloak",
                KeycloakAuthority =
                    "https://identity.example.test/realms/operators",
                KeycloakClientId = "event-bff"
            });
        _onboarding.GetKeycloakConnectionAsync(
                Arg.Any<CancellationToken>())
            .Returns(new HalResourceOfKeycloakConnectionDto
            {
                Status = "resolved",
                Available = true,
                CredentialOwnership = "deployment-managed",
                CredentialStatus = "resolved",
                OperatorGuidance = "reinspect",
                _links = new Dictionary<string, HalLink>()
            });

        var cut =
            _context.RenderMudComponent<AuthProviderConfiguration>();

        await Assert.That(
                cut.FindComponents<KeycloakOperatorPanel>())
            .HasCount().EqualTo(1);
    }

    [Test]
    public async Task KeycloakSelectionRevealsConfigurationWithoutChangingAtproto()
    {
        _onboarding.GetAuthProviderConfigurationAsync()
            .Returns(new AuthProviderConfigurationDto
            {
                CredentialAuthority = "local",
                AtprotoEnabled = true
            });
        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();

        await cut.Find("[data-testid=onboarding-primary-keycloak]")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(cut.Markup).Contains("Authority URL (Required)");
        await Assert.That(FindAtprotoToggle(cut).HasAttribute("checked")).IsTrue();
        await Assert.That(cut.Markup).Contains("Public URL (Required)");
        await Assert.That(cut.FindComponent<MudRadioGroup<string>>().Instance.Value)
            .IsEqualTo("keycloak");
    }

    [Test]
    public async Task KeycloakPublicOnboardingControlsBindSeparateVisitorSignupFields()
    {
        var model = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "keycloak",
            KeycloakAuthority = "https://identity.example.test/realms/events",
            KeycloakClientId = "event-bff",
            KeycloakPublicOnboardingPolicy = PublicOnboardingPolicy.Allowed,
            KeycloakPublicSignupUrl = "https://identity.example.test/realms/events/registrations"
        };
        _onboarding.GetAuthProviderConfigurationAsync().Returns(model);

        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();
        MudSelect<PublicOnboardingPolicy?> policy = cut.FindComponents<MudSelect<PublicOnboardingPolicy?>>()
            .Single(select => select.Instance.Value == PublicOnboardingPolicy.Allowed).Instance;
        MudTextField<string> signupUrl = cut.FindComponents<MudTextField<string>>()
            .Single(field => field.Instance.Value == "https://identity.example.test/realms/events/registrations").Instance;

        await Assert.That(policy.Value).IsEqualTo(PublicOnboardingPolicy.Allowed);
        await Assert.That(signupUrl.Value).IsEqualTo("https://identity.example.test/realms/events/registrations");
        await Assert.That(cut.FindAll(".auth-provider-configuration__visitor-onboarding")).Count().IsEqualTo(1);
        await cut.InvokeAsync(() => policy.ValueChanged.InvokeAsync(PublicOnboardingPolicy.Denied));
        await Assert.That(model.KeycloakPublicOnboardingPolicy).IsEqualTo(PublicOnboardingPolicy.Denied);
    }

    [Test]
    public async Task VisitorPolicyConflictReloadsAuthoritativeProviderConfiguration()
    {
        var attempted = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "keycloak",
            KeycloakAuthority = "https://identity.example.test/realms/events",
            KeycloakClientId = "event-bff",
            KeycloakPublicOnboardingPolicy = PublicOnboardingPolicy.Allowed,
            KeycloakPublicSignupUrl = "https://identity.example.test/registrations"
        };
        var authoritative = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "local",
            KeycloakPublicOnboardingPolicy = PublicOnboardingPolicy.Denied
        };
        _onboarding.GetAuthProviderConfigurationAsync().Returns(attempted, authoritative);
        _onboarding.UpdateAuthProviderConfigurationAsAdminAsync(attempted)
            .Returns(new BaseCommandResponseOfGuid
            {
                Success = false,
                FailureCode = "visitor_access_account_required_conflict",
                Message = "Existing account-required events conflict with this provider policy."
            });
        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();

        await cut.Find("button[data-testid='save-auth-provider-configuration']")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(cut.FindComponent<MudRadioGroup<string>>().Instance.Value).IsEqualTo("local");
        await Assert.That(cut.FindAll("[role=alert]")).Count().IsGreaterThanOrEqualTo(1);
        await _onboarding.Received(2).GetAuthProviderConfigurationAsync();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SelectingNonePreservesAtprotoSetting(bool atprotoEnabled)
    {
        var model = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "local",
            AtprotoEnabled = atprotoEnabled,
            AtprotoPublicUrl = "https://events.example.test"
        };
        _onboarding.GetAuthProviderConfigurationAsync().Returns(model);
        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();

        await cut.Find("[data-testid=onboarding-authority-none]")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(model.AtprotoEnabled).IsEqualTo(atprotoEnabled);
        await Assert.That(model.CredentialAuthority).IsEqualTo("none");
        await Assert.That(cut.FindAll("[data-testid=onboarding-google-public-policy]")).Count().IsEqualTo(0);
        await Assert.That(cut.Markup).DoesNotContain("Authority URL (Required)");
    }

    [Test]
    public async Task NoneWithAtprotoDisabledShowsGuidanceAndCannotContinue()
    {
        _onboarding.GetAuthProviderConfigurationAsync().Returns(new AuthProviderConfigurationDto
        {
            CredentialAuthority = "none",
            AtprotoEnabled = false,
            AtprotoPublicUrl = "https://events.example.test"
        });
        _onboarding.UpdateAuthProviderConfigurationAsAdminAsync(Arg.Any<AuthProviderConfigurationDto>())
            .Returns(new BaseCommandResponseOfGuid { Success = false });
        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();
        var save = cut.Find("button[data-testid=save-auth-provider-configuration]");

        if (!save.HasAttribute("disabled"))
            await save.ClickAsync(new MouseEventArgs());

        await _onboarding.DidNotReceive()
            .UpdateAuthProviderConfigurationAsAdminAsync(Arg.Any<AuthProviderConfigurationDto>());
        await Assert.That(cut.FindAll("[data-testid=authentication-topology-error]")
            .Any(error => !string.IsNullOrWhiteSpace(error.TextContent))).IsTrue();
    }

    [Test]
    public async Task NoneAuthorityLeavesAtprotoSwitchInteractive()
    {
        var model = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "local",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://events.example.test"
        };
        _onboarding.GetAuthProviderConfigurationAsync().Returns(model);
        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();
        await cut.Find("[data-testid=onboarding-authority-none]")
            .ClickAsync(new MouseEventArgs());

        var toggle = FindAtprotoToggle(cut);
        await Assert.That(toggle.HasAttribute("disabled")).IsFalse();
        await toggle.ChangeAsync(new ChangeEventArgs { Value = false });

        await Assert.That(model.AtprotoEnabled).IsFalse();
        await Assert.That(model.CredentialAuthority).IsEqualTo("none");
    }

    [Test]
    public async Task SavedNoneWithAtprotoEnabledRequiresFocusedLoginBeforeContinuing()
    {
        var model = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "none",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://events.example.test"
        };
        _onboarding.GetAuthProviderConfigurationAsync().Returns(model);
        _onboarding.UpdateAuthProviderConfigurationAsAdminAsync(model)
            .Returns(new BaseCommandResponseOfGuid
            {
                Success = true
            });
        var authApi = Substitute.For<IBffAuthApi>();
        var refresh = Substitute.For<IApiResponse>();
        refresh.IsSuccessStatusCode.Returns(true);
        authApi.RefreshSchemesAsync(Arg.Any<CancellationToken>())
            .Returns(refresh);
        _context.Services.AddSingleton(authApi);
        var navigation =
            _context.Services.GetRequiredService<BunitNavigationManager>();
        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();

        await cut.Find("button[data-testid='save-auth-provider-configuration']")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(navigation.Uri).Contains("/login?provider=atproto");
        await Assert.That(navigation.Uri).Contains(
            "returnUrl=%2Fonboarding%2Finstance");
    }

    [Test]
    public async Task SavedLocalAuthorityContinuesSetupWithoutLogin()
    {
        var model = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "local"
        };
        _onboarding.GetAuthProviderConfigurationAsync().Returns(model);
        _onboarding.UpdateAuthProviderConfigurationAsAdminAsync(model)
            .Returns(new BaseCommandResponseOfGuid
            {
                Success = true
            });
        var authApi = Substitute.For<IBffAuthApi>();
        var refresh = Substitute.For<IApiResponse>();
        refresh.IsSuccessStatusCode.Returns(true);
        authApi.RefreshSchemesAsync(Arg.Any<CancellationToken>())
            .Returns(refresh);
        _context.Services.AddSingleton(authApi);
        var navigation =
            _context.Services.GetRequiredService<BunitNavigationManager>();
        var cut = _context.RenderMudComponent<AuthProviderConfiguration>();

        await cut.FindAll("button")
            .Single(button => button.TextContent.Contains("Save & Continue Setup", StringComparison.Ordinal))
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await Assert.That(navigation.Uri).EndsWith("/onboarding/instance");
    }

    private static AngleSharp.Dom.IElement FindAtprotoToggle(IRenderedComponent<AuthProviderConfiguration> cut) =>
        cut.Find("[data-testid=atproto-login-toggle] input[type=checkbox], input[type=checkbox][data-testid=atproto-login-toggle]");
}
