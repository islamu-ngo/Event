using System.Text;
using Explore.Persistence.Database;
using Microsoft.Extensions.Configuration;

namespace Explore.Persistence.Security;

/// <summary>
/// Deployment-declared login identities for one PostgreSQL cluster's native queue contracts.
/// Membership options and privileges belong to each source-defined contract, never live ACL discovery.
/// </summary>
public sealed record PostgresNativeQueueEnrollment(
    string MigratorLogin,
    string GlobalLogin,
    string RuntimeLogin,
    string EmailInstanceMutationLogin,
    string EmailTenantMutationLogin,
    string TenantRetirementLogin)
{
    public string? ConfiguredSetupLogin { get; init; }
    public string? EventTagMutationLogin { get; init; }

    internal IEnumerable<string> OtherServingLogins
    {
        get
        {
            yield return GlobalLogin;
            yield return EmailInstanceMutationLogin;
            yield return EmailTenantMutationLogin;
            yield return TenantRetirementLogin;
            if (ConfiguredSetupLogin is { } setup) yield return setup;
            if (EventTagMutationLogin is { } tags) yield return tags;
        }
    }

    internal IEnumerable<string> AllLogins => OtherServingLogins.Prepend(RuntimeLogin).Prepend(MigratorLogin);

    public static PostgresNativeQueueEnrollment Bind(IConfiguration configuration)
    {
        PrimaryDatabaseConfiguration.TryBindUsername(configuration, PrimaryDatabaseRole.ConfiguredSetup, out var setup);
        PrimaryDatabaseConfiguration.TryBindUsername(configuration, PrimaryDatabaseRole.EventTagMutation, out var tags);
        var enrollment = new PostgresNativeQueueEnrollment(
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.Migrator),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.Global),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.Runtime),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.EmailPolicyInstanceMutation),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.EmailPolicyTenantMutation),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.TenantRetirement))
        {
            EventTagMutationLogin = tags,
            ConfiguredSetupLogin = setup
        };
        enrollment.Validate();
        if (setup is not null || tags is not null)
        {
            foreach (var role in new[] { PrimaryDatabaseRole.InstanceKeyRead, PrimaryDatabaseRole.InstanceKeyWrite,
                PrimaryDatabaseRole.InstanceKeyIssuance, PrimaryDatabaseRole.PlatformKeyReport, PrimaryDatabaseRole.LocalIdentityWriter })
                if (PrimaryDatabaseConfiguration.TryBindUsername(configuration, role, out var other)
                    && (setup == other || tags == other))
                    throw new InvalidOperationException("native_queue_login_enrollment_invalid");
        }
        return enrollment;
    }

    public void Validate()
    {
        string[] logins = AllLogins.ToArray();
        if (logins.Any(login => string.IsNullOrWhiteSpace(login) ||
                login != login.Trim() || login.Any(char.IsControl) || Encoding.UTF8.GetByteCount(login) > 63) ||
            logins.Distinct(StringComparer.Ordinal).Count() != logins.Length)
            throw new InvalidOperationException("native_queue_login_enrollment_invalid");
    }
}
