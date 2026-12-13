using System;
using System.Threading;
using System.Threading.Tasks;
using Explore.Application.Contracts.Persistence;
using FluentValidation;

namespace Explore.Application.DTOs.EventTags.Validators;

public class CreateEventTagsDtoValidator : AbstractValidator<CreateEventTagsDto>
{
    private readonly IEventTagsRepository _eventTagsRepository;

    public CreateEventTagsDtoValidator(IEventTagsRepository eventTagsRepository)
    {
        _eventTagsRepository = eventTagsRepository;

        RuleFor(x => x.EventId)
            .NotEmpty().WithMessage("{PropertyName} is required")
            .MustAsync(eventTagsRepository.EventExistsAsync)
            .WithMessage("{PropertyName} not found");

        RuleFor(x => x.TagId)
            .NotEmpty().WithMessage("{PropertyName} is required")
            .MustAsync(eventTagsRepository.TagExistsAsync)
            .WithMessage("{PropertyName} not found");

        RuleFor(x => x)
            .MustAsync(IsUnassignedAsync)
            .WithMessage("This Tag is already assigned to this Event");
    }

    private async Task<bool> IsUnassignedAsync(CreateEventTagsDto dto, CancellationToken cancellationToken)
    {
        return !await _eventTagsRepository.ExistsAsync(dto.EventId, dto.TagId, excludingAssignmentId: null, cancellationToken);
    }
}
