using System.Security.Cryptography;
using Explore.Persistence.Database;
using Explore.Persistence.Security;

namespace Event.Persistence.IntegrationTests.Database;

public sealed class PostgresNativeEnrollmentTests
{
    [Test]
    public void DistinctEnrolledIdentitiesRemainValid()
    {
        new PostgresNativeQueueEnrollment("migrator", "global", "runtime", "email_instance", "email_tenant",
            "tenant_retirement")
        { ConfiguredSetupLogin = "configured_setup" }.Validate();
    }

    [Test]
    public async Task ConfiguredSetupRequiresItsOwnCredentialsOnTheOriginalDatabase()
    {
        var enrollment = Create(Logins());
        var runtime = new PrimaryDatabaseConnectionOptions
        {
            Provider = PrimaryDatabaseProvider.PostgreSql,
            Role = PrimaryDatabaseRole.Runtime,
            Host = "database.example.test",
            Port = 5432,
            Database = "events",
            TlsMode = PrimaryDatabaseTlsMode.Required,
            Username = enrollment.RuntimeLogin,
            Password = RandomNumberGenerator.GetHexString(64)
        };
        var global = runtime with
        {
            Role = PrimaryDatabaseRole.Global,
            Username = enrollment.GlobalLogin,
            Password = RandomNumberGenerator.GetHexString(64)
        };
        var setup = runtime with
        {
            Role = PrimaryDatabaseRole.ConfiguredSetup,
            Username = enrollment.ConfiguredSetupLogin,
            Password = RandomNumberGenerator.GetHexString(64)
        };
        _ = new ConfiguredSetupDatabase(runtime, global, setup, enrollment);
        foreach (var invalid in new[]
        {
            setup with { Role = PrimaryDatabaseRole.Runtime },
            setup with { Username = enrollment.GlobalLogin },
            setup with { Password = runtime.Password },
            setup with { Password = global.Password },
            setup with { Host = "another.example.test" },
            setup with { Port = 5433 },
            setup with { Database = "another" },
            setup with { Schema = "another" },
            setup with { TlsMode = PrimaryDatabaseTlsMode.Disabled },
            setup with { TrustServerCertificate = true }
        })
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            {
                _ = new ConfiguredSetupDatabase(runtime, global, invalid, enrollment);
                return Task.CompletedTask;
            });
            await Assert.That(failure!.Message).IsEqualTo("configured_setup_database_mismatch");
        }
    }

    [Test]
    [Arguments(0, 1)]
    [Arguments(0, 2)]
    [Arguments(0, 3)]
    [Arguments(0, 4)]
    [Arguments(1, 2)]
    [Arguments(1, 3)]
    [Arguments(1, 4)]
    [Arguments(2, 3)]
    [Arguments(2, 4)]
    [Arguments(3, 4)]
    [Arguments(0, 5)]
    [Arguments(1, 5)]
    [Arguments(2, 5)]
    [Arguments(3, 5)]
    [Arguments(4, 5)]
    [Arguments(0, 6)]
    [Arguments(1, 6)]
    [Arguments(2, 6)]
    [Arguments(3, 6)]
    [Arguments(4, 6)]
    [Arguments(5, 6)]
    public async Task NoTwoEnrolledAuthoritiesCanShareAnIdentity(int first, int second)
    {
        string[] logins = Logins();
        logins[second] = logins[first];
        await RejectAsync(logins);
    }

    [Test]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    [Arguments(6)]
    public async Task DedicatedAuthoritiesUseTheSamePostgresIdentifierBoundary(int index)
    {
        foreach (string invalid in new[] { "", " login", "login ", "login\n", new string('a', 64), new string('\u00e9', 32) })
        {
            string[] logins = Logins();
            logins[index] = invalid;
            await RejectAsync(logins);
        }
        string[] valid = Logins();
        valid[index] = new string('a', 63);
        Create(valid).Validate();
        valid[index] = new string('\u00e9', 31) + "a";
        Create(valid).Validate();
    }

    private static async Task RejectAsync(string[] logins)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
        {
            Create(logins).Validate();
            return Task.CompletedTask;
        });
        await Assert.That(error!.Message).IsEqualTo("native_queue_login_enrollment_invalid");
    }

    private static string[] Logins() =>
        ["migrator", "global", "runtime", "email_instance", "email_tenant", "tenant_retirement", "configured_setup"];

    private static PostgresNativeQueueEnrollment Create(string[] logins) =>
        new(logins[0], logins[1], logins[2], logins[3], logins[4], logins[5]) { ConfiguredSetupLogin = logins[6] };
}
