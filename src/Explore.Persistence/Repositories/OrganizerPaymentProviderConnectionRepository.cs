using Explore.Application.Contracts.Persistence;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence.QueryFilters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Repositories;

public sealed class OrganizerPaymentProviderConnectionRepository(ExploreDbContext dbContext)
    : IOrganizerPaymentProviderConnectionRepository
{
    public Task<OrganizerPaymentProviderConnection?> GetActiveByScopeAsync(
        Guid tenantId,
        Guid organizerActorId,
        string providerCode,
        string connectPlatformId,
        CancellationToken cancellationToken) =>
        dbContext.OrganizerPaymentProviderConnections
            .AsNoTracking()
            .FirstOrDefaultAsync(connection =>
                connection.TenantId == tenantId
                && connection.OrganizerActorId == organizerActorId
                && connection.ProviderCode == providerCode
                && connection.ConnectPlatformId == connectPlatformId
                && connection.StatusId != (int)OrganizerPaymentProviderConnectionStatusEnum.Disabled
                && connection.StatusId != (int)OrganizerPaymentProviderConnectionStatusEnum.Replaced,
                cancellationToken);

    public Task<bool> HasHistoricalConflictAsync(string providerCode, string connectPlatformId, string externalAccountId,
        Guid? permittedActiveConnectionId, CancellationToken cancellationToken)
    {
        Guid tenant = dbContext.TenantFilterTenantId ?? throw new InvalidOperationException("Ownership check requires a tenant.");
        if (dbContext.Database.IsRelational() && (dbContext.Database.CurrentTransaction is not { } tx ||
            tx.GetDbTransaction().IsolationLevel != System.Data.IsolationLevel.Serializable))
            throw new InvalidOperationException("Ownership check requires the binding transaction.");
        if (dbContext.Database.IsNpgsql())
            return Schema.PostgresOrganizerPaymentReadContract.HasConflictAsync(dbContext, providerCode, connectPlatformId,
                externalAccountId, permittedActiveConnectionId, cancellationToken);
        return dbContext.OrganizerPaymentProviderConnections.IgnoreAllFilters(TenantFilterBypassReasons.OrganizerPaymentExternalAccountOwnershipCheck)
            .AnyAsync(c => c.ProviderCode == providerCode && c.ConnectPlatformId == connectPlatformId && c.ExternalAccountId == externalAccountId &&
                (permittedActiveConnectionId == null || c.Id != permittedActiveConnectionId || c.TenantId != tenant || c.IsDeleted ||
                 c.StatusId == (int)OrganizerPaymentProviderConnectionStatusEnum.Disabled || c.StatusId == (int)OrganizerPaymentProviderConnectionStatusEnum.Replaced), cancellationToken);
    }


    public Task<OrganizerPaymentProviderConnection?> GetByTenantProviderAndExternalAccountForUpdateAsync(
        Guid tenantId,
        string providerCode,
        string externalAccountId,
        CancellationToken cancellationToken) =>
        dbContext.OrganizerPaymentProviderConnections
            .FirstOrDefaultAsync(connection =>
                connection.TenantId == tenantId
                && connection.ProviderCode == providerCode
                && connection.ExternalAccountId == externalAccountId,
                cancellationToken);

    public Task<OrganizerPaymentProviderConnection?> GetByTenantAndIdForUpdateAsync(
        Guid tenantId,
        Guid connectionId,
        CancellationToken cancellationToken) =>
        dbContext.OrganizerPaymentProviderConnections
            .FirstOrDefaultAsync(connection => connection.TenantId == tenantId && connection.Id == connectionId, cancellationToken);

    public async Task<IReadOnlyList<OrganizerPaymentProviderConnection>> ListByTenantAndActorAsync(
        Guid tenantId,
        Guid organizerActorId,
        CancellationToken cancellationToken) =>
        await dbContext.OrganizerPaymentProviderConnections
            .AsNoTracking()
            .Where(connection => connection.TenantId == tenantId && connection.OrganizerActorId == organizerActorId)
            .OrderBy(connection => connection.CreatedAt)
            .ThenBy(connection => connection.Id)
            .ToListAsync(cancellationToken);

    public async Task CreateAsync(OrganizerPaymentProviderConnection connection, CancellationToken cancellationToken) =>
        await dbContext.OrganizerPaymentProviderConnections.AddAsync(connection, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);
}
