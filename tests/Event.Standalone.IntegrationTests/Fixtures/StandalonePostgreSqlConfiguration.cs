using System.Globalization;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Persistence.Database;

namespace Event.Standalone.IntegrationTests.Fixtures;

internal static class StandalonePostgreSqlConfiguration
{
    internal static Dictionary<string, string?> ServingSettings(this PostgreSqlContainerFixture postgres)
    {
        var runtime = postgres.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime);
        var settings = new Dictionary<string, string?>
        {
            ["Database:Provider"] = nameof(PrimaryDatabaseProvider.PostgreSql),
            ["Database:Host"] = runtime.Host,
            ["Database:Port"] = runtime.Port?.ToString(CultureInfo.InvariantCulture),
            ["Database:Database"] = runtime.Database,
            ["Database:Schema"] = runtime.Schema,
            ["PrivacyErasure:Authority:Topology"] = "CoLocated",
            ["IdentityDatabase:Topology"] = "Colocated"
        };
        foreach (var role in Enum.GetValues<PrimaryDatabaseRole>())
        {
            var account = postgres.GetNativeQueueOptions(role);
            settings[$"Database:{role}:Username"] = account.Username;
            // Enrollment checks the login name, but the serving host must never acquire its credentials.
            if (role == PrimaryDatabaseRole.Migrator) continue;
            settings[$"Database:{role}:Password"] = account.Password;
            settings[$"Database:{role}:TlsMode"] = account.TlsMode.ToString();
        }
        return settings;
    }
}
