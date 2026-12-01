using Microsoft.EntityFrameworkCore.Design;

namespace Explore.Persistence.Migrations.MySql;

public sealed class MySqlExploreDbContextFactory : IDesignTimeDbContextFactory<ExploreDbContext>
{
    public ExploreDbContext CreateDbContext(string[] args) =>
        new ExploreDbContextFactory().CreateDbContext(args);
}
