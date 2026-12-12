using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain.Enums;
using Microsoft.AspNetCore.Http;

namespace Explore.Infrastructure.Services;

/// <summary>Consumed bridge assertion. Only the matching PDS-verified configured claim may use it.</summary>
internal sealed class AtprotoSetupAssertion(
    HttpContext original, ClaimsIdentity identity, Guid tenantId, ProviderAccountKey account,
    Func<DateTimeOffset, bool> isCurrent)
{
    internal void RequireCurrent(HttpContext request, TrustedSetupSettingsSource source, DateTimeOffset now)
    {
        if (!ReferenceEquals(request, original) || !ReferenceEquals(request.Features.Get<AtprotoSetupAssertion>(), this)
            || !source.IsOriginalBridgePrincipal(request.User)
            || request.User.Identities.ToArray() is not [var authenticated] || !ReferenceEquals(authenticated, identity)
            || !identity.IsAuthenticated || tenantId == Guid.Empty || source.VerifiedAtprotoTenantId != tenantId
            || account.ProviderKind != AuthenticationProviderKind.Atproto || account != source.ConfiguredAccount
            || account != source.Account || source.Local is not null || !isCurrent(now))
            throw new UnauthorizedAccessException("The original AT Protocol setup assertion is no longer current.");
    }
}
