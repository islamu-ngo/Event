namespace Explore.API.Attributes;

/// <summary>The adopter group an operation is designed for.</summary>
public enum ApiAudience
{
    /// <summary>Independent integrators, SDKs and multi-platform clients.</summary>
    Public = 0,

    /// <summary>Instance operators and self-hosters: onboarding, administration, configuration transfer.</summary>
    Operator = 1,

    /// <summary>The project's own Web, BFF and native clients.</summary>
    FirstParty = 2
}
