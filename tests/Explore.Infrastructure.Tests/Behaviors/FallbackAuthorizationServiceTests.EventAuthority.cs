using Explore.Infrastructure.Tests.Authorization;
using Explore.Application.Authorization;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Features.Organizations.Requests.Commands;
using Explore.Domain;
using Explore.Domain.Constants;
using NSubstitute;

namespace Explore.Infrastructure.Tests.Behaviors;

public partial class FallbackAuthorizationServiceTests
{
    // === Event-Scoped Resource Context ===

    [Test]
    public async Task IsAllowed_EventChildMissingEventId_DeniesEvenForTenantAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId
        };

        var result = await _service.IsAllowedAsync("islamuevent_event_session", Guid.NewGuid().ToString(), "update", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_EventCreateForAuthenticatedUser_AllowsHandlerPolicyEvaluation()
    {
        var userId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["authorizationPhase"] = "pre_create"
        };

        var result = await _service.IsAllowedAsync("islamuevent_event", "create", "create", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_EventCreateWithoutAuthenticatedUser_Denies()
    {
        _adminContext.UserId.Returns((Guid?)null);
        _adminContext.ResolveUserIdAsync(Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["authorizationPhase"] = "pre_create"
        };

        var result = await _service.IsAllowedAsync("islamuevent_event", "create", "create", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_EventCreateWithDifferentTenant_Denies()
    {
        _adminContext.UserId.Returns(Guid.NewGuid());
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = Guid.NewGuid(),
            ["authorizationPhase"] = "pre_create"
        };

        var result = await _service.IsAllowedAsync("islamuevent_event", "create", "create", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_OrganizationCreateForAuthenticatedUser_AllowsHandlerPolicyEvaluation()
    {
        var userId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["authorizationPhase"] = CreateOrganizationCommand.PreCreateAuthorizationPhase
        };

        var result = await _service.IsAllowedAsync(
            "islamuevent_organization",
            CreateOrganizationCommand.PreCreateResourceId,
            "create",
            attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_OrganizationCreateWithoutAuthenticatedUser_Denies()
    {
        _adminContext.UserId.Returns((Guid?)null);
        _adminContext.ResolveUserIdAsync(Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = TestTenantId,
            ["authorizationPhase"] = CreateOrganizationCommand.PreCreateAuthorizationPhase
        };

        var result = await _service.IsAllowedAsync(
            "islamuevent_organization",
            CreateOrganizationCommand.PreCreateResourceId,
            "create",
            attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_EventChildWithEventContext_AllowsTenantAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = CreateEventContextAttributes();

        var result = await _service.IsAllowedAsync("islamuevent_event_session", Guid.NewGuid().ToString(), "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_UserOwnedEvent_AllowsOwningUserUpdate()
    {
        var userId = Guid.NewGuid();
        var attrs = CreateEventContextAttributes();
        attrs["userId"] = userId;
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_InstanceAdmin_CanModerateEventButCannotEditWithoutEventAuthority()
    {
        var attrs = CreateEventContextAttributes();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        var updateResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, "update", attrs);
        var managementViewResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ViewManagement, attrs);
        var lightModerationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ModerateLight, attrs);
        var heavyModerationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ModerateHeavy, attrs);
        var unmoderationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.Unmoderate, attrs);

        await Assert.That(updateResult).IsFalse();
        await Assert.That(managementViewResult).IsTrue();
        await Assert.That(lightModerationResult).IsTrue();
        await Assert.That(heavyModerationResult).IsTrue();
        await Assert.That(unmoderationResult).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_CanModerateEventButCannotEditWithoutEventAuthority()
    {
        var attrs = CreateEventContextAttributes();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        var updateResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, "update", attrs);
        var managementViewResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ViewManagement, attrs);
        var lightModerationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ModerateLight, attrs);
        var heavyModerationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ModerateHeavy, attrs);
        var unmoderationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.Unmoderate, attrs);

        await Assert.That(updateResult).IsFalse();
        await Assert.That(managementViewResult).IsTrue();
        await Assert.That(lightModerationResult).IsTrue();
        await Assert.That(heavyModerationResult).IsTrue();
        await Assert.That(unmoderationResult).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdminWithOrganizationAdminMembership_CanEditOrganizationEvent()
    {
        var attrs = CreateEventContextAttributes();
        attrs["organizationId"] = TestOrgId;
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_OrganizationAdmin_CanEditButCannotModerateEvent()
    {
        var attrs = CreateEventContextAttributes();
        attrs["organizationId"] = TestOrgId;
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var updateResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, "update", attrs);
        var managementViewResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ViewManagement, attrs);
        var lightModerationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ModerateLight, attrs);
        var heavyModerationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.ModerateHeavy, attrs);
        var unmoderationResult = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, AuthorizationActions.Events.Unmoderate, attrs);

        await Assert.That(updateResult).IsTrue();
        await Assert.That(managementViewResult).IsTrue();
        await Assert.That(lightModerationResult).IsFalse();
        await Assert.That(heavyModerationResult).IsFalse();
        await Assert.That(unmoderationResult).IsFalse();
    }

    [Test]
    public async Task IsAllowed_EventRoleViewPermission_AllowsManagementView()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var attrs = CreateEventContextAttributes(eventId);
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, eventId, PermissionCodes.EventView);

        var result = await _service.IsAllowedAsync("islamuevent_event", eventId.ToString(), AuthorizationActions.Events.ViewManagement, attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_RegularUserWithoutEventAuthority_DeniesManagementView()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var attrs = CreateEventContextAttributes(eventId);
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, eventId);

        var result = await _service.IsAllowedAsync("islamuevent_event", eventId.ToString(), AuthorizationActions.Events.ViewManagement, attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_UserOwnedEvent_DeniesDifferentUserUpdate()
    {
        var currentUserId = Guid.NewGuid();
        var attrs = CreateEventContextAttributes();
        attrs["userId"] = Guid.NewGuid();
        _adminContext.UserId.Returns(currentUserId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(currentUserId, (Guid)attrs["eventId"], PermissionCodes.EventSessionUpdate);

        var result = await _service.IsAllowedAsync("islamuevent_event", attrs["eventId"]!.ToString()!, "update", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_EventChildWithRolePermission_AllowsNonAdmin()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, eventId, PermissionCodes.EventSessionUpdate);

        var attrs = CreateEventContextAttributes(eventId);

        var result = await _service.IsAllowedAsync("islamuevent_event_session", Guid.NewGuid().ToString(), "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_EventChildWithoutRolePermission_DeniesNonAdmin()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, eventId, PermissionCodes.EventSessionUpdate);

        var attrs = CreateEventContextAttributes(eventId);

        var result = await _service.IsAllowedAsync("islamuevent_event_session", Guid.NewGuid().ToString(), "delete", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_EventDayWithRolePermission_AllowsNonAdmin()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, eventId, PermissionCodes.EventDayUpdate);

        var result = await _service.IsAllowedAsync(
            "islamuevent_event_day",
            Guid.NewGuid().ToString(),
            "update",
            CreateEventContextAttributes(eventId));

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_EventAgendaItemWithRolePermission_AllowsNonAdmin()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, eventId, PermissionCodes.EventAgendaItemUpdate);

        var result = await _service.IsAllowedAsync(
            "islamuevent_event_agenda_item",
            Guid.NewGuid().ToString(),
            "update",
            CreateEventContextAttributes(eventId));

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_EventChildMissingEventContext_Denies()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create(
                "islamuevent_event_session",
                Guid.NewGuid().ToString(),
                "update",
                new Dictionary<string, object> { ["tenantId"] = TestTenantId }),
            TestAuthorizationRequest.Create(
                "islamuevent_event_session",
                Guid.NewGuid().ToString(),
                "update",
                CreateEventContextAttributes())
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(2);
        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_EventChildDifferentTenant_DeniesTenantAdmin()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());

        var attrs = new Dictionary<string, object>
        {
            ["tenantId"] = Guid.NewGuid(),
            ["eventId"] = Guid.NewGuid()
        };

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event_session", Guid.NewGuid().ToString(), "update", attrs),
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view")
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(2);
        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_UserOwnedEvent_AllowsOwningUserLifecycleActions()
    {
        var userId = Guid.NewGuid();
        var attrs = CreateEventContextAttributes();
        attrs["userId"] = userId;
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());

        var resourceId = attrs["eventId"]!.ToString()!;
        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, "update", attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, "delete", attrs),
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view")
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(3);
        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_InstanceAdmin_CanModerateEventButCannotEditWithoutEventAuthority()
    {
        var attrs = CreateEventContextAttributes();
        var resourceId = attrs["eventId"]!.ToString()!;
        _adminContext.UserId.Returns((Guid?)null);
        _adminContext.ResolveUserIdAsync(Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, "update", attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.ModerateLight, attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.ModerateHeavy, attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.Unmoderate, attrs),
            TestAuthorizationRequest.Create(ResourceKinds.SupportAccessSession, Guid.NewGuid().ToString(), AuthorizationActions.SupportAccessSessions.ViewAudit, SupportAccessAttributes())
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(5);
        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsTrue();
        await Assert.That(results[3]).IsTrue();
        await Assert.That(results[4]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_TenantAdmin_CanModerateEventButCannotEditWithoutEventAuthority()
    {
        var attrs = CreateEventContextAttributes();
        var resourceId = attrs["eventId"]!.ToString()!;
        _adminContext.UserId.Returns((Guid?)null);
        _adminContext.ResolveUserIdAsync(Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, "update", attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.ModerateLight, attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.ModerateHeavy, attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.Unmoderate, attrs),
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view")
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(5);
        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsTrue();
        await Assert.That(results[3]).IsTrue();
        await Assert.That(results[4]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_OrganizationAdmin_CanEditButCannotModerateEvent()
    {
        var attrs = CreateEventContextAttributes();
        attrs["organizationId"] = TestOrgId;
        var resourceId = attrs["eventId"]!.ToString()!;
        _adminContext.UserId.Returns((Guid?)null);
        _adminContext.ResolveUserIdAsync(Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([TestOrgId]);

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, "update", attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.ModerateLight, attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.ModerateHeavy, attrs),
            TestAuthorizationRequest.Create("islamuevent_event", resourceId, AuthorizationActions.Events.Unmoderate, attrs),
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view")
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(5);
        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsFalse();
        await Assert.That(results[2]).IsFalse();
        await Assert.That(results[3]).IsFalse();
        await Assert.That(results[4]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_EventChildWithRolePermission_AllowsMatchingPermissionOnly()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());
        ConfigureEventAuthority(userId, eventId, PermissionCodes.EventSessionUpdate);

        var attrs = CreateEventContextAttributes(eventId);
        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event_session", Guid.NewGuid().ToString(), "update", attrs),
            TestAuthorizationRequest.Create("islamuevent_event_session", Guid.NewGuid().ToString(), "delete", attrs),
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view")
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(3);
        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsFalse();
        await Assert.That(results[2]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_EventRoleSnapshot_IsResolvedOnceForOptimizedBatch()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());
        ConfigureEventAuthority(userId, eventId, PermissionCodes.EventSessionUpdate);

        var attrs = CreateEventContextAttributes(eventId);
        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event_session", Guid.NewGuid().ToString(), "update", attrs),
            TestAuthorizationRequest.Create("islamuevent_event_session", Guid.NewGuid().ToString(), "delete", attrs),
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view")
        };

        await _service.IsAllowedBatchAsync(checks);

        await _eventAuthoritySnapshotService.Received(1).GetForUserAndEventsAsync(
            TestTenantId,
            userId,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(eventId)),
            Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task IsAllowedBatch_EventRolePermissionForDifferentEvent_DoesNotAuthorizeOtherEvent()
    {
        var userId = Guid.NewGuid();
        var authorizedEventId = Guid.NewGuid();
        var otherEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(new List<Guid>());
        ConfigureEventAuthority(userId, authorizedEventId, PermissionCodes.EventSessionUpdate);

        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create("islamuevent_event_session", Guid.NewGuid().ToString(), "update", CreateEventContextAttributes(authorizedEventId)),
            TestAuthorizationRequest.Create("islamuevent_event_session", Guid.NewGuid().ToString(), "update", CreateEventContextAttributes(otherEventId)),
            TestAuthorizationRequest.Create("islamuevent_notification", Guid.NewGuid().ToString(), "view")
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(3);
        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsFalse();
        await Assert.That(results[2]).IsTrue();
    }
}
