using Explore.API.Controllers;
using Explore.Application.Authentication;
using Explore.Application.Constants;
using Explore.Application.Contracts.Services;
using Explore.Domain.Constants;
using Explore.Domain.ValueObjects;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Explore.API.Authentication;

/// <summary>Private routing evidence only. Authentication still consumes the original signed assertion.</summary>
internal sealed class AtprotoProvisioningRoute(
    AtprotoBootstrapIdentity assertion, Guid pendingId, string slug, IServiceScopeFactory scopes)
{
    internal Guid PendingId => pendingId;

    internal static bool IsAuthenticated(HttpContext context, Guid? tenantId) =>
        context.Features.Get<AtprotoProvisioningRoute>() is { } route
        && route.TenantId == tenantId && IsSessionPost(context)
        && context.User.Identity is { IsAuthenticated: true, AuthenticationType: ApiAuthenticationSchemeNames.AtprotoBootstrap };

    private Guid TenantId => assertion.TenantId;

    internal static bool IsSessionPost(HttpContext context)
    {
        var action = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        return HttpMethods.IsPost(context.Request.Method) && context.Request.Path.Value == AtprotoJwtOptions.BridgePath
            && action?.ControllerTypeInfo.AsType() == typeof(AtprotoSessionController)
            && action.MethodInfo.Name == nameof(AtprotoSessionController.BootstrapSession);
    }

    internal static async Task<Guid?> ResolveAsync(HttpContext context, string slug,
        AsyncServiceScope routingScope, IServiceScopeFactory scopes)
    {
        var request = context.Request;
        if (!request.Headers.TryGetValue(AtprotoJwtOptions.BootstrapHeaderName, out var header)
            || header.Count != 1)
            return null;

        var token = context.RequestAborted;
        var routingServices = routingScope.ServiceProvider;
        var authentication = routingServices.GetRequiredService<AtprotoJwtService>();
        var identity = await authentication.ValidateBootstrapAsync(header[0]!, PlatformDefaults.DefaultTenantId,
            request.Method, AtprotoJwtOptions.BridgePath, token);
        if (identity is not { Classification: "person", TargetActorId: null, ExpectedTargetActorConcurrencyStamp: null }
            || !identity.IsCurrentForBridgeWrite(routingServices.GetRequiredService<TimeProvider>().GetUtcNow())
            || !AtprotoDid.TryParse(identity.Did, out var did))
            return null;

        var account = PlatformIdentityPrincipalExtensions.CreateAtprotoAccountKey(did);
        var provider = routingServices.GetRequiredService<IConfiguredAdministratorBootstrapProvider>();
        var binding = await provider.GetVerifiedBindingAsync(account, token);
        if (binding?.PendingSetupId is not { } pendingId || pendingId == Guid.Empty || binding.AccountKey != account)
            return null;

        var lifecycle = routingServices.GetRequiredService<ITenantLifecycleAccessService>();
        if (!await lifecycle.MatchesProvisioningDefaultAsync(slug, token)) return null;
        context.Features.Set(new AtprotoProvisioningRoute(identity, pendingId, slug, scopes));
        return PlatformDefaults.DefaultTenantId;
    }

    internal bool Matches(AtprotoBootstrapIdentity identity) => assertion == identity;

    internal async Task RequirePendingAsync(Guid? verifiedPendingId, CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var lifecycle = scope.ServiceProvider.GetRequiredService<ITenantLifecycleAccessService>();
        if (verifiedPendingId != pendingId || !await lifecycle.MatchesProvisioningDefaultAsync(slug, token))
            throw new UnauthorizedAccessException("The private AT Protocol setup route is no longer available.");
    }
}
