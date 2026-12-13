using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Database;

/// <summary>Creates a tenant-bound writer only for the selected PostgreSQL deployment.</summary>
public sealed class EventTagMutationDatabase
{
    private readonly DbContextOptions<ExploreDbContext> _options;
    internal PostgresNativeQueueEnrollment Enrollment { get; }

    internal EventTagMutationDatabase(PrimaryDatabaseConnectionOptions runtime, PrimaryDatabaseConnectionOptions global,
        PrimaryDatabaseConnectionOptions selected, PostgresNativeQueueEnrollment enrollment)
    {
        enrollment.RequireDedicatedDatabase(runtime, global, selected, PrimaryDatabaseRole.EventTagMutation);
        Enrollment = enrollment;
        var builder = new DbContextOptionsBuilder<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(builder, selected);
        builder.AddInterceptors(PostgresTenantSessionInterceptor.Instance);
        _options = builder.Options;
    }

    internal ExploreDbContext Open(ExploreDbContext request)
    {
        request.RequireBoundTenantLease();
        var writer = new ExploreDbContext(_options) { TenantContext = request.TenantContext, IsEventTagMutationOwner = true };
        writer.BindTenantLease();
        return writer;
    }
}
