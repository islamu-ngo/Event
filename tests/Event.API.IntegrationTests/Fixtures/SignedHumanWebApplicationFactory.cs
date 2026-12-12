using System.Security.Claims;
using Explore.Application.Authentication;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Api.IntegrationTests.Fixtures;

/// <summary>Exercise the production human credential and authority pipeline against the migrated SQLite host.</summary>
internal abstract class SignedHumanWebApplicationFactory : AuthenticatedWebApplicationFactory
{
    private const string Issuer = "https://auth.example.com";
    private readonly TestOidcAuthority _authority = new(Issuer);
    protected override bool UsesPostgreSqlContainer => false;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        AdditionalConfiguration["Testing:UseRealDatabase"] = "true";
        AdditionalConfiguration["Authentication:CredentialAuthority"] = "keycloak";
        AdditionalConfiguration["Keycloak:ClientId"] = "integration-browser-client";
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(_authority.RegisterWithProductionSchemes);
    }

    internal void BindAccounts(ExploreDbContext database, params Guid[] userIds)
    {
        var now = Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        foreach (Guid userId in userIds)
        {
            database.UserExternalLogins.Add(new UserExternalLogin
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                User = null!,
                AuthenticationProviderId = (int)AuthenticationProviderKind.Keycloak,
                AuthenticationProvider = null!,
                ProviderKey = PlatformIdentityPrincipalExtensions.CreateOidcAccountKey(Issuer, userId.ToString("D")).Value,
                ProviderDisplayName = "keycloak",
                CreatedAt = now,
                CreatedBy = userId
            });
        }
    }

    internal void Authenticate(HttpClient client, Guid userId, bool forgedAdmin = false)
    {
        List<Claim> claims = [new("sub", userId.ToString("D")), new("typ", "Bearer")];
        if (forgedAdmin) claims.Add(new("explore:admin:instance", "true"));
        client.DefaultRequestHeaders.Authorization = new("Bearer",
            _authority.Issue(Services.GetRequiredService<TimeProvider>(), claims, Issuer));
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { _authority.Dispose(); }
    }
}
