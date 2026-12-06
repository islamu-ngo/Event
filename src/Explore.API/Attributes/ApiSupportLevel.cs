namespace Explore.API.Attributes;

/// <summary>The support promise an operation makes to adopters.</summary>
public enum ApiSupportLevel
{
    /// <summary>A supported building block of the core adopter workflows; breaking changes follow the retirement policy.</summary>
    Core = 0,

    /// <summary>A supported capability outside the core workflows; same stability promise as core.</summary>
    Optional = 1,

    /// <summary>Published for evaluation; may change without the retirement policy and never appears in scoped documents.</summary>
    Preview = 2,

    /// <summary>Serves first-party clients only; no external support promise and never published outside the full document.</summary>
    Private = 3
}
