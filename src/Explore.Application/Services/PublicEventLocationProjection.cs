using System.Collections.Immutable;
using Explore.Application.Contracts.LocationPrivacy;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.Location;
using Explore.Application.Exceptions;
using Explore.Domain;

namespace Explore.Application.Services;

internal readonly record struct PublicEventLocationPlacement(
    Guid TenantId,
    Guid EventId,
    Guid? EventLocationId,
    Guid? RoomId);

internal static class PublicEventLocationProjection
{
    public static DateTimeOffset ResolveRevealBoundary(EventLocation location, TimeSpan defaultRevealOffset)
    {
        if (!EventLocationDisclosureEvaluator.TryResolveEffectiveRevealTime(
                location, defaultRevealOffset, out var reveal))
            throw new EventDiscoveryUnavailableException();
        return new DateTimeOffset(reveal);
    }

    public static async Task<IReadOnlyDictionary<Guid, EventLocationPublicDto>> ResolveAsync(
        IEventLocationDisclosureService disclosureService,
        IEnumerable<PublicEventLocationPlacement> placements,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(disclosureService);
        ArgumentNullException.ThrowIfNull(placements);

        EventLocationDisclosureRequest[] requests = placements
            .Where(placement => placement.EventLocationId.HasValue)
            .Select(placement => new EventLocationDisclosureRequest(
                placement.TenantId,
                placement.EventId,
                placement.EventLocationId!.Value,
                placement.RoomId,
                RequesterUserId: null,
                EventLocationDisclosurePurpose.Public))
            .ToArray();
        if (requests.Length == 0)
        {
            return ImmutableDictionary<Guid, EventLocationPublicDto>.Empty;
        }

        IReadOnlyDictionary<Guid, EventLocationDisclosureResult> results =
            await disclosureService.ResolvePublicProgramAsync(requests, cancellationToken);
        return results.ToImmutableDictionary(
            pair => pair.Key,
            pair => EventLocationPublicDto.FromDisclosureResult(pair.Value));
    }
}
