using Microsoft.EntityFrameworkCore.Design;

namespace Explore.Persistence.Migrations.SqlServer;

public sealed class SqlServerExploreDbContextFactory : IDesignTimeDbContextFactory<ExploreDbContext>
{
    public ExploreDbContext CreateDbContext(string[] args) =>
        new ExploreDbContextFactory().CreateDbContext(args);
}
