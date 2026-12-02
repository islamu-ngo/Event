using Microsoft.EntityFrameworkCore.Design;

namespace Explore.Persistence.Migrations.Sqlite;

public sealed class SqliteExploreDbContextFactory : IDesignTimeDbContextFactory<ExploreDbContext>
{
    public ExploreDbContext CreateDbContext(string[] args) =>
        new ExploreDbContextFactory().CreateDbContext(args);
}
