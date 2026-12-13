using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Explore.Application.Caching;
using Explore.Application.Contracts.Persistence;
using Explore.Application.DTOs.EventTags.Validators;
using Explore.Application.Exceptions;
using Explore.Application.Features.EventTags.Requests.Commands;
using Explore.Application.Responses;
using Explore.Application.Contracts.Operations;
using Microsoft.Extensions.Caching.Hybrid;

namespace Explore.Application.Features.EventTags.Handlers.Commands;

public class UpdateEventTagsCommandHandler : ICommandHandler<UpdateEventTagsCommand, BaseCommandResponse<Guid>>
{
    private readonly IEventTagsRepository _eventTagsRepository;
    private readonly HybridCache _cache;
    private readonly IEventTagWriteAuthority _authority;

    public UpdateEventTagsCommandHandler(
        IEventTagsRepository eventTagsRepository,
        HybridCache cache,
        IEventTagWriteAuthority authority)
    {
        _eventTagsRepository = eventTagsRepository;
        _cache = cache;
        _authority = authority;
    }

    public async Task<BaseCommandResponse<Guid>> ExecuteAsync(UpdateEventTagsCommand request, CancellationToken cancellationToken)
    {
        var validator = new UpdateEventTagsDtoValidator();
        var validationResult = await validator.ValidateAsync(request.EventTagsDto, cancellationToken);

        if (!validationResult.IsValid)
        {
            return ValidationFailure(validationResult.Errors.Select(error => error.ErrorMessage).ToList());
        }

        var outcome = await _eventTagsRepository.ExecuteMutationAsync(
            transactionToken => UpdateAssignmentAsync(request, transactionToken), cancellationToken);
        if (outcome.CacheKeys is { } cacheKeys)
            await InvalidateCachesAsync(cacheKeys, cancellationToken);
        return outcome.Response;
    }

    private sealed record EventCacheKeys(Guid OriginalEventId, Guid DestinationEventId, Guid TenantId);
    private sealed record UpdateOutcome(BaseCommandResponse<Guid> Response, EventCacheKeys? CacheKeys = null);

    private async Task<UpdateOutcome> UpdateAssignmentAsync(
        UpdateEventTagsCommand request, CancellationToken cancellationToken)
    {
        var eventTags = await _eventTagsRepository.FindForMutationAsync(request.EventTagId, cancellationToken);

        if (eventTags == null)
        {
            return new(BaseCommandResponse.NotFound<Guid>("Event Tag not found."));
        }

        await _authority.RequireAsync(request, eventTags.EventId, cancellationToken);

        if (eventTags.ConcurrencyStamp != request.ExpectedConcurrencyStamp)
        {
            throw new ConcurrencyConflictException(
                ConcurrencyConflictException.ConcurrentUpdate,
                $"Event tag {request.EventTagId} was modified by another request.");
        }

        var targetEventId = request.EventTagsDto.Event?.EventId ?? eventTags.EventId;
        var targetTagId = request.EventTagsDto.Tag?.TagId ?? eventTags.TagId;

        if (!await _eventTagsRepository.EventExistsAsync(targetEventId, cancellationToken))
        {
            return new(ValidationFailure("Event not found."));
        }

        var previousEventId = eventTags.EventId;
        if (targetEventId != previousEventId)
        {
            await _authority.RequireAsync(request, targetEventId, cancellationToken);
        }

        if (!await _eventTagsRepository.TagExistsAsync(targetTagId, cancellationToken))
        {
            return new(ValidationFailure("Tag not found."));
        }

        bool duplicate = await _eventTagsRepository.ExistsAsync(
            targetEventId, targetTagId, request.EventTagId, cancellationToken);
        if (duplicate)
        {
            return new(ValidationFailure("Tag is already assigned to this event."));
        }

        eventTags.EventId = targetEventId;
        eventTags.TagId = targetTagId;

        await _eventTagsRepository.UpdateAssignmentAsync(eventTags, previousEventId, cancellationToken);
        var cacheKeys = new EventCacheKeys(previousEventId, eventTags.EventId, eventTags.TenantId);

        return new(BaseCommandResponse.Success(eventTags.Id, "Event Tag updated successfully."), cacheKeys);
    }

    private async Task InvalidateCachesAsync(EventCacheKeys cacheKeys, CancellationToken cancellationToken)
    {
        await _cache.RemoveByTagAsync(CacheTags.Event(cacheKeys.DestinationEventId), cancellationToken);

        if (cacheKeys.OriginalEventId != cacheKeys.DestinationEventId)
        {
            await _cache.RemoveByTagAsync(CacheTags.Event(cacheKeys.OriginalEventId), cancellationToken);
        }

        await _cache.RemoveByTagAsync(CacheTags.EventListByTenant(cacheKeys.TenantId), cancellationToken);
    }

    private static BaseCommandResponse<Guid> ValidationFailure(string error) =>
        ValidationFailure(new List<string> { error });

    private static BaseCommandResponse<Guid> ValidationFailure(List<string> errors) =>
        BaseCommandResponse.Validation<Guid>(errors, "Event Tag update failed.");
}
