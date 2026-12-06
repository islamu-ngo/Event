using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Database.ProviderPrimitives;

public sealed class OrganizerReadinessScopes(PrimaryDatabaseConnectionOptions workerOptions, ITenantExploreDbContextFactory tenantFactory) : IOrganizerReadinessScopes
{
    public async Task<IOrganizerReadinessScope> OpenAsync(Guid tenant, CancellationToken token)
    {
        if (tenant == Guid.Empty) throw new ArgumentException("Readiness requires its acquired tenant.", nameof(tenant));
        if (workerOptions.Provider != PrimaryDatabaseProvider.PostgreSql)
            return new Scope(await tenantFactory.CreateDbContextAsync(tenant, token));
        if (workerOptions.Role != PrimaryDatabaseRole.Global) throw new InvalidOperationException("Invalid readiness worker enrollment.");
        var builder = new DbContextOptionsBuilder<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, workerOptions);
        builder.AddInterceptors(PostgresTenantSessionInterceptor.ForOrganizerReadiness(workerOptions.Username ?? throw new InvalidOperationException("Missing worker enrollment.")));
        var db = new ExploreDbContext(builder.Options);
        try
        {
            db.TenantContext = new BoundTenant(tenant);
            db.BindTenantLease();
            await db.Database.OpenConnectionAsync(token);
            return new Scope(db);
        }
        catch { await db.DisposeAsync(); throw; }
    }
    private sealed record BoundTenant(Guid TenantId) : ITenantContext;
    private sealed class Scope(ExploreDbContext db) : IOrganizerReadinessScope
    {
        public IOrganizerPaymentProviderConnectionRepository Connections { get; } = new OrganizerPaymentProviderConnectionRepository(db);
        public IUnitOfWork UnitOfWork { get; } = new EfCoreUnitOfWork(db);
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
}
