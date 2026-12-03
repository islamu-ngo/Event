using Explore.Blazor.Client.Contracts.Interop;
using Explore.Blazor.Client.Components.Onboarding;
using Explore.Blazor.Client.Pages.Admin.Instance.Components;
using Explore.Blazor.Client.Services;
using Explore.Blazor.Client.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Explore.Blazor.Client.Tests.Pages.Admin;

public sealed class InstanceAuthProviderSectionTests : IDisposable
{
    private readonly BlazorTestContext _context = new();
    private readonly IDialogService _dialogs = Substitute.For<IDialogService>();

    public InstanceAuthProviderSectionTests()
    {
        _context.Services.AddSingleton(_dialogs);
        _context.Services.AddSingleton(Substitute.For<IBrowserActionInterop>());
    }

    public void Dispose() => _context.Dispose();

    [Test]
    public async Task RetainedUnsupportedConfigurationDisplaysActionableStatusWithoutProviderControls()
    {
        var model = LocalModel();
        const string guidance = "Direct Google authentication is unsupported. Configure Google through Keycloak.";
        model.UnsupportedProviderMessage = guidance;

        var cut = Render(model);

        await Assert.That(cut.Find("[data-testid=unsupported-auth-provider][role=status]").TextContent).IsEqualTo(guidance);
        await Assert.That(cut.FindAll("[data-testid=google-public-onboarding-policy]")).Count().IsEqualTo(0);
    }

    [Test]
    [Arguments("local")]
    [Arguments("keycloak")]
    public async Task CallableProviderControlsNeverOfferDirectGoogle(string authority)
    {
        var model = LocalModel();
        model.CredentialAuthority = authority;

        var cut = Render(model);

        await Assert.That(cut.FindAll("[data-testid=google-public-onboarding-policy]")).Count().IsEqualTo(0);
        await Assert.That(cut.FindAll("[data-testid=primary-provider-local]")).Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=primary-provider-keycloak]")).Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=credential-authority-none]")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task LocalAuthorityRendersExclusiveSelectorAndIndependentAtprotoControl()
    {
        AuthProviderConfigurationDto model = LocalModel();

        var cut = Render(model);

        await Assert.That(cut.FindAll("[data-testid=primary-provider-local]"))
            .Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=primary-provider-keycloak]"))
            .Count().IsEqualTo(1);
        await Assert.That(cut.FindAll("[data-testid=credential-authority-none]"))
            .Count().IsEqualTo(1);
        await Assert.That(cut.Markup).Contains("Local Identity");
        var toggle = FindAtprotoToggle(cut);
        await Assert.That(toggle.HasAttribute("disabled")).IsFalse();
        await Assert.That(toggle.HasAttribute("checked")).IsTrue();
        await Assert.That(cut.FindComponent<MudRadioGroup<string>>().Instance.Value).IsEqualTo("local");
    }

    [Test]
    public async Task KeycloakAuthorityUsesSharedOperatorPanel()
    {
        AuthProviderConfigurationDto model = LocalModel();
        model.CredentialAuthority = "keycloak";
        model.KeycloakAuthority =
            "https://identity.example.test/realms/operators";
        model.KeycloakClientId = "event-bff";
        var service =
            Substitute.For<IInstanceOnboardingService>();
        service.GetKeycloakConnectionAsync(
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

        var cut = _context.Render<InstanceAuthProviderSection>(
            parameters => parameters
                .Add(component => component.Model, model)
                .Add(
                    component => component.AuthorizationModel,
                    new AuthorizationProviderConfigurationDto
                    {
                        Provider = "local",
                        AuthorizationProviderManagedByDeployment =
                            false
                    })
                .Add(component => component.IsSingleTenant, true)
                .Add(component => component.OnboardingService, service));

        await Assert.That(
                cut.FindComponents<KeycloakOperatorPanel>())
            .HasCount().EqualTo(1);
    }

    [Test]
    public async Task PublicOnboardingControlsRemainSeparateAndBindCompleteProviderModel()
    {
        AuthProviderConfigurationDto model = LocalModel();
        model.KeycloakPublicOnboardingPolicy = PublicOnboardingPolicy.Allowed;
        model.KeycloakPublicSignupUrl = "https://identity.example.test/realms/events/registrations";

        var cut = Render(model);
        var policies = cut.FindComponents<MudSelect<PublicOnboardingPolicy?>>();
        MudSelect<PublicOnboardingPolicy?> keycloakPolicy = policies.Single(select => select.Instance.Value == PublicOnboardingPolicy.Allowed).Instance;

        await Assert.That(cut.FindAll(".instance-auth-provider__visitor-onboarding")).Count().IsEqualTo(1);
        await cut.InvokeAsync(() => keycloakPolicy.ValueChanged.InvokeAsync(PublicOnboardingPolicy.Denied));
        await Assert.That(model.KeycloakPublicOnboardingPolicy).IsEqualTo(PublicOnboardingPolicy.Denied);
        await Assert.That(cut.FindAll("[data-testid=google-public-onboarding-policy]")).Count().IsEqualTo(0);
    }

    [Test]
    public async Task KeycloakCannotBeSelectedBeforeItsTargetConfigurationExists()
    {
        AuthProviderConfigurationDto model = LocalModel();
        _dialogs.ShowMessageBoxAsync(
                Arg.Any<MessageBoxOptions>(),
                Arg.Any<DialogOptions>())
            .Returns(true);
        var cut = Render(model);

        await cut.Find("[data-testid=primary-provider-keycloak]")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(model.CredentialAuthority).IsEqualTo("local");
        await _dialogs.Received(1).ShowMessageBoxAsync(
            Arg.Is<MessageBoxOptions>(options =>
                options.Title == "Prepare Keycloak first"),
            Arg.Any<DialogOptions>());
    }

    [Test]
    public async Task PreparedKeycloakSwitchRequiresConfirmationAndPreservesAtproto()
    {
        AuthProviderConfigurationDto model = LocalModel();
        model.KeycloakAuthority = "https://identity.example.test/realms/event";
        model.KeycloakClientId = "event-bff";
        model.KeycloakClientSecretOwnership = new() { Configured = true, Editable = false };
        _dialogs.ShowMessageBoxAsync(
                Arg.Any<MessageBoxOptions>(),
                Arg.Any<DialogOptions>())
            .Returns(true);
        var cut = Render(model);

        await cut.Find("[data-testid=primary-provider-keycloak]")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(model.CredentialAuthority).IsEqualTo("keycloak");
        await Assert.That(model.AtprotoEnabled).IsTrue();
        await _dialogs.Received(1).ShowMessageBoxAsync(
            Arg.Is<MessageBoxOptions>(options => options.CancelText != null),
            Arg.Any<DialogOptions>());
    }

    [Test]
    public async Task NoneAuthorityLeavesAtprotoSwitchInteractive()
    {
        var model = new AuthProviderConfigurationDto
        {
            CredentialAuthority = "none",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://events.example.test"
        };

        var cut = Render(model);

        var toggle = FindAtprotoToggle(cut);
        await Assert.That(toggle.HasAttribute("disabled")).IsFalse();
        await toggle.ChangeAsync(new ChangeEventArgs { Value = false });

        await Assert.That(model.AtprotoEnabled).IsFalse();
        await Assert.That(model.CredentialAuthority).IsEqualTo("none");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ConfirmedNoneSelectionPreservesAtprotoSetting(bool atprotoEnabled)
    {
        AuthProviderConfigurationDto model = LocalModel();
        model.AtprotoEnabled = atprotoEnabled;
        _dialogs.ShowMessageBoxAsync(
                Arg.Any<MessageBoxOptions>(),
                Arg.Any<DialogOptions>())
            .Returns(true);
        var cut = Render(model);

        await cut.Find("[data-testid=credential-authority-none]")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(model.AtprotoEnabled).IsEqualTo(atprotoEnabled);
        await Assert.That(model.CredentialAuthority).IsEqualTo("none");
        await Assert.That(cut.FindAll("[data-testid=google-public-onboarding-policy]")).Count().IsEqualTo(0);
    }

    [Test]
    public async Task DecliningNoneSelectionPreservesBothAuthenticationAxes()
    {
        AuthProviderConfigurationDto model = LocalModel();
        model.AtprotoEnabled = false;
        _dialogs.ShowMessageBoxAsync(
                Arg.Any<MessageBoxOptions>(),
                Arg.Any<DialogOptions>())
            .Returns(false);
        var cut = Render(model);

        await cut.Find("[data-testid=credential-authority-none]")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(model.CredentialAuthority).IsEqualTo("local");
        await Assert.That(model.AtprotoEnabled).IsFalse();
        await _dialogs.Received(1).ShowMessageBoxAsync(
            Arg.Is<MessageBoxOptions>(options =>
                options.CancelText != null),
            Arg.Any<DialogOptions>());
    }

    private static AngleSharp.Dom.IElement FindAtprotoToggle(IRenderedComponent<InstanceAuthProviderSection> cut) =>
        cut.Find("[data-testid=atproto-login-toggle] input[type=checkbox], input[type=checkbox][data-testid=atproto-login-toggle]");

    private IRenderedComponent<InstanceAuthProviderSection> Render(
        AuthProviderConfigurationDto model) =>
        _context.Render<InstanceAuthProviderSection>(parameters => parameters
            .Add(component => component.Model, model)
            .Add(
                component => component.AuthorizationModel,
                new AuthorizationProviderConfigurationDto
                {
                    Provider = "local",
                    AuthorizationProviderManagedByDeployment = false
                })
            .Add(component => component.IsSingleTenant, true));

    private static AuthProviderConfigurationDto LocalModel() => new()
    {
        CredentialAuthority = "local",
        AtprotoEnabled = true,
        AtprotoPublicUrl = "https://events.example.test"
    };
}
