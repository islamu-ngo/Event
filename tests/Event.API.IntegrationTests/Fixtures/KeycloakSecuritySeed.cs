using System.IdentityModel.Tokens.Jwt;
using Event.Api.IntegrationTests.Builders;
using Event.Testing.Persistence;
using Explore.Application.Authentication;
using Explore.Domain;
using Explore.Domain.Enums;

namespace Event.Api.IntegrationTests.Fixtures;

internal static class KeycloakSecuritySeed
{
    internal static async Task ApplyAsync(TestDatabase clone, KeycloakTokenClient keycloakTokens, Guid tenantId)
    {
        var now = clone.Time.GetUtcNow().UtcDateTime;
        await using var database = await clone.CreateGlobalContextAsync();
        database.Tenants.Add(new TenantBuilder().WithId(tenantId)
            .WithSlug($"security-{tenantId:N}").Build());
        Guid tenantAdministratorId = Guid.Empty;
        foreach (var (token, role) in new (string, RoleEnum?)[]
        {
            (await keycloakTokens.GetAdminTokenAsync(), RoleEnum.Admin),
            (await keycloakTokens.GetUserTokenAsync(), null),
            (await keycloakTokens.GetTenantAdminTokenAsync(), RoleEnum.TenantAdmin)
        })
        {
            var principal = new JwtSecurityTokenHandler().ReadJwtToken(token);
            Guid userId = Guid.CreateVersion7();
            database.Users.Add(new UserBuilder().WithId(userId).Build());
            database.UserExternalLogins.Add(new UserExternalLogin
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                User = null!,
                AuthenticationProviderId = (int)AuthenticationProviderKind.Keycloak,
                AuthenticationProvider = null!,
                ProviderKey = PlatformIdentityPrincipalExtensions
                    .CreateOidcAccountKey(principal.Issuer, principal.Subject).Value,
                ProviderDisplayName = "keycloak",
                CreatedAt = now,
                CreatedBy = userId
            });
            if (role == RoleEnum.Admin)
                database.PlatformUserRoles.Add(new PlatformUserRole
                {
                    Id = Guid.CreateVersion7(),
                    UserId = userId,
                    User = null!,
                    RoleId = (int)RoleEnum.Admin,
                    Role = null!,
                    GrantedAt = now,
                    GrantedBy = userId
                });
            else if (role == RoleEnum.TenantAdmin)
                tenantAdministratorId = userId;
        }
        await database.SaveChangesAsync();

        await using var tenantDatabase = await clone.CreateTenantContextAsync(tenantId);
        Guid membershipId = Guid.CreateVersion7();
        tenantDatabase.TenantUsers.Add(new TenantUser
        {
            Id = membershipId,
            TenantId = tenantId,
            Tenant = null!,
            UserId = tenantAdministratorId,
            User = null!,
            StatusId = (int)TenantUserStatusEnum.Active,
            JoinedAt = now,
            CreatedAt = now
        });
        tenantDatabase.TenantUserRoleGrants.Add(new TenantUserRoleGrant
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Tenant = null!,
            TenantUserId = membershipId,
            TenantUser = null!,
            RoleId = (int)RoleEnum.TenantAdmin,
            Role = null!,
            RoleScopeId = (int)RoleScopeEnum.Tenant,
            GrantedAt = now,
            CreatedAt = now
        });
        await tenantDatabase.SaveChangesAsync();
    }
}
