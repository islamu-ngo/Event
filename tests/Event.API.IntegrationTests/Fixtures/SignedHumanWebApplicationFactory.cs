using System.Security.Claims;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Api.IntegrationTests.Fixtures;

/// <summary>Exercise production human authentication on the fixture's migrated database.</summary>
internal class SignedHumanWebApplicationFactory(PostgreSqlContainerFixture? postgres = null)
    : AuthenticatedWebApplicationFactory(postgres)
{
    private const string Issuer = "https://auth.example.com";
    private readonly TestOidcAuthority _authority = new(Issuer);
    protected override bool UsesPostgreSqlContainer { get; } = postgres is not null;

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
        => client.DefaultRequestHeaders.Authorization = new("Bearer", Issue(userId, forgedAdmin));

    private string Issue(Guid userId, bool forgedAdmin)
    {
        List<Claim> claims = [new("sub", userId.ToString("D")), new("typ", "Bearer")];
        if (forgedAdmin) claims.Add(new("explore:admin:instance", "true"));
        return _authority.Issue(Services.GetRequiredService<TimeProvider>(), claims, Issuer);
    }

    internal Task AuthenticateScopeAsync(IServiceScope scope, Guid userId, Guid? tenantId = null)
    {
        var services = scope.ServiceProvider;
        services.GetRequiredService<ITenantContextAccessor>().SetTenant(tenantId ?? PlatformDefaults.DefaultTenantId);
        var request = new DefaultHttpContext { RequestServices = services };
        request.Request.Headers.Authorization = "Bearer " + Issue(userId, forgedAdmin: false);
        // Install the request in the caller's execution context before the first await.
        services.GetRequiredService<IHttpContextAccessor>().HttpContext = request;
        return AuthenticateRequestAsync(request);
    }

    private static async Task AuthenticateRequestAsync(HttpContext request)
    {
        var result = await request.AuthenticateAsync();
        if (!result.Succeeded || result.Principal is null)
            throw new InvalidOperationException("The signed fixture request could not be authenticated.");
        request.User = result.Principal;
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { _authority.Dispose(); }
    }
}
