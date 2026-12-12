using Explore.Application.Contracts.Infrastructure;
using Explore.Persistence.Security;
using Explore.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Database;

/// <summary>Owns an independent ordinary pool without resolving request or Global contexts.</summary>
public sealed class TenantExploreDbContextFactory : ITenantExploreDbContextFactory
{
    private readonly PooledDbContextFactory<ExploreDbContext> _pool;

    public TenantExploreDbContextFactory(PrimaryDatabaseConnectionOptions options, int poolSize = 128,
        params IInterceptor[] interceptors)
        : this(options, poolSize, interceptors, null) { }

    public static TenantExploreDbContextFactory WithExecutionStrategy<TFactory>(
        PrimaryDatabaseConnectionOptions options, params IInterceptor[] interceptors)
        where TFactory : class, IExecutionStrategyFactory =>
        new(options, 1, interceptors, builder => builder.ReplaceService<IExecutionStrategyFactory, TFactory>());

    private TenantExploreDbContextFactory(PrimaryDatabaseConnectionOptions options, int poolSize,
        IInterceptor[] interceptors, Action<DbContextOptionsBuilder<ExploreDbContext>>? configureStrategy)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Role != PrimaryDatabaseRole.Runtime)
            throw new ArgumentException("Tenant contexts require ordinary Runtime database options.", nameof(options));

        var builder = new DbContextOptionsBuilder<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, options);
        if (options.Provider == PrimaryDatabaseProvider.PostgreSql)
            builder.AddInterceptors(PostgresTenantSessionInterceptor.RuntimeInstance);
        if (interceptors.Length != 0)
            builder.AddInterceptors(interceptors);
        configureStrategy?.Invoke(builder);
        _pool = new PooledDbContextFactory<ExploreDbContext>(builder.Options, poolSize);
    }

    public ExploreDbContext CreateDbContext(Guid tenantId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId, Guid.Empty);
        var context = _pool.CreateDbContext();
        try
        {
            return Bind(context, tenantId);
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    public async Task<ExploreDbContext> CreateDbContextAsync(
        Guid tenantId, CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant contexts require an exact tenant.", nameof(tenantId));

        var context = await _pool.CreateDbContextAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Bind(context, tenantId);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    private static ExploreDbContext Bind(ExploreDbContext context, Guid tenantId)
    {
        context.ClearTenantFilterBypass();
        context.TenantContext = new TenantIdentity(tenantId);
        context.CurrentUserService = null;
        context.BindTenantLease();
        return context;
    }

    private sealed record TenantIdentity(Guid TenantId) : ITenantContext;
}
