using Explore.API.Attributes;
using Explore.API.Authentication;
using Explore.API.Configuration;
using Explore.API.Controllers;
using Explore.Application.Contracts.Services;
using Explore.Application.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;

namespace Explore.API.Middleware;

/// <summary>Fresh lifecycle enforcement after trusted binding, before response replay and output caching.</summary>
public sealed class TenantLifecycleAccessMiddleware(RequestDelegate next)
{
    /// <summary>
    /// Rechecks lifecycle before replay or caching, preserving no-store global management and authorized private-session exceptions.
    /// </summary>
    public async Task InvokeAsync(HttpContext context, ITenantContextAccessor tenantContext,
        ITenantLifecycleAccessService lifecycle, IProblemDetailsService problems,
        IOptions<McpAdapterSettings> mcpOptions)
    {
        if (IsVerifiedAccountOperation(context) && context.User.Identity?.IsAuthenticated == true)
        {
            // These exact actions resolve their own active target and account.
            // Joining selects a fresh ordinary owner and enforces admission at commit.
            context.Response.Headers.CacheControl = "private, no-store";
            await next(context);
            return;
        }

        if (context.GetEndpoint()?.Metadata.GetMetadata<InstanceManagementAttribute>() is not null)
        {
            context.Response.Headers.CacheControl = "no-store";
            await next(context);
            return;
        }

        bool tenantSurface = ApiTenantResolutionMiddleware.IsTenantSurface(context, mcpOptions.Value);
        bool privateSessionRead = IsPrivateAdministratorSessionRead(context.GetEndpoint());
        if (privateSessionRead && !tenantContext.IsResolved)
        {
            context.Response.Headers.CacheControl = "no-store";
            await next(context);
            return;
        }
        if (!tenantContext.IsResolved && ApiTenantResolutionMiddleware.IsApiKeyManagementRequest(context.Request))
        {
            context.Response.Headers.CacheControl = "no-store";
            await next(context);
            return;
        }
        if (!tenantSurface || ApiTenantResolutionMiddleware.IsTenantExemptPath(context.Request)
            || IsExistingAuthenticationOrSignedCallback(context)
            || HttpMethods.IsGet(context.Request.Method)
                && context.Request.Path.Equals(new PathString("/api/instance/settings/branding"), StringComparison.OrdinalIgnoreCase)
                && context.User.Identities.Any(identity => identity.IsAuthenticated
                    && identity.AuthenticationType == Explore.Application.Constants.ApiAuthenticationSchemeNames.SetupSecret))
        {
            await next(context);
            return;
        }

        bool management = context.GetEndpoint()?.Metadata.GetMetadata<TenantLifecycleManagementAttribute>() is not null;
        bool allowed = management
            ? context.User.Identity?.IsAuthenticated == true
                && await lifecycle.CanManageAsync(tenantContext.TenantId, context.RequestAborted)
            : await lifecycle.IsPublicAsync(tenantContext.TenantId, context.RequestAborted)
                || privateSessionRead
                    && context.User.Identity?.IsAuthenticated == true
                    && await lifecycle.CanManageAsync(tenantContext.TenantId, context.RequestAborted)
                || (IsUserSynchronization(context.GetEndpoint())
                    || AtprotoProvisioningRoute.IsAuthenticated(context, tenantContext.TenantId))
                    && context.User.Identity?.IsAuthenticated == true
                    && await lifecycle.CanAttemptConfiguredAdministratorSyncAsync(tenantContext.TenantId, context.RequestAborted);
        if (allowed)
        {
            if (management || privateSessionRead || IsUserSynchronization(context.GetEndpoint()))
                context.Response.Headers.CacheControl = "no-store";
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.Headers.CacheControl = "no-store";
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "tenant_lifecycle_unavailable",
                Extensions = { ["code"] = "tenant_lifecycle_unavailable" }
            }
        });
    }

    internal static bool IsUserSynchronization(Endpoint? endpoint)
    {
        var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();
        return action is not null
            && action.ControllerTypeInfo.AsType() == typeof(UserController)
            && action.MethodInfo.Name == nameof(UserController.SyncUser);
    }

    internal static bool IsVerifiedAccountContinuation(HttpContext context)
    {
        var action = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        return HttpMethods.IsPost(context.Request.Method)
            && action is not null
            && action.ControllerTypeInfo.AsType() == typeof(VerifiedAccountContinuationController)
            && action.MethodInfo.Name == nameof(VerifiedAccountContinuationController.Resolve);
    }

    internal static bool IsVerifiedAccountOperation(HttpContext context)
    {
        if (IsVerifiedAccountContinuation(context))
            return true;
        var action = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        return HttpMethods.IsPost(context.Request.Method)
            && action is not null
            && action.ControllerTypeInfo.AsType() == typeof(VerifiedTenantJoinController)
            && action.MethodInfo.Name == nameof(VerifiedTenantJoinController.Join);
    }

    internal static bool IsPrivateAdministratorSessionRead(Endpoint? endpoint)
    {
        var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (action is null) return false;
        return action.ControllerTypeInfo.AsType() == typeof(UserController)
            && action.MethodInfo.Name is nameof(UserController.GetCurrentUser) or nameof(UserController.GetAdminAuthority);
    }

    private static bool IsExistingAuthenticationOrSignedCallback(HttpContext context)
    {
        var action = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        return action is not null
            && (action.ControllerTypeInfo.AsType() == typeof(LocalAuthController)
                && action.MethodInfo.Name == nameof(LocalAuthController.Login)
                || action.ControllerTypeInfo.AsType() == typeof(LocalCredentialReplacementController)
                && action.MethodInfo.Name == nameof(LocalCredentialReplacementController.Complete)
                && context.User.TryGetLocalCredentialReplacementAuthority() is not null
                || action.ControllerTypeInfo.AsType() == typeof(IncomingWebhooksController)
                && action.MethodInfo.Name is nameof(IncomingWebhooksController.RecordStripeConnectCallback)
                    or nameof(IncomingWebhooksController.RecordSvixOperationalCallback)
                || action.ControllerTypeInfo.AsType() == typeof(RegistrationProviderCallbackController)
                && action.MethodInfo.Name == nameof(RegistrationProviderCallbackController.RecordCallback));
    }
}
