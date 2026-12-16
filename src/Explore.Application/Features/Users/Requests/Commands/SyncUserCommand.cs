using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Operations;
using Explore.Application.DTOs.User;
using Explore.Application.Responses;

namespace Explore.Application.Features.Users.Requests.Commands;

public sealed record SyncUserCommand : ICommand<BaseCommandResponse<Guid>>
{
    public required ProviderAccountKey AccountKey { get; init; }
    public required UserDto UserDto { get; init; }
    public IdentityAuthorityEvidence? AuthorityEvidence { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    internal ClaimsPrincipal? EnrollmentPrincipal { get; private init; }

    /// <summary>Capture the profile, provider evidence and request identity from the same principal.</summary>
    public static SyncUserCommand? FromPrincipal(ClaimsPrincipal principal)
    {
        var identity = principal.GetProviderIdentity();
        if (identity is null) return null;

        string? firstName = principal.GetFirstName();
        string? lastName = principal.GetLastName();
        return new SyncUserCommand
        {
            AccountKey = identity.AccountKey,
            EnrollmentPrincipal = principal,
            AuthorityEvidence = identity.AuthorityEvidence,
            UserDto = new UserDto
            {
                Id = Guid.Empty,
                Email = identity.Email,
                FirstName = string.IsNullOrWhiteSpace(firstName) ? "User" : firstName,
                LastName = string.IsNullOrWhiteSpace(lastName) ? string.Empty : lastName,
                AuthProvider = identity.Provider,
                AuthProviderId = identity.ProviderId,
                EmailVerified = identity.EmailVerified
            }
        };
    }

    // Trusted lifecycle callback only: the selected Identity store already owns the serializable
    // mirror transaction and current native credential row lock. Never populated by public JSON.
    internal LocalIdentityLifecycleSynchronization? LocalLifecycleSynchronization { get; init; }
}
