using System.Globalization;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Persistence.Database;
using Npgsql;

namespace Event.Api.IntegrationTests.Fixtures;

internal static class TestDatabaseConfiguration
{
    public static void AddPostgreSql(IDictionary<string, string?> configuration, PostgreSqlContainerFixture database)
    {
        var runtime = database.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime);
        AddPostgreSql(configuration, PrimaryDatabaseConfiguration.BuildConnectionString(runtime).ConnectionString);
        configuration["PrivacyErasure:Authority:Topology"] = "CoLocated";
        foreach (var role in Enum.GetValues<PrimaryDatabaseRole>())
        {
            var account = database.GetNativeQueueOptions(role);
            configuration[$"Database:{role}:Database"] = account.Database;
            configuration[$"Database:{role}:Username"] = account.Username;
            if (role == PrimaryDatabaseRole.Migrator) continue;
            configuration[$"Database:{role}:Password"] = account.Password;
            configuration[$"Database:{role}:TlsMode"] = account.TlsMode.ToString();
        }
    }

    public static void AddPostgreSql(IDictionary<string, string?> configuration, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var parsed = new NpgsqlConnectionStringBuilder(connectionString);
        var trustServerCertificate = parsed.TryGetValue("Trust Server Certificate", out var trustValue)
            && bool.TryParse(trustValue?.ToString(), out var trust)
            && trust;
        configuration["Database:Provider"] = "PostgreSql";
        configuration["Database:Host"] = parsed.Host;
        configuration["Database:Port"] = parsed.Port.ToString(CultureInfo.InvariantCulture);
        configuration["Database:Database"] = parsed.Database;
        configuration["Database:Runtime:Database"] = parsed.Database;
        configuration["Database:Runtime:Username"] = parsed.Username;
        configuration["Database:Runtime:Password"] = parsed.Password;
        configuration["Database:Runtime:TlsMode"] = parsed.SslMode switch
        {
            SslMode.Disable => "Disabled",
            SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull => "Required",
            _ => "Prefer",
        };
        configuration["Database:Runtime:TrustServerCertificate"] = trustServerCertificate.ToString();
    }
}
