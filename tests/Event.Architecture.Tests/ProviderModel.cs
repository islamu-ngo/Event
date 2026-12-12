using Explore.Persistence;
using Explore.Persistence.Database;

namespace Event.Architecture.Tests;

internal static class ProviderModel
{
    internal static ExploreDbContext Create(PrimaryDatabaseProvider provider)
    {
        string version = provider switch
        {
            PrimaryDatabaseProvider.MySql => "8.4",
            PrimaryDatabaseProvider.MariaDb => "11.4",
            _ => string.Empty
        };
        return new ExploreDbContextFactory().CreateDbContext(
            ["--DesignTime:ModelOnly=true", "--DOTNET_ENVIRONMENT=Testing",
                $"--Database:Provider={provider}", $"--Database:ServerVersion={version}"]);
    }
}
