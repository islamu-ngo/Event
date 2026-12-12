using System.Globalization;
using Explore.Application.Configuration;
using Explore.Persistence.Database;
using Explore.Persistence.Identity;
using Explore.Persistence.Schema;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Event.Testing.Persistence;

/// <summary>Provisions one database in a disposable test cluster, then restores its data in place.</summary>
public sealed class PostgreSqlTestDatabase
{
    private readonly PostgreSqlDatabaseSnapshot _snapshot;

    private PostgreSqlTestDatabase(PostgreSqlDatabaseSnapshot snapshot) => _snapshot = snapshot;

    /// <summary>Uses the cluster's provisioned purpose logins and runs the same migration entry point as the hosts.</summary>
    public static async Task<PostgreSqlTestDatabase> CreateAsync(
        PrimaryDatabaseConnectionOptions migrator,
        IReadOnlyDictionary<PrimaryDatabaseRole, (string Username, string Password)> logins,
        IdentityDatabaseTopology identityTopology,
        CancellationToken cancellationToken = default)
    {
        if (migrator is not { Provider: PrimaryDatabaseProvider.PostgreSql, Role: PrimaryDatabaseRole.Migrator })
            throw new ArgumentException("A PostgreSQL migrator connection is required.", nameof(migrator));

        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = nameof(PrimaryDatabaseProvider.PostgreSql),
            ["Database:Host"] = migrator.Host,
            ["Database:Port"] = migrator.Port?.ToString(CultureInfo.InvariantCulture),
            ["Database:Database"] = migrator.Database,
            ["Database:Schema"] = migrator.Schema,
            ["Database:TlsMode"] = migrator.TlsMode.ToString(),
            ["Database:Migrator:Username"] = migrator.Username,
            ["Database:Migrator:Password"] = migrator.Password,
            ["IdentityDatabase:Topology"] = identityTopology.ToString(),
            ["PrivacyErasure:Authority:Topology"] = nameof(PrivacyErasureAuthorityTopology.CoLocated),
        };
        foreach (var (role, login) in logins)
        {
            if (role == PrimaryDatabaseRole.Migrator)
                continue;
            values.Add($"Database:{role}:Username", login.Username);
            values.Add($"Database:{role}:Password", login.Password);
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        await ExploreDatabaseMigrator.MigrateAndSeedAsync(
            TestPersistenceComposition.HostEnvironment(),
            configuration,
            migrator,
            NullLogger.Instance,
            seedDevelopmentData: false,
            cancellationToken: cancellationToken);

        var snapshot = await PostgreSqlDatabaseSnapshot.CaptureAsync(
            PrimaryDatabaseConfiguration.BuildConnectionString(migrator).ConnectionString, cancellationToken);
        return new PostgreSqlTestDatabase(snapshot);
    }

    /// <summary>Restores seed rows and sequence state; callers must have exclusive use of the database.</summary>
    public Task RestoreAsync(CancellationToken cancellationToken = default) => _snapshot.RestoreAsync(cancellationToken);
}
