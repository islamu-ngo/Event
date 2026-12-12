using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Explore.Application.Constants;
using Explore.ServiceDefaults.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Event.Api.IntegrationTests.Fixtures;

/// <summary>One ephemeral OIDC issuer per test host. Only public metadata reaches JwtBearer.</summary>
internal sealed class TestOidcAuthority(string issuer) : IDisposable
{
    private readonly RSA _key = RSA.Create(2048);
    private readonly string _keyId = Guid.CreateVersion7().ToString("N");

    internal void RegisterWithProductionSchemes(IServiceCollection services)
    {
        Register(services);
        services.PostConfigure<AuthenticationOptions>(options =>
        {
            options.DefaultScheme = ApiAuthenticationSchemeNames.MultiAuth;
            options.DefaultAuthenticateScheme = ApiAuthenticationSchemeNames.MultiAuth;
            options.DefaultChallengeScheme = ApiAuthenticationSchemeNames.MultiAuth;
            options.DefaultForbidScheme = ApiAuthenticationSchemeNames.MultiAuth;
        });
    }

    internal void Register(IServiceCollection services) =>
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var metadata = new OpenIdConnectConfiguration { Issuer = issuer };
            metadata.SigningKeys.Add(new RsaSecurityKey(_key.ExportParameters(false)) { KeyId = _keyId });
            options.Configuration = metadata;
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
        });

    internal string Issue(TimeProvider clock, IEnumerable<Claim> claims, string? tokenIssuer)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        return new JwtSecurityTokenHandler().CreateEncodedJwt(new SecurityTokenDescriptor
        {
            Issuer = tokenIssuer,
            Audience = AuthenticationDeploymentOptions.DefaultKeycloakAudience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(10),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(_key) { KeyId = _keyId },
                SecurityAlgorithms.RsaSha256)
        });
    }

    public void Dispose() => _key.Dispose();
}
