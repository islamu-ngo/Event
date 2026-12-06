namespace Explore.API.Attributes;

/// <summary>The accountable owners an <see cref="ApiSupportAttribute"/> may name.</summary>
public static class ApiContractOwners
{
    /// <summary>Event, organizer, registration and directory contracts.</summary>
    public const string PlatformApi = "platform-api";

    /// <summary>Authentication, privacy, moderation and access-recovery contracts.</summary>
    public const string PlatformSecurity = "platform-security";

    /// <summary>First-party Web and BFF helper contracts.</summary>
    public const string PlatformWeb = "platform-web";

    /// <summary>Instance operation, self-hosting and configuration-portability contracts.</summary>
    public const string PlatformOperations = "platform-operations";

    /// <summary>Every owner an attribute may name.</summary>
    public static IReadOnlySet<string> All { get; } =
        new HashSet<string>(StringComparer.Ordinal) { PlatformApi, PlatformSecurity, PlatformWeb, PlatformOperations };
}
