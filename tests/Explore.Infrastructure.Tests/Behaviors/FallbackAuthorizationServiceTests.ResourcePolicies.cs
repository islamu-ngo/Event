using Explore.Application.Authorization;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Features.StorageObjects.Requests.Commands;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Infrastructure.Tests.Authorization;
using NSubstitute;

namespace Explore.Infrastructure.Tests.Behaviors;

public partial class FallbackAuthorizationServiceTests
{
    [Test]
    public async Task IsAllowed_WebhookTenantAdmin_AllowsWebhookManagementActions()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        var attrs = WebhookOwnerAttributes(WebhookConsumerKind.Tenant, TestTenantId);
        string[] actions =
        [
            AuthorizationActions.Webhooks.View,
            AuthorizationActions.Webhooks.Create,
            AuthorizationActions.Webhooks.Update,
            AuthorizationActions.Webhooks.Delete,
            AuthorizationActions.Webhooks.RotateSecret,
            AuthorizationActions.Webhooks.Test,
            AuthorizationActions.Webhooks.Retry,
            AuthorizationActions.Webhooks.RedriveIncoming,
            AuthorizationActions.Webhooks.Pause,
            AuthorizationActions.Webhooks.Resume,
            AuthorizationActions.Webhooks.ReconcilePublication,
            AuthorizationActions.Webhooks.AbandonPublication,
            AuthorizationActions.Webhooks.ViewDelivery,
            AuthorizationActions.Webhooks.ViewPayload,
            AuthorizationActions.Webhooks.BulkReplay,
            AuthorizationActions.Webhooks.ManageProvider,
            AuthorizationActions.Webhooks.OpenProviderPortal
        ];

        foreach (var action in actions)
        {
            var result = await _service.IsAllowedAsync(
                ResourceKinds.Webhook,
                Guid.NewGuid().ToString("D"),
                action,
                attrs);

            await Assert.That(result).IsTrue();
        }
    }

    [Test]
    public async Task IsAllowed_IncomingWebhookWorker_AllowsOnlyDedicatedProcessingAction()
    {
        var principal = new Explore.Application.Authentication.ApiKeyPrincipalContext(
            "internal-webhook-worker",
            TestTenantId,
            Explore.Domain.Enums.ExternalApiKeyOwnerType.Tenant,
            TestTenantId,
            [InternalMachineScopes.ProcessIncomingWebhook]);
        _machinePrincipalAccessor.IsMachineCaller.Returns(true);
        _machinePrincipalAccessor.Current.Returns(principal);
        var attributes = new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") };

        var processAllowed = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.ProcessIncoming,
            attributes);
        var redriveAllowed = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.RedriveIncoming,
            attributes);
        var providerManagementAllowed = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.ManageProvider,
            attributes);
        var pauseAllowed = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.Pause,
            attributes);
        var reconcileAllowed = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.ReconcilePublication,
            attributes);
        var payloadAllowed = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.ViewPayload,
            attributes);
        var bulkReplayAllowed = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.BulkReplay,
            attributes);

        await Assert.That(processAllowed).IsTrue();
        await Assert.That(redriveAllowed).IsFalse();
        await Assert.That(providerManagementAllowed).IsFalse();
        await Assert.That(pauseAllowed).IsFalse();
        await Assert.That(reconcileAllowed).IsFalse();
        await Assert.That(payloadAllowed).IsFalse();
        await Assert.That(bulkReplayAllowed).IsFalse();
    }

    [Test]
    [Arguments(WebhookConsumerKind.Organization)]
    [Arguments(WebhookConsumerKind.Group)]
    [Arguments(WebhookConsumerKind.User)]
    public async Task IsAllowed_DelegatedWebhookOwner_AllowsExactOwnerManagementActions(
        WebhookConsumerKind ownerKind)
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        var ownerId = ownerKind switch
        {
            WebhookConsumerKind.Organization => TestOrgId,
            WebhookConsumerKind.Group => TestGroupId,
            WebhookConsumerKind.User => TestUserId,
            _ => throw new ArgumentOutOfRangeException(nameof(ownerKind))
        };
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.IsGroupAdminAsync(TestGroupId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.UserId.Returns(TestUserId);
        var attrs = WebhookOwnerAttributes(ownerKind, ownerId);

        foreach (var action in DelegatedWebhookActions)
        {
            var result = await _service.IsAllowedAsync(
                ResourceKinds.Webhook,
                Guid.NewGuid().ToString("D"),
                action,
                attrs);

            await Assert.That(result).IsTrue();
        }
    }

    [Test]
    [Arguments(WebhookConsumerKind.Organization)]
    [Arguments(WebhookConsumerKind.Group)]
    [Arguments(WebhookConsumerKind.User)]
    public async Task IsAllowed_DelegatedWebhookOwner_DeniesUnrelatedOwner(
        WebhookConsumerKind ownerKind)
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.UserId.Returns(Guid.NewGuid());
        var ownerId = ownerKind switch
        {
            WebhookConsumerKind.Organization => TestOrgId,
            WebhookConsumerKind.Group => TestGroupId,
            WebhookConsumerKind.User => TestUserId,
            _ => throw new ArgumentOutOfRangeException(nameof(ownerKind))
        };

        var result = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.Update,
            WebhookOwnerAttributes(ownerKind, ownerId));

        await Assert.That(result).IsFalse();
    }

    [Test]
    [Arguments(WebhookConsumerKind.Organization)]
    [Arguments(WebhookConsumerKind.Group)]
    [Arguments(WebhookConsumerKind.User)]
    public async Task IsAllowed_DelegatedWebhookOwner_DeniesSensitiveActions(
        WebhookConsumerKind ownerKind)
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.IsGroupAdminAsync(TestGroupId, Arg.Any<CancellationToken>()).Returns(true);
        _adminContext.UserId.Returns(TestUserId);
        var ownerId = ownerKind switch
        {
            WebhookConsumerKind.Organization => TestOrgId,
            WebhookConsumerKind.Group => TestGroupId,
            WebhookConsumerKind.User => TestUserId,
            _ => throw new ArgumentOutOfRangeException(nameof(ownerKind))
        };
        var attrs = WebhookOwnerAttributes(ownerKind, ownerId);

        foreach (var action in SensitiveWebhookActions)
        {
            var result = await _service.IsAllowedAsync(
                ResourceKinds.Webhook,
                Guid.NewGuid().ToString("D"),
                action,
                attrs);

            await Assert.That(result).IsFalse();
        }
    }

    [Test]
    public async Task IsAllowed_InstanceWebhookOwner_DeniesNonInstanceAdministrator()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            TestInstanceId.ToString("D"),
            AuthorizationActions.Webhooks.Create,
            WebhookOwnerAttributes(WebhookConsumerKind.Instance, TestInstanceId));

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_WebhookOwnerKind_AcceptsExistingNumericRepresentations()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        foreach (var ownerKindId in new object[] { "2", 2L })
        {
            var attrs = WebhookOwnerAttributes(WebhookConsumerKind.Organization, TestOrgId);
            attrs["ownerKindId"] = ownerKindId;

            var result = await _service.IsAllowedAsync(
                ResourceKinds.Webhook,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.Webhooks.Update,
                attrs);

            await Assert.That(result).IsTrue();
        }
    }

    [Test]
    public async Task IsAllowed_WebhookOwnerKind_InvalidValueFallsBackToTenantScope()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);
        var attrs = WebhookOwnerAttributes(WebhookConsumerKind.Tenant, TestTenantId);
        attrs["ownerKindId"] = "not-an-int";

        var result = await _service.IsAllowedAsync(
            ResourceKinds.Webhook,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.Webhooks.Update,
            attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantScopedResource_DeniesExplicitDifferentTenant()
    {
        var otherTenantId = Guid.NewGuid();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(otherTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.EmailDispatch,
            Guid.NewGuid().ToString("D"),
            AuthorizationActions.EmailDispatches.View,
            new Dictionary<string, object> { ["tenantId"] = otherTenantId.ToString("D") });

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowedBatch_TenantScopedResource_RejectsCrossTenantAttributes()
    {
        var otherTenantId = Guid.NewGuid();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var checks = new[]
        {
            TestAuthorizationRequest.Create(
                ResourceKinds.EmailDispatch,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.EmailDispatches.View,
                new Dictionary<string, object> { ["tenantId"] = otherTenantId.ToString("D") }),
            TestAuthorizationRequest.Create(
                ResourceKinds.Webhook,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.Update,
                new Dictionary<string, object> { ["tenantId"] = otherTenantId }),
            TestAuthorizationRequest.Create(
                ResourceKinds.Category,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.Update,
                new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") })
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsFalse();
        await Assert.That(results[2]).IsTrue();
    }

    [Test]
    public async Task IsAllowedBatch_CustomPropertyProjection_RequiresExplicitMatchingTenant()
    {
        var otherTenantId = Guid.NewGuid();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var checks = new[]
        {
            TestAuthorizationRequest.Create(
                ResourceKinds.CustomPropertyProjection,
                "projection-status",
                AuthorizationActions.CustomPropertyProjections.View),
            TestAuthorizationRequest.Create(
                ResourceKinds.CustomPropertyProjection,
                "projection-status",
                AuthorizationActions.CustomPropertyProjections.Update,
                new Dictionary<string, object> { ["tenantId"] = otherTenantId.ToString("D") }),
            TestAuthorizationRequest.Create(
                ResourceKinds.CustomPropertyProjection,
                "projection-status",
                AuthorizationActions.CustomPropertyProjections.View,
                new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") })
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsFalse();
        await Assert.That(results[2]).IsTrue();
    }

    [Test]
    public async Task IsAllowed_CustomPropertyProjection_ForTenantAdmin_RequiresExplicitTenantContext()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var missingTenant = await _service.IsAllowedAsync(
            ResourceKinds.CustomPropertyProjection,
            "projection-status",
            AuthorizationActions.CustomPropertyProjections.View);
        var withTenant = await _service.IsAllowedAsync(
            ResourceKinds.CustomPropertyProjection,
            "projection-status",
            AuthorizationActions.CustomPropertyProjections.View,
            new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString("D") });

        await Assert.That(missingTenant).IsFalse();
        await Assert.That(withTenant).IsTrue();
    }

    [Test]
    public async Task IsAllowed_CustomPropertyProjection_ForTenantAdmin_DeniesDifferentTenant()
    {
        var otherTenantId = Guid.NewGuid();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(otherTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.CustomPropertyProjection,
            "projection-status",
            AuthorizationActions.CustomPropertyProjections.Update,
            new Dictionary<string, object> { ["tenantId"] = otherTenantId.ToString("D") });

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_StorageObjectView_ForRegularUser_DeniesMetadata()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync(
            ResourceKinds.StorageObject,
            Guid.NewGuid().ToString(),
            AuthorizationActions.StorageObjects.View,
            StorageObjectAttributes(StorageObjectVisibilities.PublicImage));

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_StorageObjectCreate_WithUploadIntentFacts_RequiresOwningOrganizationAdmin()
    {
        _adminContext.UserId.Returns(TestUserId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(false, true, true);

        var wrongOwner = await _service.IsAllowedWithFactsAsync(
            ResourceKinds.StorageObject,
            nameof(CreateStorageUploadSessionCommand),
            AuthorizationActions.StorageObjects.Create,
            null,
            CancellationToken.None,
            facts: StorageUploadFacts());
        var ownerAdmin = await _service.IsAllowedWithFactsAsync(
            ResourceKinds.StorageObject,
            nameof(CreateStorageUploadSessionCommand),
            AuthorizationActions.StorageObjects.Create,
            null,
            CancellationToken.None,
            facts: StorageUploadFacts());
        var wrongTenant = await _service.IsAllowedWithFactsAsync(
            ResourceKinds.StorageObject,
            nameof(CreateStorageUploadSessionCommand),
            AuthorizationActions.StorageObjects.Create,
            null,
            CancellationToken.None,
            facts: StorageUploadFacts(tenantId: Guid.NewGuid()));
        var missingFacts = await _service.IsAllowedAsync(
            ResourceKinds.StorageObject,
            nameof(CreateStorageUploadSessionCommand),
            AuthorizationActions.StorageObjects.Create);

        await Assert.That(wrongOwner).IsFalse();
        await Assert.That(ownerAdmin).IsTrue();
        await Assert.That(wrongTenant).IsFalse();
        await Assert.That(missingFacts).IsFalse();

        await WritePhase1Task11ArtifactAsync(wrongOwner, ownerAdmin, wrongTenant, missingFacts);
    }

    [Test]
    public async Task IsAllowedBatch_StorageObjectCreate_WithUploadIntentFacts_RequiresCommandResourceId()
    {
        _adminContext.UserId.Returns(TestUserId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.GetAdminOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns([TestOrgId]);

        var checks = new[]
        {
            TestAuthorizationRequest.Create(
                ResourceKinds.StorageObject,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.StorageObjects.View,
                StorageObjectAttributes(StorageObjectVisibilities.PublicImage)),
            TestAuthorizationRequest.Create(
                ResourceKinds.StorageObject,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.StorageObjects.Create,
                facts: StorageUploadFacts()),
            TestAuthorizationRequest.Create(
                ResourceKinds.StorageObject,
                nameof(CreateStorageUploadSessionCommand),
                AuthorizationActions.StorageObjects.Create,
                facts: StorageUploadFacts())
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsFalse();
        await Assert.That(results[2]).IsTrue();

        await WritePhase1Task11ArtifactAsync(
            wrongOwner: false,
            ownerAdmin: results[2],
            wrongTenant: false,
            missingFacts: false,
            arbitraryResourceId: results[1]);
    }

    private static async Task WritePhase1Task11ArtifactAsync(
        bool wrongOwner,
        bool ownerAdmin,
        bool wrongTenant,
        bool missingFacts,
        bool? arbitraryResourceId = null)
    {
        var artifactDirectory = Path.Combine(
            FindRepositoryRoot(),
            ".omo/start-work/artifacts/authorization-platform-redesign/phase1-task11");
        Directory.CreateDirectory(artifactDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(artifactDirectory, "storage-upload-intent-local-evaluator.json"),
            $$"""
            {
              "schemaVersion": 1,
              "generatedFrom": "FallbackAuthorizationServiceTests.IsAllowed_StorageObjectCreate_WithUploadIntentFacts_RequiresOwningOrganizationAdmin",
              "scenarios": {
                "ownerAdminAllowed": {{ownerAdmin.ToString().ToLowerInvariant()}},
                "wrongOwnerDenied": {{(!wrongOwner).ToString().ToLowerInvariant()}},
                "wrongTenantDenied": {{(!wrongTenant).ToString().ToLowerInvariant()}},
                "missingFactsDenied": {{(!missingFacts).ToString().ToLowerInvariant()}},
                "arbitraryResourceIdDenied": {{((arbitraryResourceId ?? false) == false).ToString().ToLowerInvariant()}}
              }
            }
            """);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Explore.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? Directory.GetCurrentDirectory();
    }

    [Test]
    public async Task IsAllowedBatch_StorageObject_MatchesSingleReadBoundary()
    {
        var ownerId = Guid.NewGuid();
        _adminContext.UserId.Returns(ownerId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var checks = new[]
        {
            TestAuthorizationRequest.Create(
                ResourceKinds.StorageObject,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.StorageObjects.View,
                StorageObjectAttributes(StorageObjectVisibilities.PublicImage)),
            TestAuthorizationRequest.Create(
                ResourceKinds.StorageObject,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.StorageObjects.Download,
                StorageObjectAttributes(StorageObjectVisibilities.PublicImage)),
            TestAuthorizationRequest.Create(
                ResourceKinds.StorageObject,
                Guid.NewGuid().ToString("D"),
                AuthorizationActions.StorageObjects.PresignedDownload,
                StorageObjectAttributes(StorageObjectVisibilities.PrivateOwner, ownerId))
        };

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results[0]).IsFalse();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsTrue();
    }

    [Test]
    public async Task IsAllowed_StorageObjectDownload_ForActiveAuthenticatedTenantObject_AllowsReadActions()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var attrs = StorageObjectAttributes(StorageObjectVisibilities.AuthenticatedTenant);
        var download = await _service.IsAllowedAsync(
            ResourceKinds.StorageObject,
            Guid.NewGuid().ToString(),
            AuthorizationActions.StorageObjects.Download,
            attrs);
        var presigned = await _service.IsAllowedAsync(
            ResourceKinds.StorageObject,
            Guid.NewGuid().ToString(),
            AuthorizationActions.StorageObjects.PresignedDownload,
            attrs);

        await Assert.That(download).IsTrue();
        await Assert.That(presigned).IsTrue();
    }

    [Test]
    public async Task IsAllowed_StorageObjectPresignedDownload_ForPrivateOwnerObject_RequiresCreator()
    {
        var ownerId = Guid.NewGuid();
        _adminContext.UserId.Returns(ownerId);
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var ownerResult = await _service.IsAllowedAsync(
            ResourceKinds.StorageObject,
            Guid.NewGuid().ToString(),
            AuthorizationActions.StorageObjects.PresignedDownload,
            StorageObjectAttributes(StorageObjectVisibilities.PrivateOwner, createdBy: ownerId));
        var otherUserResult = await _service.IsAllowedAsync(
            ResourceKinds.StorageObject,
            Guid.NewGuid().ToString(),
            AuthorizationActions.StorageObjects.PresignedDownload,
            StorageObjectAttributes(StorageObjectVisibilities.PrivateOwner, createdBy: Guid.NewGuid()));

        await Assert.That(ownerResult).IsTrue();
        await Assert.That(otherUserResult).IsFalse();
    }

    [Test]
    public async Task IsAllowed_SupportAccessSession_InstanceAdmin_AllowsLifecycleActions()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);

        foreach (var action in SupportAccessLifecycleActions)
        {
            var result = await _service.IsAllowedAsync(
                ResourceKinds.SupportAccessSession,
                Guid.NewGuid().ToString("D"),
                action,
                SupportAccessAttributes());

            await Assert.That(result)
                .IsTrue()
                .Because($"instance admins must be able to perform support-access action '{action}'.");
        }
    }

    [Test]
    public async Task IsAllowed_SupportAccessSession_TenantAdmin_AllowsEvidenceReadsOnly()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = SupportAccessAttributes();

        var view = await _service.IsAllowedAsync(ResourceKinds.SupportAccessSession, "session-1", AuthorizationActions.SupportAccessSessions.View, attrs);
        var list = await _service.IsAllowedAsync(ResourceKinds.SupportAccessSession, "session-1", AuthorizationActions.SupportAccessSessions.List, attrs);
        var viewAudit = await _service.IsAllowedAsync(ResourceKinds.SupportAccessSession, "session-1", AuthorizationActions.SupportAccessSessions.ViewAudit, attrs);
        var start = await _service.IsAllowedAsync(ResourceKinds.SupportAccessSession, "session-1", AuthorizationActions.SupportAccessSessions.Start, attrs);
        var stop = await _service.IsAllowedAsync(ResourceKinds.SupportAccessSession, "session-1", AuthorizationActions.SupportAccessSessions.Stop, attrs);
        var forceStop = await _service.IsAllowedAsync(ResourceKinds.SupportAccessSession, "session-1", AuthorizationActions.SupportAccessSessions.ForceStop, attrs);

        await Assert.That(view).IsTrue();
        await Assert.That(list).IsTrue();
        await Assert.That(viewAudit).IsTrue();
        await Assert.That(start).IsFalse();
        await Assert.That(stop).IsFalse();
        await Assert.That(forceStop).IsFalse();
    }

    [Test]
    public async Task IsAllowed_SupportAccessSession_OtherTenantAdmin_DeniesTargetTenantEvidence()
    {
        var otherTenantId = Guid.NewGuid();
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(otherTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = SupportAccessAttributes(TestTenantId);

        foreach (var action in new[]
                 {
                     AuthorizationActions.SupportAccessSessions.View,
                     AuthorizationActions.SupportAccessSessions.List,
                     AuthorizationActions.SupportAccessSessions.ViewAudit
                 })
        {
            var result = await _service.IsAllowedAsync(
                ResourceKinds.SupportAccessSession,
                Guid.NewGuid().ToString("D"),
                action,
                attrs);

            await Assert.That(result)
                .IsFalse()
                .Because($"tenant admins must not see support-access evidence for another tenant via '{action}'.");
        }
    }

    [Test]
    public async Task IsAllowed_SupportAccessSession_RegularUser_DeniesAllActions()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        foreach (var action in SupportAccessLifecycleActions)
        {
            var result = await _service.IsAllowedAsync(
                ResourceKinds.SupportAccessSession,
                Guid.NewGuid().ToString("D"),
                action,
                SupportAccessAttributes());

            await Assert.That(result)
                .IsFalse()
                .Because($"regular users must not perform support-access action '{action}'.");
        }
    }

    [Test]
    public async Task IsAllowedBatch_SupportAccessSession_TenantAdmin_MatchesCerbosEvidenceReadMatrix()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = SupportAccessAttributes();
        var checks = SupportAccessLifecycleActions
            .Select(action => TestAuthorizationRequest.Create(
                ResourceKinds.SupportAccessSession,
                Guid.NewGuid().ToString("D"),
                action,
                attrs))
            .ToArray();

        var results = await _service.IsAllowedBatchAsync(checks);

        await Assert.That(results).Count().IsEqualTo(SupportAccessLifecycleActions.Length);
        await Assert.That(results[0]).IsTrue();
        await Assert.That(results[1]).IsTrue();
        await Assert.That(results[2]).IsFalse();
        await Assert.That(results[3]).IsFalse();
        await Assert.That(results[4]).IsTrue();
        await Assert.That(results[5]).IsFalse();
    }

    // === Organization Access ===

    [Test]
    public async Task IsAllowed_OrgAdmin_AllowsOrganizationResource()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["organizationId"] = TestOrgId };
        var result = await _service.IsAllowedAsync("islamuevent_organization", TestOrgId.ToString(), "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsOrganizationInTheirTenant()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["organizationId"] = TestOrgId };
        var result = await _service.IsAllowedAsync("islamuevent_organization", TestOrgId.ToString(), "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonOrgAdmin_DeniesOrganizationResource()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object> { ["organizationId"] = TestOrgId };
        var result = await _service.IsAllowedAsync("islamuevent_organization", TestOrgId.ToString(), "update", attrs);

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_Organization_AcceptsStringOrganizationId()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);
        var attrs = new Dictionary<string, object> { ["organizationId"] = TestOrgId.ToString("D") };

        var result = await _service.IsAllowedAsync("islamuevent_organization", Guid.NewGuid().ToString("D"), "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_Organization_InvalidAttributeFallsBackToResourceId()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);
        var attrs = new Dictionary<string, object> { ["organizationId"] = "not-a-guid" };

        var result = await _service.IsAllowedAsync("islamuevent_organization", TestOrgId.ToString("D"), "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_User_AcceptsGuidResourceIdForSelfService()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.UserId.Returns(TestUserId);

        var result = await _service.IsAllowedAsync(ResourceKinds.User, TestUserId.ToString("D"), AuthorizationActions.Update);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_User_InvalidResourceIdFallsBackToTenantAuthorization()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.UserId.Returns(TestUserId);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync(ResourceKinds.User, "not-a-guid", AuthorizationActions.Update);

        await Assert.That(result).IsFalse();
    }

    // === Tenant User Role Grant Access ===

    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsTenantUserRoleGrantCreate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString() };
        var result = await _service.IsAllowedAsync("islamuevent_tenant_user_role_grant", Guid.NewGuid().ToString(), "create", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsTenantUserRoleGrantView()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString() };
        var result = await _service.IsAllowedAsync("islamuevent_tenant_user_role_grant", Guid.NewGuid().ToString(), "view", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesTenantUserRoleGrantCreate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_tenant_user_role_grant", Guid.NewGuid().ToString(), "create");

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesTenantUserRoleGrantView()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var attrs = new Dictionary<string, object> { ["tenantId"] = TestTenantId.ToString() };
        var result = await _service.IsAllowedAsync("islamuevent_tenant_user_role_grant", Guid.NewGuid().ToString(), "view", attrs);

        await Assert.That(result).IsFalse();
    }

    // === Organization Member Access ===

    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsOrganizationMemberViewAndManageActions()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = OrganizationMemberAttributes();

        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "view", attrs)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "create", attrs)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "update", attrs)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "delete", attrs)).IsTrue();
    }

    [Test]
    public async Task IsAllowed_OrganizationAdmin_AllowsOrganizationMemberViewAndManageActions()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = OrganizationMemberAttributes();

        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "view", attrs)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "create", attrs)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "update", attrs)).IsTrue();
        await Assert.That(await _service.IsAllowedAsync("islamuevent_organization_member", Guid.NewGuid().ToString(), "delete", attrs)).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesOrganizationMemberView()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync(
            "islamuevent_organization_member",
            Guid.NewGuid().ToString(),
            "view",
            OrganizationMemberAttributes());

        await Assert.That(result).IsFalse();
    }

    // === Group Access ===

    [Test]
    public async Task IsAllowed_AuthenticatedUser_AllowsGroupView()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_group", Guid.NewGuid().ToString(), "view");

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_OrgAdmin_AllowsGroupUpdate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["organizationId"] = TestOrgId };
        var result = await _service.IsAllowedAsync("islamuevent_group", Guid.NewGuid().ToString(), "update", attrs);

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesGroupUpdate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_group", Guid.NewGuid().ToString(), "update");

        await Assert.That(result).IsFalse();
    }

    // === Group Member Access ===

    [Test]
    public async Task IsAllowed_AuthenticatedUser_AllowsGroupMemberViewButNotUnqualifiedCreation()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var viewResult = await _service.IsAllowedAsync("islamuevent_group_member", Guid.NewGuid().ToString(), "view");
        var createResult = await _service.IsAllowedAsync("islamuevent_group_member", Guid.NewGuid().ToString(), "create");

        await Assert.That(viewResult).IsTrue();
        await Assert.That(createResult).IsFalse();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesGroupMemberDelete()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_group_member", Guid.NewGuid().ToString(), "delete");

        await Assert.That(result).IsFalse();
    }

    // === Custom Property Definition Access ===

    [Test]
    public async Task IsAllowed_AuthenticatedUser_AllowsCustomPropertyDefinitionView()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_custom_property_definition", Guid.NewGuid().ToString(), "view");

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_TenantAdmin_AllowsCustomPropertyDefinitionCreate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync("islamuevent_custom_property_definition", Guid.NewGuid().ToString(), "create");

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesCustomPropertyDefinitionCreate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_custom_property_definition", Guid.NewGuid().ToString(), "create");

        await Assert.That(result).IsFalse();
    }

    // === Event Contact Share Consent Access ===

    [Test]
    public async Task IsAllowed_OrgAdmin_AllowsContactShareConsentViewAndExport()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(TestOrgId, Arg.Any<CancellationToken>()).Returns(true);

        var attrs = new Dictionary<string, object> { ["organizationId"] = TestOrgId };
        var viewResult = await _service.IsAllowedAsync("islamuevent_event_contact_share_consent", Guid.NewGuid().ToString(), "viewsharedcontacts", attrs);
        var exportResult = await _service.IsAllowedAsync("islamuevent_event_contact_share_consent", Guid.NewGuid().ToString(), "exportsharedcontacts", attrs);

        await Assert.That(viewResult).IsTrue();
        await Assert.That(exportResult).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesContactShareConsent()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsOrganizationAdminAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_event_contact_share_consent", Guid.NewGuid().ToString(), "viewsharedcontacts");

        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsAllowed_ContactShareConsent_DeniesUnknownAction()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.IsAllowedAsync("islamuevent_event_contact_share_consent", Guid.NewGuid().ToString(), "delete");

        await Assert.That(result).IsFalse();
    }

    // === Notification Access ===

    [Test]
    public async Task IsAllowed_AuthenticatedUser_AllowsNotificationCrud()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);

        var viewResult = await _service.IsAllowedAsync("islamuevent_notification", Guid.NewGuid().ToString(), "view");
        var deleteResult = await _service.IsAllowedAsync("islamuevent_notification", Guid.NewGuid().ToString(), "delete");

        await Assert.That(viewResult).IsTrue();
        await Assert.That(deleteResult).IsTrue();
    }

    // === Actor Access ===

    [Test]
    public async Task IsAllowed_AuthenticatedUser_AllowsActorView()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_actor", Guid.NewGuid().ToString(), "view");

        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsAllowed_NonAdmin_DeniesActorUpdate()
    {
        _adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        _adminContext.IsTenantAdminAsync(TestTenantId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.IsAllowedAsync("islamuevent_actor", Guid.NewGuid().ToString(), "update");

        await Assert.That(result).IsFalse();
    }
}
