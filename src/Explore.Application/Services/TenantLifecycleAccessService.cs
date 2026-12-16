using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.ValueObjects;

namespace Explore.Application.Services;

public sealed class TenantLifecycleAccessService(ITenantRepository tenants, IAdminContext adminContext,
    IInstanceBootstrapStateReader bootstrapReader, ITenantLookupSource publicDirectory)
    : ITenantLifecycleAccessService
{
    public async Task<bool> IsPublicAsync(Guid? tenantId, CancellationToken cancellationToken = default)
    {
        if (tenantId is not { } id || id == Guid.Empty)
            return false;

        var activeTenants = await publicDirectory.GetTenantLookupsAsync(cancellationToken);
        return activeTenants.Any(tenant => tenant.TenantId == id);
    }

    public async Task<bool> CanAttemptConfiguredAdministratorSyncAsync(Guid? tenantId, CancellationToken cancellationToken = default) =>
        tenantId == PlatformDefaults.DefaultTenantId
        && await IsProvisioningDefaultAsync(null, cancellationToken)
        && await HasConfiguredAdministratorAsync(cancellationToken);

    public Task<bool> MatchesProvisioningDefaultAsync(string tenantSlug, CancellationToken cancellationToken = default) =>
        IsProvisioningDefaultAsync(tenantSlug.Trim(), cancellationToken);

    private async Task<bool> IsProvisioningDefaultAsync(string? slug, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsNoTrackingAsync(PlatformDefaults.DefaultTenantId, cancellationToken);
        return tenant?.TenantStatusId == (int)TenantStatusEnum.Provisioning
            && (slug is null || string.Equals(tenant.Slug, slug, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<bool> HasConfiguredAdministratorAsync(CancellationToken cancellationToken)
    {
        var bootstrap = await bootstrapReader.GetCurrent(cancellationToken);
        return bootstrap is
        {
            Mode: InstanceBootstrapMode.ConfiguredAdministrator,
            Status: InstanceBootstrapStatus.Pending or InstanceBootstrapStatus.Completed
        };
    }

    public async Task<Guid?> ResolveConfiguredAdministratorTenantAsync(string tenantSlug, CancellationToken cancellationToken = default)
    {
        return await MatchesProvisioningDefaultAsync(tenantSlug, cancellationToken)
            && await HasConfiguredAdministratorAsync(cancellationToken)
            ? PlatformDefaults.DefaultTenantId : null;
    }

    public async Task<bool> CanManageAsync(Guid? tenantId, CancellationToken cancellationToken = default)
    {
        if (tenantId is not { } id || id == Guid.Empty)
            return false;

        var tenant = await tenants.GetByIdAsNoTrackingAsync(id, cancellationToken);
        if (tenant is null)
            return false;

        bool instanceAdministrator = await adminContext.IsInstanceAdminAsync(cancellationToken);
        Guid? authorizedTenant = !instanceAdministrator && await adminContext.IsTenantAdminAsync(id, cancellationToken)
            ? id : null;
        return TenantLifecycleAccessPolicy.AllowsManagement(id, tenant.TenantStatusId, authorizedTenant, instanceAdministrator);
    }
}
