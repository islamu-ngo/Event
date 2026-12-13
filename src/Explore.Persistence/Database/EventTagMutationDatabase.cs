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
        enrollment.Validate();
        if (runtime.Provider != PrimaryDatabaseProvider.PostgreSql || runtime.Role != PrimaryDatabaseRole.Runtime
            || runtime.Username != enrollment.RuntimeLogin || global.Username != enrollment.GlobalLogin
            || selected.Role != PrimaryDatabaseRole.EventTagMutation || string.IsNullOrWhiteSpace(selected.Password)
            || selected.Username != enrollment.EventTagMutationLogin || string.IsNullOrWhiteSpace(selected.Username)
            || selected.Password == runtime.Password || selected.Password == global.Password
            || (selected with { Role = runtime.Role, Username = runtime.Username, Password = runtime.Password }) != runtime)
            throw new InvalidOperationException("event_tag_database_mismatch");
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
