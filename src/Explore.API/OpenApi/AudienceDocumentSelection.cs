using Explore.API.Attributes;
using Microsoft.AspNetCore.Mvc.ApiExplorer;

namespace Explore.API.OpenApi;

/// <summary>
/// Names the audience-scoped OpenAPI documents and decides which operations each one publishes, strictly from the
/// operation's effective <see cref="ApiSupportAttribute"/>.
/// </summary>
/// <remarks>
/// The full first-party document describes every operation. The scoped documents publish only supported
/// (<c>core</c>/<c>optional</c>) operations for their audience, so <c>private</c> and <c>preview</c> operations can
/// never leak into an external SDK. An operation without a support declaration fails closed: it is excluded from
/// every scoped document.
/// </remarks>
public static class AudienceDocumentSelection
{
    /// <summary>The complete first-party contract consumed by the Web client.</summary>
    public const string FirstPartyDocument = "islamu-event";

    /// <summary>The supported contract for independent integrators and SDKs.</summary>
    public const string PublicDocument = "public-v0.1";

    /// <summary>The supported contract for instance operators and self-hosters.</summary>
    public const string OperatorDocument = "operator-v0.1";

    /// <summary>Every document the API publishes, in presentation order.</summary>
    public static IReadOnlyList<string> Documents { get; } = [PublicDocument, OperatorDocument, FirstPartyDocument];

    /// <summary>Returns the effective support declaration; an action-level attribute overrides the controller's.</summary>
    public static ApiSupportAttribute? ResolveSupport(IEnumerable<object> endpointMetadata) =>
        endpointMetadata.OfType<ApiSupportAttribute>().LastOrDefault();

    /// <summary>Decides whether <paramref name="description"/> belongs in <paramref name="documentName"/>.</summary>
    public static bool ShouldInclude(string documentName, ApiDescription description)
    {
        ArgumentNullException.ThrowIfNull(description);
        return Includes(documentName, ResolveSupport(description.ActionDescriptor.EndpointMetadata));
    }

    /// <summary>Applies the document rule to an already resolved support declaration.</summary>
    public static bool Includes(string documentName, ApiSupportAttribute? support) => documentName switch
    {
        FirstPartyDocument => true,
        PublicDocument => IsSupportedFor(support, ApiAudience.Public),
        OperatorDocument => IsSupportedFor(support, ApiAudience.Operator),
        _ => false
    };

    /// <summary>The stable wire value of a support level.</summary>
    public static string ToWireValue(ApiSupportLevel support) => support switch
    {
        ApiSupportLevel.Core => "core",
        ApiSupportLevel.Optional => "optional",
        ApiSupportLevel.Preview => "preview",
        ApiSupportLevel.Private => "private",
        _ => throw new ArgumentOutOfRangeException(nameof(support), support, null)
    };

    /// <summary>The stable wire value of an audience.</summary>
    public static string ToWireValue(ApiAudience audience) => audience switch
    {
        ApiAudience.Public => "public",
        ApiAudience.Operator => "operator",
        ApiAudience.FirstParty => "first-party",
        _ => throw new ArgumentOutOfRangeException(nameof(audience), audience, null)
    };

    private static bool IsSupportedFor(ApiSupportAttribute? support, ApiAudience audience) =>
        support is { Support: ApiSupportLevel.Core or ApiSupportLevel.Optional }
        && support.Audience == audience;
}
