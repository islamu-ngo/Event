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
    [Arguments(PrimaryDatabaseRole.ConfiguredSetup)]
    [Arguments(PrimaryDatabaseRole.EventTagMutation)]
    public async Task DedicatedWritersRequireTheirOwnCredentialsOnTheOriginalDatabase(PrimaryDatabaseRole role)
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
        var dedicatedConnection = runtime with
        {
            Role = role,
            Username = role == PrimaryDatabaseRole.ConfiguredSetup ? enrollment.ConfiguredSetupLogin : enrollment.EventTagMutationLogin,
            Password = RandomNumberGenerator.GetHexString(64)
        };
        void Bind(PrimaryDatabaseConnectionOptions selected)
        {
            if (role == PrimaryDatabaseRole.ConfiguredSetup)
                _ = new ConfiguredSetupDatabase(runtime, global, selected, enrollment);
            else
                _ = new EventTagMutationDatabase(runtime, global, selected, enrollment);
        }
        Bind(dedicatedConnection);
        Bind(dedicatedConnection with { Password = RandomNumberGenerator.GetHexString(64) });
        foreach (var invalid in new[]
        {
            dedicatedConnection with { Role = PrimaryDatabaseRole.Runtime },
            dedicatedConnection with { Username = enrollment.GlobalLogin },
            dedicatedConnection with { Password = runtime.Password },
            dedicatedConnection with { Password = global.Password },
            dedicatedConnection with { Host = "another.example.test" },
            dedicatedConnection with { Port = 5433 },
            dedicatedConnection with { Database = "another" },
            dedicatedConnection with { Schema = "another" },
            dedicatedConnection with { TlsMode = PrimaryDatabaseTlsMode.Disabled },
            dedicatedConnection with { TrustServerCertificate = true }
        })
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            {
                Bind(invalid);
                return Task.CompletedTask;
            });
            await Assert.That(failure!.Message).IsEqualTo(role == PrimaryDatabaseRole.ConfiguredSetup
                ? "configured_setup_database_mismatch" : "event_tag_database_mismatch");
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
    [Arguments(0, 7)]
    [Arguments(1, 7)]
    [Arguments(2, 7)]
    [Arguments(3, 7)]
    [Arguments(4, 7)]
    [Arguments(5, 7)]
    [Arguments(6, 7)]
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
    [Arguments(7)]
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
        ["migrator", "global", "runtime", "email_instance", "email_tenant", "tenant_retirement", "configured_setup", "event_tag_mutation"];

    private static PostgresNativeQueueEnrollment Create(string[] logins) =>
        new(logins[0], logins[1], logins[2], logins[3], logins[4], logins[5])
        {
            ConfiguredSetupLogin = logins[6],
            EventTagMutationLogin = logins[7]
        };
}
