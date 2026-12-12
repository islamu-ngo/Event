using Explore.Infrastructure.Tests.Authorization;
using Explore.Application.Authorization;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Domain;
using Explore.Domain.Constants;
using NSubstitute;

namespace Explore.Infrastructure.Tests.Behaviors;

public partial class FallbackAuthorizationServiceTests
{
    [Test]
    public async Task IsAllowed_EventFuturePhaseActions_DeniedEvenWithDirectOrganizationAuthority()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);
        var attributes = CreateEventContextAttributes();
        attributes["organizationId"] = TestOrgId;

        foreach (var action in new[]
        {
            AuthorizationActions.Events.ManageRegistrations,
            AuthorizationActions.Events.ManageTickets,
            AuthorizationActions.Events.ManageAttendees
        })
        {
            await Assert.That(await _service.IsAllowedAsync(
                ResourceKinds.Event,
                attributes["eventId"].ToString()!,
                action,
                attributes)).IsFalse();
        }
    }

    [Test]
    public async Task IsAllowed_ManageRegistrations_AllowsVerifiedOrganizerControllersAndAssignedRole()
    {
        var userId = Guid.NewGuid();
        var personalEventId = Guid.NewGuid();
        var organizationEventId = Guid.NewGuid();
        var assignedEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        _organizationMemberRepository.HasPermissionInOrganization(TestOrgId, userId, PermissionCodes.EventCreate)
            .Returns(true);
        ConfigureEventAuthority(userId, assignedEventId, PermissionCodes.EventRegistrationManage);

        var personalAttributes = CreateVerifiedOrganizerAttributes(personalEventId, userId: userId);
        var organizationAttributes = CreateVerifiedOrganizerAttributes(organizationEventId, organizationId: TestOrgId);
        var assignedAttributes = CreateEventContextAttributes(assignedEventId);

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            personalEventId.ToString(),
            AuthorizationActions.Events.ManageRegistrations,
            personalAttributes)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            organizationEventId.ToString(),
            AuthorizationActions.Events.ManageRegistrations,
            organizationAttributes)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            assignedEventId.ToString(),
            AuthorizationActions.Events.ManageRegistrations,
            assignedAttributes)).IsTrue();
    }

    [Test]
    public async Task IsAllowed_ManageRegistrations_AllowsVerifiedOrganizerWhoIsAlsoBootstrapAdmin()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _adminContext.GetAdminGroupIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        var attributes = CreateVerifiedOrganizerAttributes(eventId, userId: userId);

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageRegistrationWorkflow,
            attributes)).IsTrue();

        var batch = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(
                ResourceKinds.Event,
                eventId.ToString(),
                AuthorizationActions.Events.ManageRegistrationWorkflow,
                attributes)
        ]);

        await Assert.That(batch).IsEquivalentTo([true]);

        attributes["tenantId"] = Guid.NewGuid();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageRegistrationWorkflow,
            attributes)).IsFalse();

        var crossTenantBatch = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(
                ResourceKinds.Event,
                eventId.ToString(),
                AuthorizationActions.Events.ManageRegistrationWorkflow,
                attributes)
        ]);

        await Assert.That(crossTenantBatch).IsEquivalentTo([false]);

        attributes["tenantId"] = TestTenantId;
        attributes["organizerUserId"] = Guid.NewGuid();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageRegistrationWorkflow,
            attributes)).IsFalse();

        var deniedBatch = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(
                ResourceKinds.Event,
                eventId.ToString(),
                AuthorizationActions.Events.ManageRegistrationWorkflow,
                attributes)
        ]);

        await Assert.That(deniedBatch).IsEquivalentTo([false]);
    }

    [Test]
    public async Task IsAllowed_ManageRegistrations_DeniesContributorUnrelatedControllerAndAdminBypasses()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        var communityContributor = CreateEventContextAttributes(eventId);
        communityContributor["actorId"] = Guid.NewGuid();
        communityContributor["userId"] = userId;
        var unrelatedController = CreateVerifiedOrganizerAttributes(eventId, userId: userId);
        unrelatedController["organizerUserId"] = Guid.NewGuid();

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageRegistrations,
            communityContributor)).IsFalse();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageRegistrations,
            unrelatedController)).IsFalse();

        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageRegistrations,
            CreateEventContextAttributes(eventId))).IsFalse();

        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageRegistrations,
            CreateEventContextAttributes(eventId))).IsFalse();
    }

    [Test]
    public async Task IsAllowedBatch_ManageRegistrations_MatchesSingleDecisionBoundaries()
    {
        var userId = Guid.NewGuid();
        var organizerEventId = Guid.NewGuid();
        var assignedEventId = Guid.NewGuid();
        var communityEventId = Guid.NewGuid();
        var unrelatedEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _adminContext.GetAdminGroupIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _organizationMemberRepository.GetOrganizationIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([]);
        _groupMemberRepository.GetGroupIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([]);
        ConfigureEventAuthority(userId, assignedEventId, PermissionCodes.EventRegistrationManage);

        var communityAttributes = CreateEventContextAttributes(communityEventId);
        communityAttributes["actorId"] = Guid.NewGuid();
        communityAttributes["userId"] = userId;
        var unrelatedAttributes = CreateVerifiedOrganizerAttributes(unrelatedEventId, userId: userId);
        unrelatedAttributes["organizerUserId"] = Guid.NewGuid();

        var results = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(ResourceKinds.Event, organizerEventId.ToString(), AuthorizationActions.Events.ManageRegistrations, CreateVerifiedOrganizerAttributes(organizerEventId, userId: userId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, assignedEventId.ToString(), AuthorizationActions.Events.ManageRegistrations, CreateEventContextAttributes(assignedEventId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, communityEventId.ToString(), AuthorizationActions.Events.ManageRegistrations, communityAttributes),
            TestAuthorizationRequest.Create(ResourceKinds.Event, unrelatedEventId.ToString(), AuthorizationActions.Events.ManageRegistrations, unrelatedAttributes)
        ]);

        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsFalse();
        await Assert.That(results[3]).IsFalse();
    }

    [Test]
    public async Task IsAllowedBatch_ManageRegistrations_DeniesMachineCaller()
    {
        var eventId = Guid.NewGuid();
        _machinePrincipalAccessor.IsMachineCaller.Returns(true);

        var results = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(ResourceKinds.Event, eventId.ToString(), AuthorizationActions.Events.ManageRegistrations, CreateVerifiedOrganizerAttributes(eventId, userId: TestUserId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, Guid.NewGuid().ToString(), AuthorizationActions.Events.ManageRegistrations, CreateEventContextAttributes()),
            TestAuthorizationRequest.Create(ResourceKinds.Event, Guid.NewGuid().ToString(), AuthorizationActions.Events.ManageRegistrations, CreateEventContextAttributes())
        ]);

        await Assert.That(results).IsEquivalentTo([false, false, false]);
    }

    [Test]
    public async Task IsAllowed_RegistrationFormActions_UseRegistrationManagementAuthority()
    {
        var userId = Guid.NewGuid();
        var organizerEventId = Guid.NewGuid();
        var assignedEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, assignedEventId, PermissionCodes.EventRegistrationManage);

        var actions = new[]
        {
            AuthorizationActions.RegistrationForms.View,
            AuthorizationActions.RegistrationForms.Create,
            AuthorizationActions.RegistrationForms.Update,
            AuthorizationActions.RegistrationForms.Delete,
            AuthorizationActions.RegistrationForms.Preflight,
            AuthorizationActions.RegistrationForms.Publish,
            AuthorizationActions.RegistrationForms.ManageRequirements,
            AuthorizationActions.RegistrationForms.Attach,
            AuthorizationActions.RegistrationForms.Detach
        };

        foreach (var action in actions)
        {
            await Assert.That(await _service.IsAllowedAsync(
                ResourceKinds.RegistrationForm,
                Guid.NewGuid().ToString(),
                action,
                CreateVerifiedOrganizerAttributes(organizerEventId, userId: userId))).IsTrue();

            await Assert.That(await _service.IsAllowedAsync(
                ResourceKinds.RegistrationForm,
                Guid.NewGuid().ToString(),
                action,
                CreateEventContextAttributes(assignedEventId))).IsTrue();
        }

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.RegistrationForm,
            Guid.NewGuid().ToString(),
            AuthorizationActions.RegistrationForms.Publish,
            CreateEventContextAttributes())).IsFalse();

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            organizerEventId.ToString(),
            AuthorizationActions.Events.ManageRegistrationWorkflow,
            CreateVerifiedOrganizerAttributes(organizerEventId, userId: userId))).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_RegistrationFormActions_MatchSingleDecisions()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _adminContext.GetAdminGroupIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _organizationMemberRepository.GetOrganizationIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([]);
        _groupMemberRepository.GetGroupIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([]);

        var results = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(ResourceKinds.RegistrationForm, Guid.NewGuid().ToString(), AuthorizationActions.RegistrationForms.View, CreateVerifiedOrganizerAttributes(eventId, userId: userId)),
            TestAuthorizationRequest.Create(ResourceKinds.RegistrationForm, Guid.NewGuid().ToString(), AuthorizationActions.RegistrationForms.Publish, CreateEventContextAttributes(eventId))
        ]);

        await Assert.That(results).IsEquivalentTo([true, false]);
    }

    [Test]
    public async Task IsAllowed_EventUnknownAction_DeniedBeforeInstanceAdminWildcard()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        var attributes = CreateEventContextAttributes();

        var result = await _service.IsAllowedAsync(
            ResourceKinds.Event,
            attributes["eventId"].ToString()!,
            "unsupported-action",
            attributes);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowedBatch_EventFuturePhaseActions_DeniedBeforeInstanceAdminWildcard()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        var attributes = CreateEventContextAttributes();
        var resourceId = attributes["eventId"].ToString()!;
        var checks = new List<AuthorizationRequest>
        {
            TestAuthorizationRequest.Create(ResourceKinds.Event, resourceId, AuthorizationActions.Events.ViewManagement, attributes),
            TestAuthorizationRequest.Create(ResourceKinds.Event, resourceId, AuthorizationActions.Events.ManageRegistrations, attributes),
            TestAuthorizationRequest.Create(ResourceKinds.Event, resourceId, AuthorizationActions.Events.ManageTickets, attributes),
            TestAuthorizationRequest.Create(ResourceKinds.Event, resourceId, AuthorizationActions.Events.ManageAttendees, attributes)
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsFalse();
        await Assert.That(results[2]).IsFalse();
        await Assert.That(results[3]).IsFalse();
    }

    [Test]
    public async Task IsAllowed_OrganizerClaimUsesExplicitActionCatalog()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        var attributes = CreateEventContextAttributes();
        attributes["claimId"] = Guid.NewGuid();
        var resourceId = attributes["eventId"].ToString()!;

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            resourceId,
            AuthorizationActions.Events.ReviewOrganizerClaim,
            attributes)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            resourceId,
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            attributes)).IsFalse();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            resourceId,
            AuthorizationActions.Events.ManageAttendees,
            attributes)).IsFalse();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            resourceId,
            AuthorizationActions.Events.ManagePublicActions,
            attributes)).IsFalse();
    }

    [Test]
    public async Task IsAllowed_WithdrawOrganizerClaim_RequiresClaimantActorControl()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.UserId.Returns(TestUserId);
        var attributes = CreateEventContextAttributes();
        attributes["claimId"] = Guid.NewGuid();

        attributes["claimantUserId"] = TestUserId;
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            attributes["claimId"].ToString()!,
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            attributes)).IsTrue();

        attributes.Remove("claimantUserId");
        attributes["claimantOrganizationId"] = TestOrgId;
        _organizationMemberRepository.HasPermissionInOrganization(
                TestOrgId,
                TestUserId,
                PermissionCodes.EventCreate)
            .Returns(true);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            attributes["claimId"].ToString()!,
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            attributes)).IsTrue();

        attributes.Remove("claimantOrganizationId");
        attributes["claimantGroupId"] = TestGroupId;
        _groupMemberRepository.HasPermissionInGroup(
                TestGroupId,
                TestUserId,
                PermissionCodes.EventCreate)
            .Returns(true);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            attributes["claimId"].ToString()!,
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            attributes)).IsTrue();

        _groupMemberRepository.HasPermissionInGroup(
                TestGroupId,
                TestUserId,
                PermissionCodes.EventCreate)
            .Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            attributes["claimId"].ToString()!,
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            attributes)).IsFalse();

        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        attributes.Remove("claimantGroupId");
        attributes["claimantUserId"] = TestUserId;
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            attributes["claimId"].ToString()!,
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            attributes)).IsFalse();
    }

    [Test]
    public async Task IsAllowed_WithdrawOrganizerClaim_DeniesEventCreateMemberForUnrelatedClaimantActor()
    {
        var unrelatedOrganizationId = Guid.NewGuid();
        var unrelatedGroupId = Guid.NewGuid();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.UserId.Returns(TestUserId);
        _organizationMemberRepository.HasPermissionInOrganization(
                unrelatedOrganizationId,
                TestUserId,
                PermissionCodes.EventCreate)
            .Returns(true);
        _groupMemberRepository.HasPermissionInGroup(
                unrelatedGroupId,
                TestUserId,
                PermissionCodes.EventCreate)
            .Returns(true);
        var organizationClaim = CreateEventContextAttributes();
        organizationClaim["claimantOrganizationId"] = TestOrgId;
        var groupClaim = CreateEventContextAttributes();
        groupClaim["claimantGroupId"] = TestGroupId;

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            Guid.NewGuid().ToString(),
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            organizationClaim)).IsFalse();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            Guid.NewGuid().ToString(),
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            groupClaim)).IsFalse();
    }

    [Test]
    public async Task IsAllowedBatch_WithdrawOrganizerClaim_UsesClaimantOwnerProfileOnly()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.UserId.Returns(TestUserId);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _adminContext.GetAdminGroupIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _organizationMemberRepository.GetOrganizationIdsWhereUserHasPermission(
                TestUserId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([TestOrgId]);
        _groupMemberRepository.GetGroupIdsWhereUserHasPermission(
                TestUserId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([TestGroupId]);
        var personal = CreateEventContextAttributes();
        personal["claimantUserId"] = TestUserId;
        var organization = CreateEventContextAttributes();
        organization["claimantOrganizationId"] = TestOrgId;
        var group = CreateEventContextAttributes();
        group["claimantGroupId"] = TestGroupId;
        var unrelatedOrganization = CreateEventContextAttributes();
        unrelatedOrganization["claimantOrganizationId"] = Guid.NewGuid();
        var unrelatedGroup = CreateEventContextAttributes();
        unrelatedGroup["claimantGroupId"] = Guid.NewGuid();

        var results = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, Guid.NewGuid().ToString(), AuthorizationActions.Events.WithdrawOrganizerClaim, personal),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, Guid.NewGuid().ToString(), AuthorizationActions.Events.WithdrawOrganizerClaim, organization),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, Guid.NewGuid().ToString(), AuthorizationActions.Events.WithdrawOrganizerClaim, group),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, Guid.NewGuid().ToString(), AuthorizationActions.Events.WithdrawOrganizerClaim, unrelatedOrganization),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, Guid.NewGuid().ToString(), AuthorizationActions.Events.WithdrawOrganizerClaim, unrelatedGroup)
        ]);

        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsTrue();
        await Assert.That(results[3]).IsFalse();
        await Assert.That(results[4]).IsFalse();
    }

    [Test]
    public async Task IsAllowed_EventRolePermissionsMatchPublicActionAndOrganizerClaimPolicy()
    {
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(
            userId,
            eventId,
            PermissionCodes.EventManagePublicActions,
            PermissionCodes.EventViewOrganizerClaims);
        var attributes = CreateEventContextAttributes(eventId);
        attributes["claimId"] = Guid.NewGuid();

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManagePublicActions,
            attributes)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            eventId.ToString(),
            AuthorizationActions.Events.ViewOrganizerClaims,
            attributes)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.EventOrganizerClaim,
            eventId.ToString(),
            AuthorizationActions.Events.ReviewOrganizerClaim,
            attributes)).IsFalse();
    }

    [Test]
    public async Task IsAllowedBatch_TenantAdminCanViewAndReviewOrganizerClaims()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        var attributes = CreateEventContextAttributes();
        attributes["claimId"] = Guid.NewGuid();
        var eventId = attributes["eventId"].ToString()!;
        var checks = new[]
        {
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, eventId, AuthorizationActions.Events.ViewOrganizerClaims, attributes),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, eventId, AuthorizationActions.Events.ReviewOrganizerClaim, attributes)
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsTrue();
    }

    [Test]
    public async Task IsAllowed_EventResourceDeniesOrganizerClaimActions()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        var attributes = CreateEventContextAttributes();
        var resourceId = attributes["eventId"].ToString()!;

        foreach (var action in new[]
        {
            AuthorizationActions.Events.ClaimOrganizer,
            AuthorizationActions.Events.WithdrawOrganizerClaim,
            AuthorizationActions.Events.ViewOrganizerClaims,
            AuthorizationActions.Events.ReviewOrganizerClaim
        })
        {
            await Assert.That(await _service.IsAllowedAsync(
                ResourceKinds.Event,
                resourceId,
                action,
                attributes)).IsFalse();
        }
    }

    [Test]
    public async Task IsAllowedBatch_MachineCallerDeniesOrganizerClaimsBeforeAdminWildcard()
    {
        _machinePrincipalAccessor.IsMachineCaller.Returns(true);
        _machinePrincipalAccessor.Current.Returns(new Explore.Application.Authentication.ApiKeyPrincipalContext(
            "instance-admin-key",
            null,
            Explore.Domain.Enums.ExternalApiKeyOwnerType.InstanceAdmin,
            TestInstanceId,
            [ExternalApiKeyScopes.AdminInstance]));
        var attributes = CreateEventContextAttributes();
        var resourceId = attributes["eventId"].ToString()!;
        var checks = new[]
        {
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, resourceId, AuthorizationActions.Events.ClaimOrganizer, attributes),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, resourceId, AuthorizationActions.Events.WithdrawOrganizerClaim, attributes),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, resourceId, AuthorizationActions.Events.ViewOrganizerClaims, attributes),
            TestAuthorizationRequest.Create(ResourceKinds.EventOrganizerClaim, resourceId, AuthorizationActions.Events.ReviewOrganizerClaim, attributes)
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        foreach (var result in results)
        {
            await Assert.That(result).IsFalse();
        }
    }

    [Test]
    [Category("Phase43Ticketing")]
    public async Task IsAllowed_ManageTickets_RequiresVerifiedOrganizerOrExactEventPermission()
    {
        var eventId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        _adminContext.UserId.Returns(organizerUserId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            CreateVerifiedOrganizerAttributes(eventId, userId: organizerUserId))).IsTrue();

        var managerUserId = Guid.NewGuid();
        _adminContext.UserId.Returns(managerUserId);
        ConfigureEventAuthority(managerUserId, eventId, PermissionCodes.EventManageTickets);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            CreateEventContextAttributes(eventId))).IsTrue();

        var updateOnlyUserId = Guid.NewGuid();
        _adminContext.UserId.Returns(updateOnlyUserId);
        ConfigureEventAuthority(updateOnlyUserId, eventId, PermissionCodes.EventUpdate);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            CreateEventContextAttributes(eventId))).IsFalse();

        var contributorUserId = Guid.NewGuid();
        _adminContext.UserId.Returns(contributorUserId);
        ConfigureEventAuthority(contributorUserId, eventId);
        var contributor = CreateEventContextAttributes(eventId);
        contributor["actorId"] = Guid.NewGuid();
        contributor["userId"] = contributorUserId;
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            contributor)).IsFalse();

        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            CreateEventContextAttributes(eventId))).IsFalse();

        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            CreateEventContextAttributes(eventId))).IsFalse();
    }

    [Test]
    [Category("Phase43Ticketing")]
    public async Task IsAllowed_ManageTickets_DeniesMissingAndCrossEventContext()
    {
        var userId = Guid.NewGuid();
        var authorizedEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        ConfigureEventAuthority(userId, authorizedEventId, PermissionCodes.EventManageTickets);

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            authorizedEventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            new Dictionary<string, object> { ["eventId"] = authorizedEventId })).IsFalse();

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            authorizedEventId.ToString(),
            AuthorizationActions.Events.ManageTickets,
            CreateEventContextAttributes(Guid.NewGuid()))).IsFalse();
    }

    [Test]
    [Category("Phase43Ticketing")]
    public async Task IsAllowedBatch_ManageTickets_MatchesParentEventAuthorityBoundaries()
    {
        var userId = Guid.NewGuid();
        var organizerEventId = Guid.NewGuid();
        var assignedEventId = Guid.NewGuid();
        var contributorEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _adminContext.GetAdminGroupIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _organizationMemberRepository.GetOrganizationIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([]);
        _groupMemberRepository.GetGroupIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventCreate,
                Arg.Any<CancellationToken>())
            .Returns([]);
        ConfigureEventAuthority(userId, assignedEventId, PermissionCodes.EventManageTickets);

        var contributorAttributes = CreateEventContextAttributes(contributorEventId);
        contributorAttributes["actorId"] = Guid.NewGuid();
        contributorAttributes["userId"] = userId;

        var results = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(ResourceKinds.Event, organizerEventId.ToString(), AuthorizationActions.Events.ManageTickets, CreateVerifiedOrganizerAttributes(organizerEventId, userId: userId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, assignedEventId.ToString(), AuthorizationActions.Events.ManageTickets, CreateEventContextAttributes(assignedEventId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, contributorEventId.ToString(), AuthorizationActions.Events.ManageTickets, contributorAttributes),
            TestAuthorizationRequest.Create(ResourceKinds.Event, assignedEventId.ToString(), AuthorizationActions.Events.ManageTickets, new Dictionary<string, object> { ["eventId"] = assignedEventId }),
            TestAuthorizationRequest.Create(ResourceKinds.Event, assignedEventId.ToString(), AuthorizationActions.Events.ManageTickets, CreateEventContextAttributes(Guid.NewGuid()))
        ]);

        await Assert.That(results).IsEquivalentTo([true, true, false, false, false]);
    }

    [Test]
    [Category("PaidEventCommerceAuthorization")]
    public async Task IsAllowed_ManagePaidEventCommerce_AllowsOnlyExactOrganizerFinanceControllers()
    {
        const string action = AuthorizationActions.Events.ManagePaidEventCommerce;
        var userId = Guid.NewGuid();
        var personalEventId = Guid.NewGuid();
        var organizationEventId = Guid.NewGuid();
        var groupEventId = Guid.NewGuid();
        var assignedEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _organizationMemberRepository.HasPermissionInOrganization(TestOrgId, userId, PermissionCodes.EventManageFinance)
            .Returns(true);
        _groupMemberRepository.HasPermissionInGroup(TestGroupId, userId, PermissionCodes.EventManageFinance)
            .Returns(true);
        ConfigureEventAuthority(userId, assignedEventId, PermissionCodes.EventManageFinance);

        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            personalEventId.ToString(),
            action,
            CreateVerifiedOrganizerAttributes(personalEventId, userId: userId))).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            organizationEventId.ToString(),
            action,
            CreateVerifiedOrganizerAttributes(organizationEventId, organizationId: TestOrgId))).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            groupEventId.ToString(),
            action,
            CreateVerifiedOrganizerAttributes(groupEventId, groupId: TestGroupId))).IsTrue();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            assignedEventId.ToString(),
            action,
            CreateEventContextAttributes(assignedEventId))).IsFalse();
    }

    [Test]
    [Category("PaidEventCommerceAuthorization")]
    public async Task IsAllowed_ManagePaidEventCommerce_DeniesAdminContributorMissingAndAmbiguousOrganizerContext()
    {
        const string action = AuthorizationActions.Events.ManagePaidEventCommerce;
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _organizationMemberRepository.HasPermissionInOrganization(TestOrgId, userId, PermissionCodes.EventManageFinance)
            .Returns(true);

        var contributor = CreateEventContextAttributes(eventId);
        contributor["actorId"] = Guid.NewGuid();
        contributor["userId"] = userId;
        var ambiguous = CreateVerifiedOrganizerAttributes(eventId, userId: userId, organizationId: TestOrgId);

        await Assert.That(await _service.IsAllowedAsync(ResourceKinds.Event, eventId.ToString(), action, contributor)).IsFalse();
        await Assert.That(await _service.IsAllowedAsync(ResourceKinds.Event, eventId.ToString(), action, ambiguous)).IsFalse();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            action,
            new Dictionary<string, object> { ["eventId"] = eventId })).IsFalse();

        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        await Assert.That(await _service.IsAllowedAsync(ResourceKinds.Event, eventId.ToString(), action, CreateEventContextAttributes(eventId))).IsFalse();

        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        await Assert.That(await _service.IsAllowedAsync(ResourceKinds.Event, eventId.ToString(), action, CreateEventContextAttributes(eventId))).IsFalse();
        await Assert.That(await _service.IsAllowedAsync(
            ResourceKinds.Event,
            eventId.ToString(),
            action,
            CreateVerifiedOrganizerAttributes(eventId, userId: userId))).IsTrue();
    }

    [Test]
    [Category("PaidEventCommerceAuthorization")]
    public async Task IsAllowedBatch_ManagePaidEventCommerce_MatchesSingleDecisionBoundaries()
    {
        const string action = AuthorizationActions.Events.ManagePaidEventCommerce;
        var userId = Guid.NewGuid();
        var personalEventId = Guid.NewGuid();
        var organizationEventId = Guid.NewGuid();
        var assignedEventId = Guid.NewGuid();
        var ambiguousEventId = Guid.NewGuid();
        _adminContext.UserId.Returns(userId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _adminContext.GetAdminGroupIdsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _organizationMemberRepository.GetOrganizationIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventManageFinance,
                Arg.Any<CancellationToken>())
            .Returns([TestOrgId]);
        _groupMemberRepository.GetGroupIdsWhereUserHasPermission(
                userId,
                PermissionCodes.EventManageFinance,
                Arg.Any<CancellationToken>())
            .Returns([TestGroupId]);
        ConfigureEventAuthority(userId, assignedEventId, PermissionCodes.EventManageFinance);
        var ambiguous = CreateVerifiedOrganizerAttributes(ambiguousEventId, userId: userId, organizationId: TestOrgId);

        var results = await _service.IsAllowedBatchAsync(
        [
            TestAuthorizationRequest.Create(ResourceKinds.Event, personalEventId.ToString(), action, CreateVerifiedOrganizerAttributes(personalEventId, userId: userId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, organizationEventId.ToString(), action, CreateVerifiedOrganizerAttributes(organizationEventId, organizationId: TestOrgId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, assignedEventId.ToString(), action, CreateEventContextAttributes(assignedEventId)),
            TestAuthorizationRequest.Create(ResourceKinds.Event, ambiguousEventId.ToString(), action, ambiguous),
            TestAuthorizationRequest.Create(ResourceKinds.Event, Guid.NewGuid().ToString(), action, CreateVerifiedOrganizerAttributes(Guid.NewGuid(), groupId: Guid.NewGuid()))
        ]);

        await Assert.That(results).IsEquivalentTo([true, true, false, false, false]);
    }
}
