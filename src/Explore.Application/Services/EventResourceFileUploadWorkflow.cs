using System.Globalization;
using System.Security.Cryptography;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.EventResource;
using Explore.Application.DTOs.EventResource.Validators;
using Explore.Application.DTOs.StorageObject;
using Explore.Application.Exceptions;
using Explore.Application.Features.StorageObjects.Handlers.Commands;
using Explore.Application.Features.StorageObjects.Requests.Commands;
using Explore.Application.Models.Storage;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Domain.Constants;

namespace Explore.Application.Services;

/// <summary>
/// One transaction owner for resource reservations and attachments. Provider writes run between
/// short transactions against a durable delete-requested staging identity: crashes never require
/// an in-memory cleanup queue. Only a freshly authorized attachment promotes that identity.
/// </summary>
public sealed class EventResourceFileUploadWorkflow(
    IEventResourceRepository resources, IStorageUploadSessionRepository sessions,
    IStorageObjectRepository objects, IStorageUsageCounterRepository counters,
    IPrivacyErasureStateRepository privacy, IStoragePolicyResolver storagePolicy,
    IStorageProviderBindingService providers, IUnitOfWork unitOfWork,
    IEventResourceUploadMutationBoundary uploadBoundary,
    EventResourceStorageLifecycleService lifecycle,
    EventResourceAuthorityOrchestrator authority, ITenantContext tenant,
    ICurrentUserService user, IMachinePrincipalAccessor machine, TimeProvider clock,
    IEventDiscoveryEnrollmentGate enrollmentGate)
{
    public async Task<StorageUploadSessionResult> ReserveAsync(Guid resourceId,
        CreateEventResourceUploadSessionDto dto, CancellationToken cancellationToken) =>
        await ProtectResponseAsync(await ReserveCoreAsync(resourceId, dto, cancellationToken),
            resourceId, cancellationToken);

    public async Task<StorageUploadSessionResult> FinalizeAsync(
        FinalizeStorageUploadSessionCommand request, CancellationToken cancellationToken)
    {
        var session = await sessions.GetForAuthorizationAsync(request.UploadSessionId, cancellationToken);
        if (!Owned(session)) return StorageUploadSessionResult.Ordinary(Fail(FailureCodes.StorageUploadSessionNotFound));
        return await ProtectResponseAsync(await FinalizeCoreAsync(request, cancellationToken),
            session!.OwningResourceId!.Value, cancellationToken);
    }

    public async Task<StorageUploadSessionResult> CancelAsync(Guid uploadSessionId, CancellationToken cancellationToken)
    {
        var session = await sessions.GetForAuthorizationAsync(uploadSessionId, cancellationToken);
        if (!Owned(session)) return StorageUploadSessionResult.Ordinary(Fail(FailureCodes.StorageUploadSessionNotFound));
        return await ProtectResponseAsync(await CancelCoreAsync(uploadSessionId, cancellationToken),
            session!.OwningResourceId!.Value, cancellationToken);
    }

    private async Task<StorageUploadSessionResult> ProtectResponseAsync(
        BaseCommandResponse<StorageUploadSessionDto> response, Guid resourceId, CancellationToken cancellationToken)
    {
        if (!response.IsSuccess) return StorageUploadSessionResult.Ordinary(response);
        var request = new EventResourceAuthorityRequest(tenant.TenantId, resourceId,
            user.IsAuthenticated ? user.UserId : null, machine.IsMachineCaller, "view-management")
        {
            RequiresUnquarantinedMaterial = true
        };
        var authorized = await authority.AuthorizeAsync(request,
            (facts, _) => Task.FromResult<IEventResourcePrivatePreparation>(new Preparation(facts.AttachmentGeneration)),
            cancellationToken);
        if (authorized.Lease is not { } lease)
        {
            await authorized.DisposeAsync();
            return StorageUploadSessionResult.Ordinary(Denied(authorized.Outcome));
        }
        return StorageUploadSessionResult.Resource(response, async token =>
        {
            if (tenant.TenantId != request.TenantId || !user.IsAuthenticated
                || user.UserId != request.SubjectUserId || machine.IsMachineCaller)
                return EventResourceAuthorityOutcome.NotFound;
            var gate = await authority.CompleteHeadersAsync(lease, token);
            await using var preparation = gate.Preparation;
            return gate.Outcome;
        }, authorized, cancellationToken);
    }

    private async Task<BaseCommandResponse<StorageUploadSessionDto>> ReserveCoreAsync(Guid resourceId,
        CreateEventResourceUploadSessionDto dto, CancellationToken cancellationToken)
    {
        var validation = await new CreateEventResourceUploadSessionDtoValidator().ValidateAsync(dto, cancellationToken);
        if (resourceId == Guid.Empty || !validation.IsValid)
            return BaseCommandResponse.Validation<StorageUploadSessionDto>(["The resource upload intent is invalid."]);
        if (await FencedAsync(cancellationToken)) return Fail("privacy_erasure_fenced");
        await using var authorized = await AuthorizeAsync(resourceId, true, cancellationToken);
        if (authorized.Lease is not { } lease) return Denied(authorized.Outcome);
        var policy = await PolicyAsync(resourceId, dto.ContentType, dto.ExpectedSizeBytes, cancellationToken);
        if (!Permitted(lease, dto.ContentType, dto.ExpectedSizeBytes, policy)) return Fail("resource_upload_policy_denied");
        var sessionId = Guid.CreateVersion7();
        try
        {
            return await uploadBoundary.ExecuteAsync(lease.Request, lease.Snapshot.Facts.Moderation, async ct =>
            {
                var outcome = await authority.RecheckMutationAsync(lease, dto.ExpectedVersion, ct);
                if (outcome != EventResourceAuthorityOutcome.Allowed) return Denied(outcome);
                if (await FencedAsync(ct)) return Fail("privacy_erasure_fenced");
                var existing = await sessions.GetByTenantAndIdempotencyKeyForUpdateAsync(tenant.TenantId, dto.IdempotencyKey, ct);
                if (existing is not null)
                {
                    if (!Owned(existing) || existing.OwningResourceId != resourceId || existing.ExpectedResourceVersion != dto.ExpectedVersion
                        || existing.ExpectedSizeBytes != dto.ExpectedSizeBytes || existing.ContentType != dto.ContentType
                        || existing.SafeDisplayName != dto.SafeDisplayName
                        || existing.Extension != CreateEventResourceUploadSessionDtoValidator.ExtensionFor(dto.ContentType)
                        || existing.Status != StorageUploadSessionStates.Reserved)
                        return Fail(FailureCodes.ConcurrencyConflict);
                    return Success(existing, policy, await counters.GetByTenantAndProviderAsync(tenant.TenantId, existing.Provider, ct));
                }
                var counter = await counters.GetOrCreateAsync(tenant.TenantId, policy.Provider, ct);
                var quotaDenial = await CheckQuotaAsync(counter, dto.ExpectedSizeBytes, policy.TenantQuotaBytes, ct);
                if (quotaDenial is not null) return quotaDenial;
                counter.Reserve(dto.ExpectedSizeBytes, policy.TenantQuotaBytes);
                await counters.Update(counter);
                var binding = await providers.CaptureAsync(policy.Provider, tenant.TenantId, ct);
                var session = new StorageUploadSession
                {
                    Id = sessionId,
                    TenantId = tenant.TenantId,
                    UserId = user.UserId,
                    Provider = policy.Provider,
                    StorageProviderBindingId = binding.Id,
                    RouteKey = policy.RouteKey,
                    PolicyMaxUploadBytes = policy.MaxUploadBytes,
                    PolicyVersion = policy.PolicyVersion.ToString(CultureInfo.InvariantCulture),
                    ExpectedSizeBytes = dto.ExpectedSizeBytes,
                    ReservedBytes = dto.ExpectedSizeBytes,
                    ContentType = dto.ContentType,
                    SafeDisplayName = dto.SafeDisplayName,
                    Extension = CreateEventResourceUploadSessionDtoValidator.ExtensionFor(dto.ContentType),
                    Purpose = StorageObjectPurposes.EventResource,
                    Visibility = StorageObjectVisibilities.PrivateOwner,
                    OwningResourceKind = StorageOwningResourceKinds.EventResource,
                    OwningResourceId = resourceId,
                    Status = StorageUploadSessionStates.Reserved,
                    IdempotencyKey = dto.IdempotencyKey,
                    ExpiresAt = clock.GetUtcNow().UtcDateTime.AddMinutes(15)
                };
                session.BindEventResourceVersion(dto.ExpectedVersion);
                await sessions.Create(session);
                return Success(session, policy, counter);
            }, cancellationToken);
        }
        catch (ConcurrencyConflictException) { return Fail(FailureCodes.ConcurrencyConflict); }
    }

    private async Task<BaseCommandResponse<StorageUploadSessionDto>> FinalizeCoreAsync(
        FinalizeStorageUploadSessionCommand request, CancellationToken cancellationToken)
    {
        var session = await sessions.GetForAuthorizationAsync(request.UploadSessionId, cancellationToken);
        if (!Owned(session)) return Fail(FailureCodes.StorageUploadSessionNotFound);
        if (await FencedAsync(cancellationToken)) return Fail("privacy_erasure_fenced");
        await using var authorized = await AuthorizeAsync(session!.OwningResourceId!.Value, true, cancellationToken);
        if (authorized.Lease is not { } lease) return Denied(authorized.Outcome);
        var policy = await PolicyAsync(session.OwningResourceId.Value, session.ContentType, session.ExpectedSizeBytes, cancellationToken);
        if (!Permitted(lease, session.ContentType, session.ExpectedSizeBytes, policy))
            return Fail("resource_upload_policy_denied");
        if (session.Status == StorageUploadSessionStates.Finalized)
            return await ReplayAsync(session.Id, lease, policy, cancellationToken);
        if (session.Status != StorageUploadSessionStates.Reserved) return Fail(FailureCodes.StorageUploadSessionInvalidState);
        if (session.ExpiresAt <= clock.GetUtcNow().UtcDateTime) return Fail(FailureCodes.StorageUploadSessionExpired);
        if (request.Content is null || !request.Content.CanRead
            || request.ContentLength is { } length && length != session.ExpectedSizeBytes
            || request.ContentType is { } contentType && !string.Equals(contentType, session.ContentType, StringComparison.OrdinalIgnoreCase))
            return Fail(FailureCodes.StorageUploadSizeMismatch);

        var inspection = await EventResourceDocumentInspection.InspectAsync(request.Content, session.ContentType,
            session.Extension, session.ExpectedSizeBytes, Math.Min(policy.MaxUploadBytes, lease.Snapshot.Facts.Access.GovernancePolicy!.MaxUploadBytes), cancellationToken);
        await using var ownedInspection = ReferenceEquals(inspection.Content, request.Content) ? null : inspection.Content;
        if (!inspection.Success) return Fail(FailureCodes.StorageUploadContentSignatureMismatch);
        var inspected = inspection.Content;
        string checksum = Convert.ToHexStringLower(await SHA256.HashDataAsync(inspected, cancellationToken));
        inspected.Position = 0;
        var stagedObjectId = Guid.CreateVersion7();
        try
        {
            var staged = await uploadBoundary.ExecuteAsync(lease.Request, lease.Snapshot.Facts.Moderation, async ct =>
            {
                var current = await sessions.GetByIdForUpdateAsync(session.Id, ct);
                if (!Owned(current)) return Fail(FailureCodes.StorageUploadSessionNotFound);
                var outcome = await authority.RecheckMutationAsync(lease, current!.ExpectedResourceVersion!.Value, ct);
                if (outcome != EventResourceAuthorityOutcome.Allowed) return Denied(outcome);
                if (await FencedAsync(ct)) return Fail("privacy_erasure_fenced");
                if (current.Status != StorageUploadSessionStates.Reserved) return Fail(FailureCodes.StorageUploadSessionInvalidState);
                if (current.ExpiresAt <= clock.GetUtcNow().UtcDateTime) return Fail(FailureCodes.StorageUploadSessionExpired);
                current.ReserveObjectKey($"tenants/{current.TenantId:N}/uploads/{current.Id:N}.{current.Extension}");
                current.MarkUploading(clock.GetUtcNow().UtcDateTime);
                var stagedObject = NewStagedObject(current, stagedObjectId);
                await objects.Create(stagedObject);
                current.StageEventResourceObject(stagedObject.Id);
                await sessions.Update(current);
                session = current;
                return Success(current, policy, null);
            }, cancellationToken);
            if (!staged.IsSuccess) return staged;
        }
        catch (ConcurrencyConflictException) { return Fail(FailureCodes.ConcurrencyConflict); }

        // Capture before I/O: retirement may remove both source rows while this write is in flight.
        var producer = new EventResourceProducerIdentity(session.TenantId, session.Id, session.StorageObjectId!.Value,
            session.Provider, session.StorageProviderBindingId!.Value, session.ObjectKey!);
        FileStorageWriteResult write;
        try
        {
            var provider = await providers.ResolveTargetAsync(producer.BindingId, producer.Provider, cancellationToken);
            write = await provider.WriteAsync(new FileStorageWriteInput(
                session.TenantId, inspected, session.ContentType, session.SafeDisplayName, session.Extension,
                session.ExpectedSizeBytes, session.ExpectedSizeBytes, session.ObjectKey), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await CloseFailedAsync(session.Id, FailureCodes.StorageUploadWriteFailed, CancellationToken.None);
            throw;
        }
        catch (Exception)
        {
            // External provider errors are untrusted; never export their target or object key.
            return await CloseFailedAsync(session.Id, FailureCodes.StorageUploadWriteFailed, CancellationToken.None);
        }
        if (write.Provider == producer.Provider && write.ObjectKey == producer.ObjectKey)
            await lifecycle.RecordProducerSettlementAsync(producer, write.ProviderVersionId, CancellationToken.None);
        if (write.Provider != session.Provider || write.ObjectKey != session.ObjectKey || write.SizeBytes != session.ExpectedSizeBytes
            || !string.Equals(write.ContentType, session.ContentType, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(write.Sha256Checksum, checksum, StringComparison.OrdinalIgnoreCase))
            return await CloseFailedAsync(session.Id, FailureCodes.StorageUploadWriteFailed, cancellationToken);

        // A required-success-audit failure cannot roll back the independently committed acknowledgement.
        try
        {
            return await uploadBoundary.ExecuteAsync(lease.Request, lease.Snapshot.Facts.Moderation, async ct =>
            {
                var current = await sessions.GetByIdForUpdateAsync(session.Id, ct);
                if (!Owned(current)) return Fail(FailureCodes.StorageUploadSessionNotFound);
                var outcome = await authority.RecheckMutationAsync(lease, current!.ExpectedResourceVersion!.Value, ct);
                if (outcome != EventResourceAuthorityOutcome.Allowed) return await FailUploadingAsync(current, Denied(outcome).FailureCode!, ct);
                if (await FencedAsync(ct)) return await FailUploadingAsync(current, "privacy_erasure_fenced", ct);
                if (current.Status != StorageUploadSessionStates.Uploading || current.StorageObjectId != producer.ObjectId
                    || !current.ProducerSettled || current.StorageProviderBindingId != producer.BindingId
                    || current.ObjectKey != producer.ObjectKey || current.ProviderVersionId != write.ProviderVersionId)
                    return Fail(FailureCodes.StorageUploadSessionInvalidState);
                if (current.ExpiresAt <= clock.GetUtcNow().UtcDateTime)
                    return await FailUploadingAsync(current, FailureCodes.StorageUploadSessionExpired, ct);
                var latestPolicy = await PolicyAsync(current.OwningResourceId!.Value, current.ContentType, current.ExpectedSizeBytes, ct);
                if (!Permitted(lease, current.ContentType, current.ExpectedSizeBytes, latestPolicy))
                    return await FailUploadingAsync(current, "resource_upload_policy_denied", ct);
                var resource = await resources.GetByIdForUpdateAsync(current.TenantId, lease.Snapshot.Facts.Access.Parent.EventId,
                    current.OwningResourceId.Value, ct);
                if (resource is null || resource.IsDeleted || resource.ConcurrencyStamp != current.ExpectedResourceVersion
                    || resource.PublicationStateId == (int)EventResourcePublicationStateEnum.Archived
                    || resource.EventResourceDeliveryTypeId != (int)EventResourceDeliveryTypeEnum.StoredFile)
                    return await FailUploadingAsync(current, FailureCodes.ConcurrencyConflict, ct);
                var stagedObject = await lifecycle.FenceActivationAsync(current, ct);
                if (stagedObject is null || stagedObject.IsDeleted || stagedObject.LifecycleState != StorageObjectLifecycleStates.DeleteRequested
                    || stagedObject.OwningResourceId != resource.Id || stagedObject.ObjectKey != current.ObjectKey
                    || stagedObject.OwningResourceKind != StorageOwningResourceKinds.EventResource
                    || stagedObject.Purpose != StorageObjectPurposes.EventResource || stagedObject.Visibility != StorageObjectVisibilities.PrivateOwner)
                    return await FailUploadingAsync(current, FailureCodes.StorageUploadSessionInvalidState, ct);
                var counter = await counters.GetOrCreateAsync(current.TenantId, current.Provider, ct);
                var quotaDenial = await CheckQuotaAsync(counter, 0, latestPolicy.TenantQuotaBytes, ct);
                if (quotaDenial is not null)
                {
                    await FailUploadingAsync(current, "resource_upload_policy_denied", ct);
                    return quotaDenial;
                }
                StorageObject? previous = null;
                if (resource.StorageObjectId is { } previousId)
                {
                    previous = await resources.GetStorageObjectAsync(current.TenantId, previousId, ct);
                    if (previous is null || previous.OwningResourceKind != StorageOwningResourceKinds.EventResource
                        || previous.OwningResourceId != resource.Id)
                        return await FailUploadingAsync(current, FailureCodes.ConcurrencyConflict, ct);
                }
                outcome = await authority.RecheckMutationAsync(lease, current.ExpectedResourceVersion.Value, ct);
                if (outcome != EventResourceAuthorityOutcome.Allowed) return await FailUploadingAsync(current, Denied(outcome).FailureCode!, ct);
                stagedObject.Sha256Checksum = checksum;
                stagedObject.RecordEventResourceInspection(stagedObject.Id, checksum);
                stagedObject.LifecycleState = StorageObjectLifecycleStates.Active;
                await objects.Update(stagedObject);
                var now = clock.GetUtcNow().UtcDateTime;
                resource.SetStoredFile(stagedObject.Id, current.ExpectedResourceVersion.Value, user.UserId!.Value, now);
                resources.Update(resource);
                if (previous is not null)
                {
                    await lifecycle.RetireAsync(current.TenantId, [], [previous.Id], now, ct);
                }
                if (lease.Snapshot.Facts.Access.GovernancePolicy!.AuditRetentionDays > 0)
                    await resources.AddAuditEntryAsync(EventResourceAuditEntry.Create(current.TenantId, resource.Id, user.UserId,
                        EventResourceAuditAction.ConfigureDelivery, EventResourceAuditOutcome.Succeeded,
                        EventResourceAuditReason.OrganizerMutation, now), ct);
                await resources.SaveChangesAsync(ct);
                current.Finalize(stagedObject.Id, current.ObjectKey!, checksum, now);
                current.RecordFinalizedResourceVersion(resource.ConcurrencyStamp);
                await sessions.Update(current);
                counter = await counters.RecalculateScopeAsync(current.TenantId, current.Provider, now, ct);
                await counters.Update(counter);
                return Success(current, latestPolicy, counter);
            }, cancellationToken);
        }
        catch (ConcurrencyConflictException) { return Fail(FailureCodes.ConcurrencyConflict); }
    }

    private async Task<BaseCommandResponse<StorageUploadSessionDto>> CancelCoreAsync(Guid uploadSessionId, CancellationToken cancellationToken)
    {
        var session = await sessions.GetForAuthorizationAsync(uploadSessionId, cancellationToken);
        if (!Owned(session)) return Fail(FailureCodes.StorageUploadSessionNotFound);
        if (await FencedAsync(cancellationToken)) return Fail("privacy_erasure_fenced");
        await using var authorized = await AuthorizeAsync(session!.OwningResourceId!.Value, false, cancellationToken);
        if (authorized.Lease is not { } lease) return Denied(authorized.Outcome);
        var policy = await PolicyAsync(session.OwningResourceId.Value, session.ContentType, session.ExpectedSizeBytes, cancellationToken);
        try
        {
            await using var discoveryGate = enrollmentGate.TryRequireCurrent()
                ? null
                : await enrollmentGate.AcquireAsync(cancellationToken);
            return await unitOfWork.ExecuteSerializableAsync(async ct =>
            {
                var current = await sessions.GetByIdForUpdateAsync(uploadSessionId, ct);
                if (!Owned(current)) return Fail(FailureCodes.StorageUploadSessionNotFound);
                var outcome = await authority.RecheckMutationAsync(lease, current!.ExpectedResourceVersion!.Value, ct);
                if (outcome != EventResourceAuthorityOutcome.Allowed) return Denied(outcome);
                if (await FencedAsync(ct)) return Fail("privacy_erasure_fenced");
                if (current.Status == StorageUploadSessionStates.Finalized) return Fail(FailureCodes.StorageUploadSessionFinalized);
                var counter = await counters.GetByTenantAndProviderAsync(current.TenantId, current.Provider, ct);
                if (current.Status is StorageUploadSessionStates.Reserved or StorageUploadSessionStates.Uploading)
                {
                    if (current.StorageObjectId is { } stagedId)
                        await lifecycle.RetireAsync(current.TenantId, [], [stagedId], clock.GetUtcNow().UtcDateTime, ct);
                    else if (counter is not null) { counter.ReleaseReservation(current.ReservedBytes); await counters.Update(counter); }
                    current.Cancel(clock.GetUtcNow().UtcDateTime);
                    await sessions.Update(current);
                }
                return Success(current, policy, counter);
            }, cancellationToken);
        }
        catch (ConcurrencyConflictException) { return Fail(FailureCodes.ConcurrencyConflict); }
    }

    private Task<BaseCommandResponse<StorageUploadSessionDto>> ReplayAsync(Guid id, EventResourceAuthorityLease lease,
        ResolvedStoragePolicy policy, CancellationToken cancellationToken) => uploadBoundary.ExecuteAsync(
            lease.Request, lease.Snapshot.Facts.Moderation, async ct =>
    {
        var current = await sessions.GetByIdForUpdateAsync(id, ct);
        if (!Owned(current) || current!.Status != StorageUploadSessionStates.Finalized || current.FinalizedResourceVersion is not { } version)
            return Fail(FailureCodes.StorageUploadSessionInvalidState);
        var outcome = await authority.RecheckMutationAsync(lease, version, ct);
        if (outcome != EventResourceAuthorityOutcome.Allowed) return Denied(outcome);
        if (await FencedAsync(ct)) return Fail("privacy_erasure_fenced");
        if (lease.Snapshot.Facts.StorageObjectId != current.StorageObjectId) return Fail(FailureCodes.ConcurrencyConflict);
        var attached = await resources.GetStorageObjectAsync(current.TenantId, current.StorageObjectId!.Value, ct);
        if (attached is null || attached.IsDeleted || attached.LifecycleState != StorageObjectLifecycleStates.Active
            || attached.OwningResourceId != current.OwningResourceId || attached.OwningResourceKind != StorageOwningResourceKinds.EventResource
            || !current.ProducerSettled || attached.StorageProviderBindingId != current.StorageProviderBindingId
            || attached.ProviderVersionId != current.ProviderVersionId
            || !attached.HasBoundDocumentInspection || attached.Sha256Checksum != current.Sha256Checksum)
            return Fail(FailureCodes.ConcurrencyConflict);
        return Success(current, policy, await counters.GetByTenantAndProviderAsync(current.TenantId, current.Provider, ct));
    }, cancellationToken);

    private async Task<BaseCommandResponse<StorageUploadSessionDto>> CloseFailedAsync(Guid id, string code, CancellationToken ct)
    {
        await using var discoveryGate = enrollmentGate.TryRequireCurrent()
            ? null
            : await enrollmentGate.AcquireAsync(ct);
        return await unitOfWork.ExecuteSerializableAsync(async token =>
        {
            var current = await sessions.GetByIdForUpdateAsync(id, token);
            return Owned(current) ? await FailUploadingAsync(current!, code, token) : Fail(FailureCodes.StorageUploadSessionNotFound);
        }, ct);
    }

    private async Task<BaseCommandResponse<StorageUploadSessionDto>> FailUploadingAsync(StorageUploadSession session, string code, CancellationToken ct)
    {
        if (session.Status == StorageUploadSessionStates.Uploading)
        {
            await lifecycle.RetireAsync(session.TenantId, [], [session.StorageObjectId!.Value], clock.GetUtcNow().UtcDateTime, ct);
            session.Fail(code, null, clock.GetUtcNow().UtcDateTime);
            await sessions.Update(session);
        }
        return Fail(code);
    }

    private async Task<BaseCommandResponse<StorageUploadSessionDto>?> CheckQuotaAsync(
        StorageUsageCounter selected, long additional, long limit, CancellationToken ct)
    {
        decimal total = selected.UsedBytes + (decimal)selected.ReservedBytes;
        foreach (var counter in await counters.GetByTenantAsync(tenant.TenantId, ct))
            if (counter.Provider != selected.Provider) total += counter.UsedBytes + (decimal)counter.ReservedBytes;
        return total + additional <= limit ? null : BaseCommandResponse.Quota<StorageUploadSessionDto>(
            "Upload would exceed the tenant storage quota.", new QuotaExceededDetails(
                GovernanceSettingKeys.Storage.DefaultTenantQuotaBytes, QuotaValue(limit), QuotaValue(total),
                QuotaValue(total + additional), "tenant", tenant.TenantId));
    }

    private static int QuotaValue(decimal value) => (int)Math.Min(value, int.MaxValue);

    private Task<ResolvedStoragePolicy> PolicyAsync(Guid resourceId, string type, long size, CancellationToken ct) =>
        storagePolicy.ResolveAsync(tenant.TenantId, new StoragePolicyIntent(StorageObjectPurposes.EventResource,
            StorageObjectVisibilities.PrivateOwner, type, StorageOwningResourceKinds.EventResource, resourceId, size), ct);

    private static bool Permitted(EventResourceAuthorityLease lease, string type, long size, ResolvedStoragePolicy policy) =>
        lease.Snapshot.Facts.Access.GovernancePolicy is { } governance
        && governance.EnabledDeliveryTypes.Contains(EventResourceDeliveryTypeEnum.StoredFile)
        && governance.PermittedFileTypes.Contains(type) && size > 0 && size <= governance.MaxUploadBytes && size <= policy.MaxUploadBytes
        && policy.Provider is StorageProviders.Local or StorageProviders.S3Compatible;

    private bool Owned(StorageUploadSession? session) => session is not null && session.TenantId == tenant.TenantId
        && user.IsAuthenticated && user.UserId is { } id && session.UserId == id && !machine.IsMachineCaller
        && session.Purpose == StorageObjectPurposes.EventResource && session.Visibility == StorageObjectVisibilities.PrivateOwner
        && session.OwningResourceKind == StorageOwningResourceKinds.EventResource && session.OwningResourceId is not null
        && session.ExpectedResourceVersion is not null;

    private async Task<bool> FencedAsync(CancellationToken ct) => user.UserId is { } id
        && await privacy.GetBySubjectAsync(id, ct) is not null;

    private Task<EventResourceAuthorityResult> AuthorizeAsync(Guid id, bool uploadMutation, CancellationToken ct)
    {
        var principal = machine.Current;
        return authority.AuthorizeAsync(
            new(tenant.TenantId, id,
                principal is null && !machine.IsMachineCaller && user.IsAuthenticated ? user.UserId : null,
                machine.IsMachineCaller, "update")
            {
                MachinePrincipal = principal is null ? null : EventResourceMachinePrincipal.Capture(principal),
                RequiresUnquarantinedMaterial = true,
                IsUploadMutation = uploadMutation
            },
            (facts, token) => Task.FromResult<IEventResourcePrivatePreparation>(new Preparation(facts.AttachmentGeneration)), ct);
    }

    private sealed class Preparation(string generation) : IEventResourcePrivatePreparation
    {
        public string AttachmentGeneration => generation;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static StorageObject NewStagedObject(StorageUploadSession session, Guid id)
    {
        return new()
        {
            Id = id,
            TenantId = session.TenantId,
            Tenant = null!,
            FileTypeId = (int)FileTypeEnum.Document,
            FileType = null!,
            Provider = session.Provider,
            ObjectKey = session.ObjectKey,
            StorageProviderBindingId = session.StorageProviderBindingId,
            FullName = session.SafeDisplayName,
            SafeDisplayName = session.SafeDisplayName,
            Extension = session.Extension!,
            ContentType = session.ContentType,
            Size = session.ExpectedSizeBytes,
            Purpose = StorageObjectPurposes.EventResource,
            Visibility = StorageObjectVisibilities.PrivateOwner,
            OwningResourceKind = StorageOwningResourceKinds.EventResource,
            OwningResourceId = session.OwningResourceId,
            LifecycleState = StorageObjectLifecycleStates.DeleteRequested
        };
    }

    private static BaseCommandResponse<StorageUploadSessionDto> Success(StorageUploadSession session, ResolvedStoragePolicy policy,
        StorageUsageCounter? counter) => BaseCommandResponse.Success(CreateStorageUploadSessionCommandHandler.Map(session, policy, counter));
    private static BaseCommandResponse<StorageUploadSessionDto> Fail(string code) => code switch
    {
        // A typed upload DTO is a success payload, not an identity-only conflict payload.
        FailureCodes.ConcurrencyConflict => BaseCommandResponse.Failure<StorageUploadSessionDto>("event_resource_upload_conflict"),
        FailureCodes.NotFound => BaseCommandResponse.NotFound<StorageUploadSessionDto>(),
        FailureCodes.AuthenticationRequired => BaseCommandResponse.Authentication<StorageUploadSessionDto>(),
        _ => BaseCommandResponse.Failure<StorageUploadSessionDto>(code)
    };
    private static BaseCommandResponse<StorageUploadSessionDto> Denied(EventResourceAuthorityOutcome outcome) => outcome switch
    {
        EventResourceAuthorityOutcome.NotFound => BaseCommandResponse.NotFound<StorageUploadSessionDto>(),
        EventResourceAuthorityOutcome.AuthenticationRequired => BaseCommandResponse.Authentication<StorageUploadSessionDto>(),
        EventResourceAuthorityOutcome.VersionConflict => Fail(FailureCodes.ConcurrencyConflict),
        EventResourceAuthorityOutcome.Forbidden => Fail("event_resource_forbidden"),
        _ => Fail("event_resource_unavailable")
    };
}
