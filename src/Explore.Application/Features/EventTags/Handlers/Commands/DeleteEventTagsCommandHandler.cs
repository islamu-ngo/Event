using System;
using System.Threading;
using System.Threading.Tasks;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.EventTags.Requests.Commands;
using Explore.Application.Contracts.Operations;

namespace Explore.Application.Features.EventTags.Handlers.Commands;

public sealed class DeleteEventTagsCommandHandler(IEventTagsRepository repository,
    IEventTagWriteAuthority authority)
    : ICommandHandler<DeleteEventTagsCommand, bool>
{
    public Task<bool> ExecuteAsync(DeleteEventTagsCommand request, CancellationToken cancellationToken) =>
        repository.ExecuteMutationAsync(token => DeleteAsync(request, token), cancellationToken);

    private async Task<bool> DeleteAsync(DeleteEventTagsCommand request, CancellationToken cancellationToken)
    {
        var eventTags = await repository.FindForMutationAsync(request.Id, cancellationToken);

        if (eventTags == null)
        {
            return false;
        }

        await authority.RequireAsync(request, eventTags.EventId, cancellationToken);
        await repository.DeleteAsync(eventTags, cancellationToken);
        return true;
    }
}
