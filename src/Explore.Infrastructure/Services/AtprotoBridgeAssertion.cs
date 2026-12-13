using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain.Enums;
using Microsoft.AspNetCore.Http;

namespace Explore.Infrastructure.Services;

/// <summary>Single-use bridge assertion bound to the original request, tenant and independently verified DID.</summary>
internal sealed class AtprotoBridgeAssertion(
    HttpContext original, ClaimsIdentity identity, Guid tenantId, ProviderAccountKey account,
    Func<DateTimeOffset, bool> isCurrent, Func<Guid?, CancellationToken, Task>? requirePending)
{
    internal Task RequireProvisioningAsync(Guid? verifiedPendingId, CancellationToken token) =>
        requirePending?.Invoke(verifiedPendingId, token) ?? Task.CompletedTask;

    internal void RequireCurrent(HttpContext request, TrustedSetupSettingsSource source, DateTimeOffset now)
    {
        if (!source.IsOriginalEnrollmentPrincipal(request.User) || source.EnrollmentTenantId != tenantId
            || account != source.ConfiguredAccount || account != source.Account || source.Local is not null)
            throw new UnauthorizedAccessException("Expected the original configured AT Protocol claimant.");
        RequireCurrent(request, now);
    }

    private void RequireCurrent(HttpContext request, DateTimeOffset now)
    {
        if (!ReferenceEquals(request, original) || !ReferenceEquals(request.Features.Get<AtprotoBridgeAssertion>(), this)
            || request.User.Identities.ToArray() is not [var authenticated] || !ReferenceEquals(authenticated, identity)
            || !identity.IsAuthenticated || tenantId == Guid.Empty
            || account.ProviderKind != AuthenticationProviderKind.Atproto || !isCurrent(now))
            throw new UnauthorizedAccessException("The original AT Protocol bridge assertion is no longer current.");
    }

    internal static CaptureAtprotoBridge Capture(IHttpContextAccessor accessor, TimeProvider clock) =>
        (principal, selectedTenant, verifiedAccount) =>
        {
            var request = accessor.HttpContext;
            var assertion = request?.Features.Get<AtprotoBridgeAssertion>()
                ?? throw new UnauthorizedAccessException("Expected an authenticated AT Protocol bridge request.");
            void Check()
            {
                if (!ReferenceEquals(accessor.HttpContext, request) || !ReferenceEquals(request.User, principal)
                    || assertion.Account != verifiedAccount || assertion.TenantId != selectedTenant)
                    throw new UnauthorizedAccessException("The verified AT Protocol bridge binding changed.");
                assertion.RequireCurrent(request, clock.GetUtcNow());
            }
            Check();
            return Check;
        };

    private Guid TenantId => tenantId;
    private ProviderAccountKey Account => account;
}
