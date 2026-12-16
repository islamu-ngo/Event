using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.DTOs.EventTags.Validators;
using Explore.Application.Features.EventTags.Requests.Commands;
using Explore.Application.Responses;
using Explore.Application.Contracts.Operations;

namespace Explore.Application.Features.EventTags.Handlers.Commands;

public class CreateEventTagsCommandHandler : ICommandHandler<CreateEventTagsCommand, BaseCommandResponse<Guid>>
{
    private readonly IEventTagsRepository _eventTagsRepository;
    private readonly ITenantContext _tenantContext;
    private readonly IEventTagWriteAuthority _authority;

    public CreateEventTagsCommandHandler(
        IEventTagsRepository eventTagsRepository,
        ITenantContext tenantContext,
        IEventTagWriteAuthority authority)
    {
        _eventTagsRepository = eventTagsRepository;
        _tenantContext = tenantContext;
        _authority = authority;
    }

    public Task<BaseCommandResponse<Guid>> ExecuteAsync(CreateEventTagsCommand request, CancellationToken cancellationToken) =>
        _eventTagsRepository.ExecuteMutationAsync(token => CreateAsync(request, token), cancellationToken);

    private async Task<BaseCommandResponse<Guid>> CreateAsync(CreateEventTagsCommand request, CancellationToken cancellationToken)
    {
        await _authority.RequireAsync(request, request.EventTagsDto.EventId, cancellationToken);
        var validator = new CreateEventTagsDtoValidator(_eventTagsRepository);
        var validationResult = await validator.ValidateAsync(request.EventTagsDto, cancellationToken);

        if (!validationResult.IsValid)
        {
            return BaseCommandResponse.Validation<Guid>(
                validationResult.Errors.Select(error => error.ErrorMessage),
                "Event Tag assignment failed.");
        }

        var eventTags = new Domain.EventTags
        {
            EventId = request.EventTagsDto.EventId,
            TenantId = _tenantContext.TenantId,
            TagId = request.EventTagsDto.TagId,
            Event = null!,
            Tag = null!,
            Tenant = null!
        };

        eventTags = await _eventTagsRepository.CreateAsync(eventTags, cancellationToken);

        return BaseCommandResponse.Success(eventTags.Id, "Event Tag assigned successfully.");
    }
}
