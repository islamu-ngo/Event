using System.Text.Json.Serialization;
using Explore.Application.Authorization;
using Explore.Application.DTOs.StorageObject;
using Explore.Application.Responses;
using Explore.Application.Contracts.Operations;

namespace Explore.Application.Features.StorageObjects.Requests.Commands;

[AuthorizeResource(ResourceKinds.StorageObject, AuthorizationActions.Create)]
public sealed record CreateStorageUploadSessionCommand : ICommand<BaseCommandResponse<StorageUploadSessionDto>>, ISecureRequest
{
    public required CreateStorageUploadSessionDto UploadSessionDto { get; init; }
    public Guid TenantId { get; init; }

    [JsonIgnore]
    internal AiDraftUploadOrigin? DraftOrigin { get; init; }

    string? ISecureRequest.ResourceId => UploadSessionDto.OwningResourceId?.ToString();

    // Upload intent facts are established server-side by CreateStorageUploadSessionAuthorizationContextEnricher,
    // which loads the owning resource. The request declares none: a requested owner is not evidence of one.
}
