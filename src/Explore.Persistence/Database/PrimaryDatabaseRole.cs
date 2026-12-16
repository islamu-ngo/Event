namespace Explore.Persistence.Database;

public enum PrimaryDatabaseRole
{
    Runtime = 1,
    Migrator = 2,
    Global = 3,
    InstanceKeyRead = 4,
    InstanceKeyWrite = 5,
    InstanceKeyIssuance = 6,
    PlatformKeyReport = 7,
    EmailPolicyInstanceMutation = 8,
    EmailPolicyTenantMutation = 9,
    LocalIdentityWriter = 10,
    TenantRetirement = 11,
    ConfiguredSetup = 12,
    EventTagMutation = 13,
    AtprotoSignIn = 14,
    AtprotoEnrollment = 15,
}
