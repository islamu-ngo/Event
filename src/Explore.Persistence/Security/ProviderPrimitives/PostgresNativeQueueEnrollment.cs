using System.Text;
using Explore.Persistence.Database;
using Explore.Persistence.Identity;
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
    public IdentityDatabaseTopology IdentityTopology { get; init; } = IdentityDatabaseTopology.Colocated;
    public string? ConfiguredSetupLogin { get; init; }
    public string? EventTagMutationLogin { get; init; }
    public string? AtprotoSignInLogin { get; init; }
    public string? AtprotoEnrollmentLogin { get; init; }

    internal IEnumerable<string> OtherServingLogins
    {
        get
        {
            yield return GlobalLogin;
            yield return EmailInstanceMutationLogin;
            yield return EmailTenantMutationLogin;
            yield return TenantRetirementLogin;
            foreach (var login in DedicatedLogins) yield return login;
        }
    }

    internal IEnumerable<string> AllLogins => OtherServingLogins.Prepend(RuntimeLogin).Prepend(MigratorLogin);

    private IEnumerable<string> DedicatedLogins =>
        new[] { ConfiguredSetupLogin, EventTagMutationLogin, AtprotoSignInLogin, AtprotoEnrollmentLogin }.OfType<string>();

    public static PostgresNativeQueueEnrollment Bind(IConfiguration configuration)
    {
        PrimaryDatabaseConfiguration.TryBindUsername(configuration, PrimaryDatabaseRole.ConfiguredSetup, out var setup);
        PrimaryDatabaseConfiguration.TryBindUsername(configuration, PrimaryDatabaseRole.EventTagMutation, out var tags);
        PrimaryDatabaseConfiguration.TryBindUsername(configuration, PrimaryDatabaseRole.AtprotoSignIn, out var signIn);
        PrimaryDatabaseConfiguration.TryBindUsername(configuration, PrimaryDatabaseRole.AtprotoEnrollment, out var atprotoEnrollment);
        var enrollment = new PostgresNativeQueueEnrollment(
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.Migrator),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.Global),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.Runtime),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.EmailPolicyInstanceMutation),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.EmailPolicyTenantMutation),
            PrimaryDatabaseConfiguration.BindUsername(configuration, PrimaryDatabaseRole.TenantRetirement))
        {
            IdentityTopology = IdentityDatabaseConfiguration.GetTopology(configuration),
            EventTagMutationLogin = tags,
            AtprotoSignInLogin = signIn,
            AtprotoEnrollmentLogin = atprotoEnrollment,
            ConfiguredSetupLogin = setup
        };
        enrollment.Validate();
        var dedicatedLogins = enrollment.DedicatedLogins.ToHashSet(StringComparer.Ordinal);
        if (dedicatedLogins.Count > 0)
        {
            foreach (var role in new[] { PrimaryDatabaseRole.InstanceKeyRead, PrimaryDatabaseRole.InstanceKeyWrite,
                PrimaryDatabaseRole.InstanceKeyIssuance, PrimaryDatabaseRole.PlatformKeyReport, PrimaryDatabaseRole.LocalIdentityWriter })
                if (PrimaryDatabaseConfiguration.TryBindUsername(configuration, role, out var other)
                    && other is not null && dedicatedLogins.Contains(other))
                    throw new InvalidOperationException("native_queue_login_enrollment_invalid");
        }
        return enrollment;
    }

    internal void RequireDedicatedDatabase(PrimaryDatabaseConnectionOptions runtime,
        PrimaryDatabaseConnectionOptions global, PrimaryDatabaseConnectionOptions selected, PrimaryDatabaseRole purpose)
    {
        Validate();
        var (login, failure) = purpose switch
        {
            PrimaryDatabaseRole.ConfiguredSetup => (ConfiguredSetupLogin, "configured_setup_database_mismatch"),
            PrimaryDatabaseRole.EventTagMutation => (EventTagMutationLogin, "event_tag_database_mismatch"),
            PrimaryDatabaseRole.AtprotoSignIn => (AtprotoSignInLogin, "atproto_sign_in_database_mismatch"),
            PrimaryDatabaseRole.AtprotoEnrollment => (AtprotoEnrollmentLogin, "atproto_enrollment_database_mismatch"),
            _ => throw new ArgumentOutOfRangeException(nameof(purpose))
        };
        if (runtime.Provider != PrimaryDatabaseProvider.PostgreSql || runtime.Role != PrimaryDatabaseRole.Runtime
            || runtime.Username != RuntimeLogin || global.Role != PrimaryDatabaseRole.Global || global.Username != GlobalLogin
            || selected.Role != purpose || string.IsNullOrWhiteSpace(selected.Password)
            || selected.Username != login || string.IsNullOrWhiteSpace(login)
            || selected.Password == runtime.Password || selected.Password == global.Password
            || (selected with { Role = runtime.Role, Username = runtime.Username, Password = runtime.Password }) != runtime)
            throw new InvalidOperationException(failure);
    }

    public void Validate()
    {
        string[] logins = AllLogins.ToArray();
        if (!Enum.IsDefined(IdentityTopology) || logins.Any(login => string.IsNullOrWhiteSpace(login) ||
                login != login.Trim() || login.Any(char.IsControl) || Encoding.UTF8.GetByteCount(login) > 63) ||
            logins.Distinct(StringComparer.Ordinal).Count() != logins.Length)
            throw new InvalidOperationException("native_queue_login_enrollment_invalid");
    }
}
