using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Exceptions;
using Explore.Application.Features.StorageObjects.Requests.Commands;
using Explore.Application.Services;
using Explore.Domain;
using Explore.Domain.Ai;

namespace Explore.Application.Authorization;

internal sealed record AiDraftUploadOrigin(AiEventDraftRecoveryIdentity Identity, Guid ExecutionId, Guid Stamp)
{
    public override string ToString() => nameof(AiDraftUploadOrigin);
}

/// <summary>Issued only after independently loading the live draft and any retained reservation.</summary>
internal sealed class AiDraftUploadFacts : IAuthorizationFacts
{
    private AiDraftUploadFacts() { }

    internal required Guid TenantId { get; init; }
    internal required Guid UserId { get; init; }
    internal required Guid EventId { get; init; }
    internal required Guid ExecutionId { get; init; }
    internal Guid? SessionId { get; init; }

    internal static bool IsReserved(string? kind, string? key) =>
        string.Equals(kind?.Trim(), StorageOwningResourceKinds.AiEventDraft, StringComparison.OrdinalIgnoreCase)
        || key?.Trim().StartsWith(AiToolExecution.ImageUploadKeyPrefix, StringComparison.OrdinalIgnoreCase) == true;

    internal static async Task<AuthorizationContext> ResolveAsync(AiDraftUploadOrigin origin,
        Guid? tenantId, IAiEventDraftRecoveryRepository? recovery, IStorageUploadSessionRepository? sessions,
        object command, CancellationToken token, EventResourceProducerIdentity? producer = null)
    {
        if (recovery is null || tenantId is null || tenantId == Guid.Empty || origin.Identity.TenantId != tenantId)
            throw Denied();
        var execution = await recovery.ReadForImageUploadAsync(origin.Identity, token);
        if (execution is null || execution.Id != origin.ExecutionId || execution.ConcurrencyStamp != origin.Stamp
            || execution.ImageStorageObjectId.HasValue || execution.ImageUploadOperationKey != AiToolExecution.ImageUploadKey(execution.Id)
            || execution.PrimaryEventId is not { } eventId || execution.TenantId != tenantId
            || execution.PrincipalUserId != origin.Identity.PrincipalUserId)
            throw Denied();

        Guid? sessionId = null;
        if (command is CreateStorageUploadSessionCommand reserve)
        {
            var upload = reserve.UploadSessionDto;
            if (reserve.TenantId != tenantId || upload.OwningResourceKind != StorageOwningResourceKinds.AiEventDraft
                || upload.OwningResourceId != eventId || upload.IdempotencyKey != execution.ImageUploadOperationKey
                || upload.Purpose != StorageObjectPurposes.EventImage || upload.Visibility != StorageObjectVisibilities.PublicImage
                || !SafeRasterContentPolicy.IsBrowserImageMimeType(upload.ContentType))
                throw Denied();
            if (execution.ImageUploadSessionId is { } retained)
            {
                if (sessions is null || await sessions.GetForAuthorizationAsync(retained, token) is not { } previous
                    || !Matches(previous) || previous.Id != retained || previous.ExpectedSizeBytes != upload.ExpectedSizeBytes
                    || !string.Equals(previous.ContentType, upload.ContentType, StringComparison.OrdinalIgnoreCase))
                    throw Denied();
            }
        }
        else if (command is FinalizeStorageUploadSessionCommand finalize && sessions is not null)
        {
            if (finalize.TenantId != tenantId || finalize.UploadSessionId != execution.ImageUploadSessionId)
                throw Denied();
            var session = await sessions.GetForAuthorizationAsync(finalize.UploadSessionId, token);
            if (session is null || session.Id != finalize.UploadSessionId || !Matches(session)
                || session.Status != (producer is null ? StorageUploadSessionStates.Reserved : StorageUploadSessionStates.Uploading)
                || producer is not null && !MatchesProducer(session, producer)
                || session.ExpectedSizeBytes != finalize.ContentLength
                || !string.Equals(session.ContentType, finalize.ContentType, StringComparison.OrdinalIgnoreCase))
                throw Denied();
            sessionId = session.Id;
        }
        else throw Denied();

        return new AuthorizationContext((sessionId ?? eventId).ToString("D"), new AiDraftUploadFacts
        {
            TenantId = execution.TenantId,
            UserId = execution.PrincipalUserId,
            EventId = eventId,
            ExecutionId = execution.Id,
            SessionId = sessionId
        });

        bool Matches(StorageUploadSession session) =>
            session.TenantId == tenantId && session.UserId == execution.PrincipalUserId
            && session.ExpectedResourceVersion is null && session.OwningResourceKind == StorageOwningResourceKinds.AiEventDraft
            && session.OwningResourceId == eventId && session.IdempotencyKey == execution.ImageUploadOperationKey
            && session.Purpose == StorageObjectPurposes.EventImage && session.Visibility == StorageObjectVisibilities.PublicImage;
    }

    internal static bool MatchesProducer(StorageUploadSession session, EventResourceProducerIdentity producer) =>
        session.TenantId == producer.TenantId && session.Id == producer.SessionId && session.Id == producer.ObjectId
        && session.Provider == producer.Provider && session.StorageProviderBindingId == producer.BindingId
        && session.ObjectKey == producer.ObjectKey;

    internal bool Allows(AuthorizationRequest request, Guid? userId, Guid tenantId) =>
        request.ResourceKind == ResourceKinds.StorageObject && request.Action == AuthorizationActions.StorageObjects.Create
        && UserId == userId && UserId != Guid.Empty && TenantId == tenantId && TenantId != Guid.Empty
        && ExecutionId != Guid.Empty && EventId != Guid.Empty && SessionId != Guid.Empty
        && request.ResourceId == (SessionId ?? EventId).ToString("D");

    private static AuthorizationException Denied() => new(ResourceKinds.StorageObject, AuthorizationActions.StorageObjects.Create);
}
