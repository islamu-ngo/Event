using Explore.Application.Authorization;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Exceptions;
using Explore.Application.Contracts.Persistence;

namespace Explore.Application.Features.EventTags.Handlers.Commands;

public interface IEventTagWriteAuthority
{
    Task RequireAsync<TRequest>(TRequest request, Guid eventId, CancellationToken cancellationToken) where TRequest : notnull;
}

internal sealed class EventTagWriteAuthority(AuthorizationResourceContextResolver resolver,
    IAuthorizationProvider authorization, IEventTagsRepository repository) : IEventTagWriteAuthority
{
    public async Task RequireAsync<TRequest>(TRequest request, Guid eventId, CancellationToken cancellationToken)
        where TRequest : notnull
    {
        var resourceId = eventId.ToString();
        var context = await resolver.ResolveAsync(
            request, ResourceKinds.Event, AuthorizationActions.Update, resourceId, null, cancellationToken);
        if (context.Facts is not EventAuthorizationFacts facts || facts.EventId != eventId
            || !await repository.MatchesParentAsync(eventId, facts.ActorId, cancellationToken))
        {
            throw new AuthorizationException(ResourceKinds.Event, AuthorizationActions.Update);
        }

        var decision = await authorization.AuthorizeAsync(new AuthorizationRequest(
            AuthorizationCapabilityCatalog.Require(ResourceKinds.Event, AuthorizationActions.Update),
            resourceId,
            Facts: context.Facts), cancellationToken);
        if (!decision.IsAllowed)
        {
            if (decision.ReasonCode == AuthorizationDecisionReasonCodes.ProviderUnavailable)
            {
                throw new AuthorizationProviderUnavailableException(ResourceKinds.Event, AuthorizationActions.Update);
            }

            throw new AuthorizationException(ResourceKinds.Event, AuthorizationActions.Update);
        }
    }
}
