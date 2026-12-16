using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Event.Persistence.IntegrationTests;

internal static class InMemoryTestDbContextOptions
{
    public static DbContextOptionsBuilder<TContext> UseTestInMemoryDatabase<TContext>(
        this DbContextOptionsBuilder<TContext> builder,
        string name,
        InMemoryDatabaseRoot? root = null)
        where TContext : DbContext => builder.UseInMemoryDatabase(name, root ?? new InMemoryDatabaseRoot());

    public static DbContextOptionsBuilder UseTestInMemoryDatabase(
        this DbContextOptionsBuilder builder,
        string name,
        InMemoryDatabaseRoot? root = null) => builder.UseInMemoryDatabase(name, root ?? new InMemoryDatabaseRoot());
}
