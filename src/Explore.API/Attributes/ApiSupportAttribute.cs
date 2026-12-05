namespace Explore.API.Attributes;

/// <summary>
/// Declares the support promise and intended audience of a controller or a specific action. Applied at controller
/// level it is the default for every action; an action-level attribute overrides it.
/// </summary>
/// <remarks>
/// This attribute is the single source of truth for the API support catalogue. It is consumed by
/// <c>EndpointClassificationTransformer</c> (emits <c>x-api-support</c>, <c>x-api-audience</c>, <c>x-api-owner</c> and
/// <c>x-api-since</c>), by the audience-scoped OpenAPI document selection, and by architecture tests that forbid
/// unclassified actions. The support promise is independent of who may call an endpoint: authorization stays with
/// policies and HAL affordances.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
public sealed class ApiSupportAttribute : Attribute
{
    /// <summary>The first contract line every operation was introduced on before the first supported tag.</summary>
    public const string InitialContractLine = "0.1";

    /// <summary>Creates a support declaration.</summary>
    /// <param name="support">The promise made to adopters about the operation's stability.</param>
    /// <param name="audience">The adopter group the operation is designed for.</param>
    /// <param name="owner">The accountable owner, one of <see cref="ApiContractOwners"/>.</param>
    public ApiSupportAttribute(ApiSupportLevel support, ApiAudience audience, string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        Support = support;
        Audience = audience;
        Owner = owner;
    }

    /// <summary>The promise made to adopters about the operation's stability.</summary>
    public ApiSupportLevel Support { get; }

    /// <summary>The adopter group the operation is designed for.</summary>
    public ApiAudience Audience { get; }

    /// <summary>The accountable owner of the operation's contract.</summary>
    public string Owner { get; }

    /// <summary>The contract line that introduced the operation.</summary>
    public string Since { get; init; } = InitialContractLine;
}
