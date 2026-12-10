using Explore.Application.Configuration;
using Explore.Persistence;
using Explore.Persistence.Database;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Event.Testing.Persistence;

/// <summary>
/// Configures production persistence for one SQLite file. Configuration is in-memory only, so no machine
/// environment variable can redirect a test to another database.
/// </summary>
internal static class TestPersistenceComposition
{
    internal const string EnvironmentName = "Testing";

    internal static IConfiguration Configuration(string databasePath) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = nameof(PrimaryDatabaseProvider.Sqlite),
                ["Database:Database"] = databasePath,
                // Co-located keeps the privacy-erasure authority inside the same file, so a clone carries it.
                ["PrivacyErasure:Authority:Topology"] = nameof(PrivacyErasureAuthorityTopology.CoLocated),
            })
            .Build();

    /// <summary>Composes the production persistence root over the file, with the test's clock.</summary>
    internal static ServiceProvider Compose(IConfiguration configuration, FakeTimeProvider time)
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging();
        // Registered before composition: the root only adds the system clock when none is registered.
        services.AddSingleton<TimeProvider>(time);
        services.ConfigurePersistenceServices(configuration, environmentName: EnvironmentName);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    internal static IHostEnvironment HostEnvironment() => new TestingHostEnvironment();

    private sealed class TestingHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = TestPersistenceComposition.EnvironmentName;
        public string ApplicationName { get; set; } = typeof(TestPersistenceComposition).Assembly.GetName().Name!;
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
