using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.DTOs.StorageObject;
using Explore.Application.Features.StorageObjects.Requests.Commands;
using Explore.Application.Models.Storage;
using Explore.Application.Responses;
using Explore.Application.Services;
using Explore.Application.Telemetry;
using Explore.Domain;
using Explore.Application.Contracts.Operations;

namespace Explore.Application.Features.StorageObjects.Handlers.Commands;

public class CancelStorageUploadSessionCommandHandler
    : ICommandHandler<CancelStorageUploadSessionCommand, StorageUploadSessionResult>
{
    private readonly IStoragePolicyResolver _storagePolicyResolver;
    private readonly IStorageUploadSessionRepository _uploadSessionRepository;
    private readonly IStorageUsageCounterRepository _usageCounterRepository;
    private readonly IEventResourceStorageLifecycleRepository _storageLifecycle;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly BusinessMetrics _metrics;
    private readonly IEventDiscoveryEnrollmentGate _enrollmentGate;
    private readonly TimeProvider _clock;
    private readonly EventResourceFileUploadWorkflow? _resourceUploads;

    public CancelStorageUploadSessionCommandHandler(
        IStoragePolicyResolver storagePolicyResolver,
        IStorageUploadSessionRepository uploadSessionRepository,
        IStorageUsageCounterRepository usageCounterRepository,
        IEventResourceStorageLifecycleRepository storageLifecycle,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IUnitOfWork unitOfWork,
        BusinessMetrics metrics,
        IEventDiscoveryEnrollmentGate enrollmentGate,
        EventResourceFileUploadWorkflow? resourceUploads = null,
        TimeProvider? clock = null)
    {
        _storagePolicyResolver = storagePolicyResolver;
        _uploadSessionRepository = uploadSessionRepository;
        _usageCounterRepository = usageCounterRepository;
        _storageLifecycle = storageLifecycle;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _unitOfWork = unitOfWork;
        _metrics = metrics;
        _enrollmentGate = enrollmentGate;
        _resourceUploads = resourceUploads;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<StorageUploadSessionResult> ExecuteAsync(
        CancelStorageUploadSessionCommand request,
        CancellationToken cancellationToken)
    {
        if (request.UploadSessionId == Guid.Empty)
        {
            _metrics.RecordStorageUploadSession(null, "cancel", "failed", "validation_failed");

            return StorageUploadSessionResult.Ordinary(Failure("Upload session cancellation failed.", ["UploadSessionId is required."]));
        }

        var tenantId = _tenantContext.TenantId;
        var target = await _uploadSessionRepository.GetForAuthorizationAsync(request.UploadSessionId, cancellationToken);
        if (target?.Purpose == StorageObjectPurposes.EventResource || target?.OwningResourceKind == StorageOwningResourceKinds.EventResource
            || target?.ExpectedResourceVersion is not null)
            return _resourceUploads is null
                ? StorageUploadSessionResult.Ordinary(BaseCommandResponse.Failure<StorageUploadSessionDto>("event_resource_unavailable"))
                : await _resourceUploads.CancelAsync(request.UploadSessionId, cancellationToken);

        return StorageUploadSessionResult.Ordinary(await ExecuteOrdinaryAsync(request, tenantId, cancellationToken));
    }

    private async Task<BaseCommandResponse<StorageUploadSessionDto>> ExecuteOrdinaryAsync(
        CancelStorageUploadSessionCommand request, Guid tenantId, CancellationToken cancellationToken)
    {
        var policy = await _storagePolicyResolver.ResolveAsync(tenantId, cancellationToken);

        await using var enrollment = _enrollmentGate.TryRequireCurrent()
            ? null
            : await _enrollmentGate.AcquireAsync(cancellationToken);
        var response = await _unitOfWork.ExecuteInTransactionAsync(
            async ct => await CancelSessionAsync(request.UploadSessionId, tenantId, policy, ct),
            cancellationToken);

        RecordCancelMetrics(response, policy.Provider);

        return response;
    }

    private void RecordCancelMetrics(BaseCommandResponse<StorageUploadSessionDto> response, string fallbackProvider)
    {
        var provider = response.Id?.Provider ?? fallbackProvider;
        var outcome = response.IsSuccess
            ? (IsAlreadyClosed(response) ? "idempotent" : "succeeded")
            : "failed";

        _metrics.RecordStorageUploadSession(provider, "cancel", outcome, response.FailureCode);

        if (response.IsSuccess && !IsAlreadyClosed(response) && response.Id is not null)
        {
            _metrics.RecordStorageQuotaReservation(provider, "release", "succeeded");
            _metrics.RecordStorageQuotaBytes(response.Id.ReservedBytes, provider, "release", "succeeded");
        }
    }

    private async Task<BaseCommandResponse<StorageUploadSessionDto>> CancelSessionAsync(
        Guid uploadSessionId,
        Guid tenantId,
        Models.Storage.ResolvedStoragePolicy policy,
        CancellationToken cancellationToken)
    {
        var session = await _uploadSessionRepository.GetByIdForUpdateAsync(uploadSessionId, cancellationToken);
        if (!IsAccessibleSession(session, tenantId))
        {
            return Failure(
                "Upload session was not found.",
                ["Upload session was not found."],
                FailureCodes.StorageUploadSessionNotFound);
        }

        var counter = await _usageCounterRepository.GetByTenantAndProviderAsync(
            tenantId,
            session.Provider,
            cancellationToken);

        if (session.Status == StorageUploadSessionStates.Finalized)
        {
            return Failure(
                "Finalized upload sessions cannot be canceled.",
                ["Finalized upload sessions cannot be canceled."],
                FailureCodes.StorageUploadSessionFinalized);
        }

        if (session.Status is StorageUploadSessionStates.Canceled
            or StorageUploadSessionStates.Expired
            or StorageUploadSessionStates.Failed)
        {
            var response = Success(session, policy, counter, "Upload session is already closed.");
            await TransferClosedCustodyAsync(session, cancellationToken);
            return response;
        }

        if (counter is not null)
        {
            counter.ReleaseReservation(session.ReservedBytes);
            await _usageCounterRepository.Update(counter);
        }

        var utcNow = _clock.GetUtcNow().UtcDateTime;
        if (session.ExpiresAt <= utcNow)
        {
            session.MarkExpired(utcNow);
        }
        else
        {
            session.Cancel(utcNow);
        }

        await _uploadSessionRepository.Update(session);

        var canceled = Success(session, policy, counter, "Upload session canceled successfully.");
        await TransferClosedCustodyAsync(session, cancellationToken);
        return canceled;
    }

    private async Task TransferClosedCustodyAsync(StorageUploadSession session, CancellationToken cancellationToken)
    {
        // Never-started generic reservations have no object key or provider write.
        if (session.ObjectKey is null) return;
        var admitted = await _storageLifecycle.TryQueueRetirementAsync(
            session.TenantId, session.Id, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        if (admitted != StorageRetirementAdmission.Pending)
            throw new InvalidOperationException("Closed upload requires exact retained cleanup custody.");
    }

    private static BaseCommandResponse<StorageUploadSessionDto> Success(
        StorageUploadSession session,
        Models.Storage.ResolvedStoragePolicy policy,
        StorageUsageCounter? usageCounter,
        string message) =>
        BaseCommandResponse.Success(
            CreateStorageUploadSessionCommandHandler.Map(session, policy, usageCounter),
            message);

    private static BaseCommandResponse<StorageUploadSessionDto> Failure(
        string message,
        IEnumerable<string> errors,
        string? failureCode = null) =>
        failureCode is null
            ? BaseCommandResponse.Validation<StorageUploadSessionDto>(errors, message)
            : BaseCommandResponse.Failure<StorageUploadSessionDto>(failureCode, message, errors);

    private static bool IsAlreadyClosed(BaseCommandResponse<StorageUploadSessionDto> response)
        => response.Message?.Contains("already closed", StringComparison.OrdinalIgnoreCase) == true;

    private bool IsAccessibleSession(StorageUploadSession? session, Guid tenantId)
        => session is not null &&
           session.TenantId == tenantId &&
           _currentUserService.UserId is { } userId &&
           session.UserId == userId;
}
