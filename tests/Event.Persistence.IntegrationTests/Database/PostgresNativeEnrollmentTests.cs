using System.Security.Cryptography;
using Explore.Persistence.Database;
using Explore.Persistence.Security;
using Microsoft.Extensions.Configuration;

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
    [Arguments(PrimaryDatabaseRole.AtprotoSignIn)]
    [Arguments(PrimaryDatabaseRole.AtprotoEnrollment)]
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
            Username = role switch
            {
                PrimaryDatabaseRole.ConfiguredSetup => enrollment.ConfiguredSetupLogin,
                PrimaryDatabaseRole.AtprotoSignIn => enrollment.AtprotoSignInLogin,
                PrimaryDatabaseRole.AtprotoEnrollment => enrollment.AtprotoEnrollmentLogin,
                _ => enrollment.EventTagMutationLogin
            },
            Password = RandomNumberGenerator.GetHexString(64)
        };
        void Bind(PrimaryDatabaseConnectionOptions selected)
        {
            if (role == PrimaryDatabaseRole.ConfiguredSetup)
                _ = new ConfiguredSetupDatabase(runtime, global, selected, enrollment);
            else if (role == PrimaryDatabaseRole.AtprotoSignIn)
                _ = new LinkedAtprotoDatabase(runtime, global, selected, enrollment);
            else if (role == PrimaryDatabaseRole.AtprotoEnrollment)
                _ = new AtprotoEnrollmentDatabase(runtime, global, selected, enrollment);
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
            await Assert.That(failure!.Message).IsEqualTo(role switch
            {
                PrimaryDatabaseRole.ConfiguredSetup => "configured_setup_database_mismatch",
                PrimaryDatabaseRole.AtprotoSignIn => "atproto_sign_in_database_mismatch",
                PrimaryDatabaseRole.AtprotoEnrollment => "atproto_enrollment_database_mismatch",
                _ => "event_tag_database_mismatch"
            });
        }
    }

    [Test]
    [Arguments(PrimaryDatabaseRole.InstanceKeyRead)]
    [Arguments(PrimaryDatabaseRole.InstanceKeyWrite)]
    [Arguments(PrimaryDatabaseRole.InstanceKeyIssuance)]
    [Arguments(PrimaryDatabaseRole.PlatformKeyReport)]
    [Arguments(PrimaryDatabaseRole.LocalIdentityWriter)]
    public async Task EnrollmentAloneCannotReuseAnotherServingLogin(PrimaryDatabaseRole otherRole)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Database:Migrator:Username"] = "migrator",
            ["Database:Global:Username"] = "global",
            ["Database:Runtime:Username"] = "runtime",
            ["Database:EmailPolicyInstanceMutation:Username"] = "email_instance",
            ["Database:EmailPolicyTenantMutation:Username"] = "email_tenant",
            ["Database:TenantRetirement:Username"] = "tenant_retirement",
            ["Database:AtprotoEnrollment:Username"] = "enroll_person"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        await Assert.That(PostgresNativeQueueEnrollment.Bind(configuration).AtprotoEnrollmentLogin).IsEqualTo("enroll_person");
        configuration[$"Database:{otherRole}:Username"] = "enroll_person";
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
        {
            PostgresNativeQueueEnrollment.Bind(configuration);
            return Task.CompletedTask;
        });
        await Assert.That(failure!.Message).IsEqualTo("native_queue_login_enrollment_invalid");
    }

    [Test]
    [MethodDataSource(nameof(LoginPairs))]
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
    [Arguments(8)]
    [Arguments(9)]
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

    public static IEnumerable<(int First, int Second)> LoginPairs()
    {
        int count = Logins().Length;
        for (int first = 0; first < count; first++)
            for (int second = first + 1; second < count; second++)
                yield return (first, second);
    }

    private static string[] Logins() =>
        ["migrator", "global", "runtime", "email_instance", "email_tenant", "tenant_retirement", "configured_setup",
            "event_tag_mutation", "atproto_sign_in", "atproto_enrollment"];

    private static PostgresNativeQueueEnrollment Create(string[] logins) =>
        new(logins[0], logins[1], logins[2], logins[3], logins[4], logins[5])
        {
            ConfiguredSetupLogin = logins[6],
            EventTagMutationLogin = logins[7],
            AtprotoSignInLogin = logins[8],
            AtprotoEnrollmentLogin = logins[9]
        };
}
