using Explore.Application.Contracts.Infrastructure;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Explore.Persistence.Database;

/// <summary>Owns the retirement credential while preserving the original request's route.</summary>
internal sealed class TenantRetirementDbContextFactory
{
    private readonly PooledDbContextFactory<ExploreDbContext> _pool;

    public TenantRetirementDbContextFactory(
        PrimaryDatabaseConnectionOptions runtime,
        PrimaryDatabaseConnectionOptions global,
        PrimaryDatabaseConnectionOptions retirement,
        PostgresNativeQueueEnrollment? enrollment)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(global);
        ArgumentNullException.ThrowIfNull(retirement);
        if (runtime.Role != PrimaryDatabaseRole.Runtime || global.Role != PrimaryDatabaseRole.Global
            || retirement.Role != PrimaryDatabaseRole.TenantRetirement)
            throw new InvalidOperationException("tenant_retirement_configuration_incomplete");
        foreach (var options in new[] { runtime, global, retirement })
            PrimaryDatabaseConfiguration.Validate(options);
        if (retirement.Provider != runtime.Provider || retirement.Host != runtime.Host
            || retirement.Port != runtime.Port || retirement.Database != runtime.Database
            || retirement.Schema != runtime.Schema || retirement.TlsMode != runtime.TlsMode
            || retirement.TrustServerCertificate != runtime.TrustServerCertificate
            || retirement.ServerFlavor != runtime.ServerFlavor || retirement.ServerVersion != runtime.ServerVersion)
            throw new InvalidOperationException("tenant_retirement_database_mismatch");
        if (retirement.Provider != PrimaryDatabaseProvider.Sqlite
            && (retirement.Username == runtime.Username || retirement.Username == global.Username
                || retirement.Password == runtime.Password || retirement.Password == global.Password))
            throw new InvalidOperationException("tenant_retirement_credentials_must_be_distinct");
        var builder = new DbContextOptionsBuilder<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, retirement);
        if (retirement.Provider == PrimaryDatabaseProvider.PostgreSql)
        {
            ArgumentNullException.ThrowIfNull(enrollment);
            enrollment.Validate();
            if (retirement.Username != enrollment.TenantRetirementLogin)
                throw new InvalidOperationException("tenant_retirement_enrollment_mismatch");
            builder.AddInterceptors(PostgresTenantSessionInterceptor.ForTenantRetirement(enrollment));
        }
        _pool = new PooledDbContextFactory<ExploreDbContext>(builder.Options, 32);
    }

    internal async Task<ExploreDbContext> CreateAsync(
        Guid? originalTenantId, CancellationToken cancellationToken)
    {
        if (originalTenantId == Guid.Empty)
            throw new ArgumentOutOfRangeException(nameof(originalTenantId));
        var context = await _pool.CreateDbContextAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            context.ClearTenantFilterBypass();
            context.TenantContext = originalTenantId is { } tenant ? new OriginalTenant(tenant) : null;
            context.CurrentUserService = null;
            context.BindTenantLease();
            context.BindTenantRetirementOwner();
            await context.Database.OpenConnectionAsync(cancellationToken);
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    private sealed record OriginalTenant(Guid TenantId) : ITenantContext;
}
