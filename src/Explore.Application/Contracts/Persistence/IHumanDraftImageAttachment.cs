using Explore.Application.Features.AiAssistant.Requests.Commands;
using Explore.Application.Responses;

namespace Explore.Application.Contracts.Persistence;

/// <summary>Holds the original Event/Update authority through one draft image settlement.</summary>
public interface IHumanDraftImageAttachment
{
    Task<BaseCommandResponse<Guid>> ExecuteAsync(AttachAiDraftImageCommand request,
        Func<CancellationToken, Task<(BaseCommandResponse<Guid> Response, Guid? UpdatedStamp)>> attach,
        CancellationToken cancellationToken);
}
