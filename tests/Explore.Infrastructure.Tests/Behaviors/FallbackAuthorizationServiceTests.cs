using Explore.Infrastructure.Tests.Authorization;
using Explore.Infrastructure.Tests.Infrastructure;
using Explore.Application.Authorization;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Features.Organizations.Requests.Commands;
using Explore.Application.Features.StorageObjects.Requests.Commands;
using Explore.Application.Settings;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Infrastructure.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Explore.Infrastructure.Tests.Behaviors;

public partial class FallbackAuthorizationServiceTests
{
    private readonly IAdminContext _adminContext;
    private readonly IMachinePrincipalAccessor _machinePrincipalAccessor;
    private readonly IEventAuthoritySnapshotService _eventAuthoritySnapshotService;
    private readonly IOrganizationMemberRepository _organizationMemberRepository;
    private readonly IGroupMemberRepository _groupMemberRepository;
    private readonly IHierarchicalSettingsResolver _settingsResolver;
    private readonly ITenantContext _tenantContext;
    private readonly TestListLogger<FallbackAuthorizationService> _logger;
    private readonly FallbackAuthorizationService _service;

    private static readonly Guid TestTenantId = Guid.NewGuid();
    private static readonly Guid TestOrgId = Guid.NewGuid();
    private static readonly Guid TestGroupId = Guid.NewGuid();
    private static readonly Guid TestUserId = Guid.NewGuid();
    private static readonly Guid TestInstanceId = Guid.NewGuid();
    private static readonly string[] DelegatedWebhookActions =
    [
        AuthorizationActions.Webhooks.View,
        AuthorizationActions.Webhooks.Create,
        AuthorizationActions.Webhooks.Update,
        AuthorizationActions.Webhooks.Delete,
        AuthorizationActions.Webhooks.RotateSecret,
        AuthorizationActions.Webhooks.Test,
        AuthorizationActions.Webhooks.Retry,
        AuthorizationActions.Webhooks.Pause,
        AuthorizationActions.Webhooks.Resume,
        AuthorizationActions.Webhooks.ViewDelivery,
        AuthorizationActions.Webhooks.OpenProviderPortal
    ];
    private static readonly string[] SensitiveWebhookActions =
    [
        AuthorizationActions.Webhooks.ManageProvider,
        AuthorizationActions.Webhooks.ReconcilePublication,
        AuthorizationActions.Webhooks.AbandonPublication,
        AuthorizationActions.Webhooks.ViewPayload,
        AuthorizationActions.Webhooks.BulkReplay
    ];
    private static readonly string[] SupportAccessLifecycleActions =
    [
        AuthorizationActions.SupportAccessSessions.View,
        AuthorizationActions.SupportAccessSessions.List,
        AuthorizationActions.SupportAccessSessions.Start,
        AuthorizationActions.SupportAccessSessions.Stop,
        AuthorizationActions.SupportAccessSessions.ViewAudit,
        AuthorizationActions.SupportAccessSessions.ForceStop
    ];
    private static readonly (string ResourceKind, string Action)[] InstanceAdminUserAllowlistCases =
    [
        (ResourceKinds.InstanceSetting, AuthorizationActions.InstanceSettings.Update),
        (ResourceKinds.Tenant, AuthorizationActions.Tenants.Update),
        (ResourceKinds.TenantUserRoleGrant, AuthorizationActions.TenantUserRoleGrants.Create),
        (ResourceKinds.User, AuthorizationActions.Users.Update),
        (ResourceKinds.Event, AuthorizationActions.Events.ModerateHeavy),
        (ResourceKinds.Event, AuthorizationActions.Events.ViewManagement),
        (ResourceKinds.SupportAccessSession, AuthorizationActions.SupportAccessSessions.ForceStop),
        (ResourceKinds.EmailDispatch, AuthorizationActions.EmailDispatches.ManageTenant),
        (ResourceKinds.Webhook, AuthorizationActions.Webhooks.ManageProvider),
        (ResourceKinds.PlatformNamespace, AuthorizationActions.PlatformNamespaces.Update),
        (ResourceKinds.AtprotoRecord, AuthorizationActions.AtprotoRecords.Update),
        (ResourceKinds.IndexedDid, AuthorizationActions.IndexedDids.Delete)
    ];

    private static readonly (string ResourceKind, string Action)[] InstanceAdminUserDeniedShortcutCases =
    [
        (ResourceKinds.Event, AuthorizationActions.Events.Update),
        (ResourceKinds.Event, AuthorizationActions.Events.Publish),
        (ResourceKinds.Event, AuthorizationActions.Events.ManageTeam),
        (ResourceKinds.Event, AuthorizationActions.Events.ManageFinance),
        (ResourceKinds.Event, AuthorizationActions.Events.ManageRegistrations),
        (ResourceKinds.Event, AuthorizationActions.Events.ManageTickets),
        (ResourceKinds.Event, AuthorizationActions.Events.ManagePaidEventCommerce),
        (ResourceKinds.RegistrationForm, AuthorizationActions.RegistrationForms.Update),
        (ResourceKinds.StorageObject, AuthorizationActions.StorageObjects.Update),
        (ResourceKinds.Organization, AuthorizationActions.Organizations.Update),
        (ResourceKinds.Group, AuthorizationActions.Update),
        (ResourceKinds.CustomPropertyValue, AuthorizationActions.Update),
        (ResourceKinds.AiConversation, AuthorizationActions.AiConversations.SendMessage),
        (ResourceKinds.Notification, AuthorizationActions.Update),
        (ResourceKinds.ActorSubscription, AuthorizationActions.ActorSubscriptions.Update),
        (ResourceKinds.Webhook, AuthorizationActions.Webhooks.ProcessIncoming),
        (ResourceKinds.Webhook, AuthorizationActions.Webhooks.RedriveIncoming),
        (ResourceKinds.TenantSetting, AuthorizationActions.TenantSettings.Update)
    ];

    public FallbackAuthorizationServiceTests()
    {
        _adminContext = Substitute.For<IAdminContext>();
        _machinePrincipalAccessor = Substitute.For<IMachinePrincipalAccessor>();
        _eventAuthoritySnapshotService = Substitute.For<IEventAuthoritySnapshotService>();
        _organizationMemberRepository = Substitute.For<IOrganizationMemberRepository>();
        _groupMemberRepository = Substitute.For<IGroupMemberRepository>();
        _settingsResolver = Substitute.For<IHierarchicalSettingsResolver>();
        _tenantContext = Substitute.For<ITenantContext>();
        _logger = new TestListLogger<FallbackAuthorizationService>();

        _tenantContext.TenantId.Returns(TestTenantId);
        _machinePrincipalAccessor.IsMachineCaller.Returns(false);
        _machinePrincipalAccessor.Current.Returns((Explore.Application.Authentication.ApiKeyPrincipalContext?)null);
        _organizationMemberRepository.GetOrganizationIdsWhereUserHasPermission(
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns([]);
        _groupMemberRepository.GetGroupIdsWhereUserHasPermission(
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns([]);

        _service = new FallbackAuthorizationService(
            _adminContext,
            _machinePrincipalAccessor,
            _eventAuthoritySnapshotService,
            _organizationMemberRepository,
            _groupMemberRepository,
            _settingsResolver,
            _tenantContext,
            _logger);
    }

    [Test]
    public async Task AuthorizeAsyncPromotionStyleAllowAndDenyLogsExcludeResourceIdentifiers()
    {
        const string sentinelLocationId = "019d2f35-47d8-7b2d-96d3-570cc42f8c11";
        var request = TestAuthorizationRequest.Create(
            ResourceKinds.Location,
            sentinelLocationId,
            AuthorizationActions.Locations.ApproveTenantAddress,
            new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") });

        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        var allowed = await _service.AuthorizeAsync(request);

        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        var denied = await _service.AuthorizeAsync(request);

        await Assert.That(allowed.IsAllowed).IsTrue();
        await Assert.That(denied.IsAllowed).IsFalse();
        await Assert.That(_logger.Entries.Any(entry => entry.Level == LogLevel.Debug)).IsTrue();
        await Assert.That(_logger.Entries.Any(entry => entry.Level == LogLevel.Warning)).IsTrue();
        await Assert.That(_logger.Entries.All(entry =>
            entry.State.Select(property => property.Key).ToHashSet(StringComparer.Ordinal).SetEquals(
                ["Decision", "Reason", "ResourceKind", "Action", "CorrelationId", "{OriginalFormat}"]))).IsTrue();
        await Assert.That(_logger.Entries.All(entry =>
            EntryExcludes(entry, sentinelLocationId, "ResourceId", "SupportAccessSessionId"))).IsTrue();
        await Assert.That(_logger.Entries.All(entry =>
            entry.Arguments.Contains(ResourceKinds.Location)
            && entry.Arguments.Contains(AuthorizationActions.Locations.ApproveTenantAddress))).IsTrue();
    }

    private static bool EntryExcludes(TestLogEntry entry, params string[] forbiddenValues)
    {
        var observable = string.Join('|',
            entry.Message,
            string.Join('|', entry.State.Select(property => property.Key)),
            string.Join('|', entry.Arguments.Select(argument => argument?.ToString())));
        return forbiddenValues.All(value => !observable.Contains(value, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, object> OrganizationMemberAttributes() => new()
    {
        ["tenantId"] = TestTenantId.ToString(),
        ["organizationId"] = TestOrgId.ToString(),
        ["userId"] = Guid.NewGuid().ToString()
    };

    private static Dictionary<string, object> EventAttributes() => new()
    {
        ["tenantId"] = TestTenantId.ToString("D"),
        ["eventId"] = TestOrgId.ToString("D")
    };

    private static Dictionary<string, object> ContactShareAttributes() => new()
    {
        ["tenantId"] = TestTenantId.ToString("D"),
        ["organizationId"] = TestOrgId.ToString("D")
    };

    private static Dictionary<string, object> StorageObjectAttributes(string visibility, Guid? createdBy = null) => new()
    {
        ["tenantId"] = TestTenantId.ToString(),
        ["visibility"] = visibility,
        ["lifecycleState"] = StorageObjectLifecycleStates.Active,
        ["createdBy"] = (createdBy ?? Guid.NewGuid()).ToString("D")
    };

    private static StorageUploadIntentFacts StorageUploadFacts(
        Guid? subjectUserId = null,
        Guid? tenantId = null,
        Guid? organizationId = null) => new(
        subjectUserId ?? TestUserId,
        tenantId ?? TestTenantId,
        StorageOwningResourceKinds.OrganizationTenant,
        Guid.NewGuid(),
        organizationId ?? TestOrgId);

    private static ContactShareAuthorizationFacts ContactShareFacts(Guid? tenantId = null) => new(
        tenantId ?? TestTenantId,
        TestOrgId);

    private static Dictionary<string, object> SupportAccessAttributes(Guid? targetTenantId = null) => new()
    {
        ["tenantId"] = (targetTenantId ?? TestTenantId).ToString("D"),
        ["sessionId"] = Guid.NewGuid().ToString("D"),
        ["actorUserId"] = Guid.NewGuid().ToString("D"),
        ["mode"] = "ReadOnly",
        ["status"] = "Active"
    };

    [Test]
    public async Task AuthorizeAsync_ContactShareTypedFacts_AllowsOrganizationAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var decision = await _service.AuthorizeAsync(TestAuthorizationRequest.Create(
            ResourceKinds.EventContactShareConsent,
            TestOrgId.ToString("D"),
            AuthorizationActions.ExportSharedContacts,
            facts: ContactShareFacts()));

        await Assert.That(decision.IsAllowed).IsTrue();
    }

    [Test]
    public async Task AuthorizeAsync_ContactShareTypedFacts_DeniesWrongTenant()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var decision = await _service.AuthorizeAsync(TestAuthorizationRequest.Create(
            ResourceKinds.EventContactShareConsent,
            TestOrgId.ToString("D"),
            AuthorizationActions.ExportSharedContacts,
            facts: ContactShareFacts(Guid.NewGuid())));

        await Assert.That(decision.IsAllowed).IsFalse();
    }

    private static Dictionary<string, object> WebhookOwnerAttributes(
        WebhookConsumerKind ownerKind,
        Guid ownerId)
    {
        var attributes = new Dictionary<string, object>
        {
            ["ownerKindId"] = (int)ownerKind,
            ["ownerId"] = ownerId.ToString("D")
        };

        switch (ownerKind)
        {
            case WebhookConsumerKind.Instance:
                attributes["instanceId"] = ownerId.ToString("D");
                break;
            case WebhookConsumerKind.Tenant:
                attributes["tenantId"] = ownerId.ToString("D");
                break;
            case WebhookConsumerKind.Organization:
                attributes["tenantId"] = TestTenantId.ToString("D");
                attributes["organizationId"] = ownerId.ToString("D");
                break;
            case WebhookConsumerKind.Group:
                attributes["tenantId"] = TestTenantId.ToString("D");
                attributes["groupId"] = ownerId.ToString("D");
                break;
            case WebhookConsumerKind.User:
                attributes["tenantId"] = TestTenantId.ToString("D");
                attributes["userId"] = ownerId.ToString("D");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(ownerKind));
        }

        return attributes;
    }

    private static string ResourceIdFor(string resourceKind) => resourceKind switch
    {
        ResourceKinds.Tenant => TestTenantId.ToString("D"),
        ResourceKinds.InstanceSetting => "platform-governance",
        ResourceKinds.TenantSetting => "locked-governance",
        ResourceKinds.EmailDispatch => "email-dispatch",
        ResourceKinds.PlatformNamespace => "calendar",
        _ => Guid.NewGuid().ToString("D")
    };

    private static Dictionary<string, object>? AttributesFor(string resourceKind) => resourceKind switch
    {
        ResourceKinds.Tenant => new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") },
        ResourceKinds.TenantSetting => new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId.ToString("D"),
            ["isLockedByInstance"] = true
        },
        ResourceKinds.TenantUserRoleGrant => new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") },
        ResourceKinds.Event => EventAttributes(),
        ResourceKinds.RegistrationForm => EventAttributes(),
        ResourceKinds.SupportAccessSession => SupportAccessAttributes(),
        ResourceKinds.EmailDispatch => new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") },
        ResourceKinds.Webhook => WebhookOwnerAttributes(WebhookConsumerKind.Tenant, TestTenantId),
        ResourceKinds.StorageObject => StorageObjectAttributes(StorageObjectVisibilities.PrivateOwner),
        ResourceKinds.Organization => new Dictionary<string, object> { ["organizationId"] = TestOrgId.ToString("D") },
        ResourceKinds.Group => new Dictionary<string, object> { ["organizationId"] = TestOrgId.ToString("D") },
        ResourceKinds.CustomPropertyValue => new Dictionary<string, object> { ["organizationId"] = TestOrgId.ToString("D") },
        _ => null
    };

    // === Instance Admin Tests ===

    [Test]
    public async Task IsAllowed_InstanceAdmin_AllowsInstanceSetting()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync("islamuevent_instance_setting", "any-key", "update");

        await Assert.That(result).IsTrue();
    }

    [Test]
    [Arguments("administrator.direct_registration_form_authority", ResourceKinds.RegistrationForm, AuthorizationActions.RegistrationForms.Update, true, false, false)]
    [Arguments("administrator.instance_event_public_action_current_deny", ResourceKinds.Event, AuthorizationActions.Events.ManagePublicActions, true, false, false)]
    [Arguments("administrator.tenant_public_action_management", ResourceKinds.Event, AuthorizationActions.Events.ManagePublicActions, false, true, true)]
    public async Task IsAllowed_Phase0AdministratorCurrentBaseline(
        string scenario,
        string resourceKind,
        string action,
        bool isInstanceAdmin,
        bool isTenantAdmin,
        bool expectedCurrentOutcome)
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(isInstanceAdmin);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(isTenantAdmin);

        var result = await _service.IsAllowedAsync(
            resourceKind,
            TestOrgId.ToString("D"),
            action,
            EventAttributes());

        await Assert.That(result)
            .IsEqualTo(expectedCurrentOutcome)
            .Because($"phase-0 provider scenario '{scenario}' must pin the current administrator baseline.");
    }

    [Test]
    public async Task IsAllowed_InstanceAdmin_DeniesTenantSettingWhenLocked()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["isLockedByInstance"] = true };
        var result = await _service.IsAllowedAsync("islamuevent_tenant_setting", "locked-key", "update", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_InstanceAdmin_AllowsUserAdministration()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.User,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Update);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_InstanceAdmin_AllowsOnlyDocumentedPlatformOperations()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        foreach (var (resourceKind, action) in InstanceAdminUserAllowlistCases)
        {
            var result = await _service.IsAllowedAsync(
                resourceKind,
                ResourceIdFor(resourceKind),
                action,
                AttributesFor(resourceKind));

            await Assert.That(result)
                .IsTrue()
                .Because($"instance admin user shortcut should allow documented pair {resourceKind}:{action}.");
        }
    }

    [Test]
    public async Task IsAllowed_InstanceAdmin_DeniesBusinessAndIncomingShortcuts()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        foreach (var (resourceKind, action) in InstanceAdminUserDeniedShortcutCases)
        {
            var result = await _service.IsAllowedAsync(
                resourceKind,
                ResourceIdFor(resourceKind),
                action,
                AttributesFor(resourceKind));

            await Assert.That(result)
                .IsFalse()
                .Because($"instance admin user shortcut must not allow {resourceKind}:{action}.");
        }
    }

    [Test]
    public async Task IsAllowedBatch_InstanceAdmin_MatchesSingleAllowlistForOptimizedBatch()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        var allowChecks = InstanceAdminUserAllowlistCases
            .Take(6)
            .Select(pair => TestAuthorizationRequest.Create(
                pair.ResourceKind,
                ResourceIdFor(pair.ResourceKind),
                pair.Action,
                AttributesFor(pair.ResourceKind)));
        var denyChecks = InstanceAdminUserDeniedShortcutCases
            .Take(6)
            .Select(pair => TestAuthorizationRequest.Create(
                pair.ResourceKind,
                ResourceIdFor(pair.ResourceKind),
                pair.Action,
                AttributesFor(pair.ResourceKind)));
        var checks = allowChecks.Concat(denyChecks).ToArray();

        var batchResults = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(batchResults).Count().IsEqualTo(checks.Length);
        for (var i = 0; i < checks.Length; i++)
        {
            var check = checks[i];
            var singleResult = await _service.IsAllowedWithFactsAsync(
                check.ResourceKind,
                check.ResourceId,
                check.Action,
                resourceAttributes: null,
                CancellationToken.None,
                check.Facts);

            await Assert.That(batchResults[i])
                .IsEqualTo(singleResult)
                .Because($"batch and single checks must agree for {check.ResourceKind}:{check.Action}.");
        }
    }

    [Test]
    public async Task CheckSettingAccessAsync_InstanceAdmin_DeniesLockedTenantSettingUpdate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        _settingsResolver.ResolveWithMetadataAsync(
                "locked-governance",
                Arg.Any<SettingContext>(),
                Arg.Any<CancellationToken>())
            .Returns(new ResolvedSetting { Key = "locked-governance", IsLocked = true });

        var result = await _service.CheckSettingAccessAsync(
            "locked-governance",
            AuthorizationActions.TenantSettings.Update,
            TestTenantId);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowedBatch_InstanceAdmin_OnlyAllowsInstanceAdminAllowlist()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        var checks = new[]
        {
            TestAuthorizationRequest.Create(
                ResourceKinds.TenantSetting,
                "locked-key",
                AuthorizationActions.TenantSettings.Update,
                new Dictionary<string, object>
                {
                    ["tenantId"] = TestTenantId.ToString("D"),
                    ["isLockedByInstance"] = true
                }),
            TestAuthorizationRequest.Create(ResourceKinds.User, Guid.NewGuid().ToString("D"), AuthorizationActions.Users.Update),
            TestAuthorizationRequest.Create(ResourceKinds.InstanceSetting, "deployment.mode", AuthorizationActions.InstanceSettings.Update)
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsTrue();
    }

    // === Instance Setting Access ===

    [Test]
    public async Task IsAllowed_NonInstanceAdmin_DeniesInstanceSetting()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_instance_setting", "any-key", "update");

        await Assert.That(result).IsFalse();
    }

    // === Tenant Setting Access ===

    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsUnlockedTenantSetting()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["isLockedByInstance"] = false
        };

        var result = await _service.IsAllowedAsync("islamuevent_tenant_setting", "unlocked-key", "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_DeniesLockedTenantSetting()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["isLockedByInstance"] = true
        };

        var result = await _service.IsAllowedAsync("islamuevent_tenant_setting", "locked-key", "update", attrs);

        await Assert.That(result).IsFalse();
    }


    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsLockedTenantBrandingDocumentForHandlerValidation()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["documentKey"] = "tenant.branding",
            ["isLockedByInstance"] = true
        };

        var result = await _service.IsAllowedAsync("islamuevent_tenant_setting", "tenant-branding", "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonTenantAdmin_DeniesTenantSetting()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["isLockedByInstance"] = false
        };

        var result = await _service.IsAllowedAsync("islamuevent_tenant_setting", "some-key", "update", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_TenantSetting_AcceptsStringTenantId()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") };

        var result = await _service.IsAllowedAsync("islamuevent_tenant_setting", "some-key", "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantSetting_InvalidTenantIdFallsBackToCurrentTenant()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["tenantId"] = "not-a-guid" };

        var result = await _service.IsAllowedAsync("islamuevent_tenant_setting", "some-key", "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsTenantViewAndUpdateForResolvedTenant()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["tenantId"] = TestTenantId };

        var viewResult = await _service.IsAllowedAsync(ResourceKinds.Tenant, TestTenantId.ToString(), AuthorizationActions.View, attrs);
        var updateResult = await _service.IsAllowedAsync(ResourceKinds.Tenant, TestTenantId.ToString(), AuthorizationActions.Update, attrs);

        await Assert.That(viewResult).IsTrue();
        await Assert.That(updateResult).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_DeniesTenantUpdateForDifferentTenant()
    {
        var otherTenantId = Guid.NewGuid();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(otherTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["tenantId"] = otherTenantId };

        var result = await _service.IsAllowedAsync(ResourceKinds.Tenant, otherTenantId.ToString(), AuthorizationActions.Update, attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_DeniesTenantCreateAndDelete()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["tenantId"] = TestTenantId };

        var createResult = await _service.IsAllowedAsync(ResourceKinds.Tenant, TestTenantId.ToString(), AuthorizationActions.Create, attrs);
        var deleteResult = await _service.IsAllowedAsync(ResourceKinds.Tenant, TestTenantId.ToString(), AuthorizationActions.Delete, attrs);

        await Assert.That(createResult).IsFalse();
        await Assert.That(deleteResult).IsFalse();
    }

    [Test]
    public async Task IsAllowed_TenantScopedResource_UsesAmbientTenantWhenTenantAttributeIsMissing()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.EmailDispatch,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.EmailDispatches.View);

        await Assert.That(result).IsTrue();
    }

    [Test]
    [Arguments("consent.tenant_admin_contact_export_current_deny", AuthorizationActions.ExportSharedContacts, true, false, false)]
    [Arguments("consent.organization_admin_contact_view_current_allow", AuthorizationActions.ViewSharedContacts, false, true, true)]
    [Arguments("consent.organization_admin_contact_export_current_allow", AuthorizationActions.ExportSharedContacts, false, true, true)]
    [Arguments("consent.unsupported_plain_view_current_deny", AuthorizationActions.View, false, true, false)]
    public async Task IsAllowed_Phase0ContactSharingCurrentBaseline(
        string scenario,
        string action,
        bool isTenantAdmin,
        bool isOrganizationAdmin,
        bool expectedCurrentOutcome)
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(isTenantAdmin);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(isOrganizationAdmin);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.EventContactShareConsent,
            Guid.NewGuid().ToString("D"),
            action,
            ContactShareAttributes());

        await Assert.That(result)
            .IsEqualTo(expectedCurrentOutcome)
            .Because($"phase-0 provider scenario '{scenario}' must pin current contact-sharing authorization.");
    }

    [Test]
    [Arguments("public.public_image_download_without_user", StorageObjectVisibilities.PublicImage, AuthorizationActions.StorageObjects.Download, true)]
    [Arguments("public.authenticated_tenant_download_without_user_current_allow", StorageObjectVisibilities.AuthenticatedTenant, AuthorizationActions.StorageObjects.Download, true)]
    [Arguments("public.private_owner_presign_without_user", StorageObjectVisibilities.PrivateOwner, AuthorizationActions.StorageObjects.PresignedDownload, false)]
    public async Task IsAllowed_Phase0PublicStorageCurrentBaseline(
        string scenario,
        string visibility,
        string action,
        bool expectedCurrentOutcome)
    {
        _adminContext.UserId.Returns((Guid?)null);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.StorageObject,
            Guid.NewGuid().ToString("D"),
            action,
            StorageObjectAttributes(visibility));

        await Assert.That(result)
            .IsEqualTo(expectedCurrentOutcome)
            .Because($"phase-0 provider scenario '{scenario}' must pin current public/guest storage authorization.");
    }

    // === SafeMode Tests ===

    [Test]
    public async Task IsAllowed_SafeMode_DeniesNonInstanceAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _service.ActivateSafeMode();

        var result = await _service.IsAllowedAsync("islamuevent_event", Guid.NewGuid().ToString(), AuthorizationActions.Events.ViewManagement);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_SafeMode_AllowsInstanceAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        _service.ActivateSafeMode();

        var result = await _service.IsAllowedAsync(
            "islamuevent_event",
            Guid.NewGuid().ToString(),
            AuthorizationActions.Events.ViewManagement);

        await Assert.That(result).IsTrue();
    }

    // === Batch Optimization Tests ===


    [Test]
    public async Task IsAllowedBatch_TenantAdmin_AllowsLockedTenantBrandingDocumentForHandlerValidation()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create(
                "islamuevent_tenant_setting",
                "tenant-branding",
                "update",
                new Dictionary<string, object>
                {
                    ["tenantId"] = TestTenantId,
                    ["documentKey"] = "tenant.branding",
                    ["isLockedByInstance"] = true
                }),
            TestAuthorizationRequest.Create("islamuevent_group", Guid.NewGuid().ToString(), "view"),
            TestAuthorizationRequest.Create("islamuevent_group_member", Guid.NewGuid().ToString(), "view")
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_ReturnsCorrectResults_ForMixedChecks()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view"),
            TestAuthorizationRequest.Create("islamuevent_tenant_user_role_grant", Guid.NewGuid().ToString(), "create"),
            TestAuthorizationRequest.Create("islamuevent_instance_setting", "key", "update"),
            TestAuthorizationRequest.Create("islamuevent_group", Guid.NewGuid().ToString(), "view"),
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(4);
        await Assert.That(results[0]).IsTrue();  // notification: all authenticated
        await Assert.That(results[1]).IsTrue();  // tenant_user_role_grant: tenant admin
        await Assert.That(results[2]).IsFalse(); // instance_setting: only instance admin
        await Assert.That(results[3]).IsTrue();  // group view: all authenticated
    }

    // === Unknown Resource Kind ===

    [Test]
    public async Task IsAllowed_UnknownResourceKind_DeniedByDefault()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("unknown_resource", "id", "action");

        await Assert.That(result).IsFalse();
    }

    // === CheckSettingAccess Convenience Method ===

    [Test]
    public async Task CheckSettingAccess_InstanceScope_ChecksInstanceAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.CheckSettingAccessAsync("deployment.mode", "update");

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task CheckSettingAccess_TenantScope_ChecksLockAndTenantAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _settingsResolver.ResolveWithMetadataAsync("events.require_approval", Arg.Any<SettingContext>(), Arg.Any<CancellationToken>())
            .Returns(new ResolvedSetting { Key = "events.require_approval", IsLocked = false });

        var result = await _service.CheckSettingAccessAsync("events.require_approval", "update", tenantId: TestTenantId);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task CheckSettingAccess_TenantScope_LockedSetting_DeniesToTenantAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _settingsResolver.ResolveWithMetadataAsync("deployment.mode", Arg.Any<SettingContext>(), Arg.Any<CancellationToken>())
            .Returns(new ResolvedSetting { Key = "deployment.mode", IsLocked = true });

        var result = await _service.CheckSettingAccessAsync("deployment.mode", "update", tenantId: TestTenantId);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task CheckSettingAccess_InstanceAdmin_DeniesLockedTenantSetting()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        _settingsResolver.ResolveWithMetadataAsync("deployment.mode", Arg.Any<SettingContext>(), Arg.Any<CancellationToken>())
            .Returns(new ResolvedSetting { Key = "deployment.mode", IsLocked = true });

        var result = await _service.CheckSettingAccessAsync("deployment.mode", "update", tenantId: TestTenantId);

        await Assert.That(result).IsFalse();
    }

    private static Dictionary<string, object> CreateEventContextAttributes() =>
        CreateEventContextAttributes(Guid.NewGuid());

    private static Dictionary<string, object> CreateEventContextAttributes(Guid eventId) => new()
    {
        ["tenantId"] = TestTenantId,
        ["eventId"] = eventId
    };

    private static Dictionary<string, object> CreateVerifiedOrganizerAttributes(
        Guid eventId,
        Guid? userId = null,
        Guid? organizationId = null,
        Guid? groupId = null)
    {
        var attributes = CreateEventContextAttributes(eventId);
        attributes["actorId"] = Guid.NewGuid();
        attributes["organizerActorId"] = Guid.NewGuid();

        if (userId.HasValue)
            attributes["organizerUserId"] = userId.Value;
        if (organizationId.HasValue)
            attributes["organizerOrganizationId"] = organizationId.Value;
        if (groupId.HasValue)
            attributes["organizerGroupId"] = groupId.Value;

        return attributes;
    }

    private void ConfigureEventAuthority(Guid userId, Guid eventId, params string[] permissionCodes)
    {
        _eventAuthoritySnapshotService.GetForUserAndEventsAsync(
                TestTenantId,
                userId,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var requestedEventIds = callInfo.ArgAt<IReadOnlyCollection<Guid>>(2);
                var events = requestedEventIds.ToDictionary(
                    requestedEventId => requestedEventId,
                    requestedEventId => requestedEventId == eventId
                        ? new EventAuthorityForUser(
                            new HashSet<string>(),
                            permissionCodes.ToHashSet(StringComparer.Ordinal),
                            IsOwner: false,
                            IsManager: permissionCodes.Contains(PermissionCodes.EventManageTeam, StringComparer.Ordinal))
                        : new EventAuthorityForUser(
                            new HashSet<string>(),
                            new HashSet<string>(),
                            IsOwner: false,
                            IsManager: false));

                return Task.FromResult(new EventAuthoritySnapshot(TestTenantId, userId, events));
            });
    }
}
