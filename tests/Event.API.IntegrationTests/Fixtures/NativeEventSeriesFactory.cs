using Cerbos.Sdk;
using Event.Api.IntegrationTests.Authentication;
using Explore.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Event.Api.IntegrationTests.Fixtures;

public sealed class NativeEventSeriesFactory : AuthenticatedWebApplicationFactory
{
    protected override bool UsesPostgreSqlContainer => false;
    public IInterceptor? DatabaseInterceptor { get; init; }
    public ICerbosClient? InstanceCerbosClient { get; init; }
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    internal LocalizationNativeJwtAuthority? JwtAuthority { get; init; }

    public NativeEventSeriesFactory()
    {
        AdditionalConfiguration["Authorization:Provider"] = "local";
        AdditionalConfiguration["Testing:DisableDeploymentModeCache"] = "true";
        AdditionalConfiguration["Keycloak:Authority"] = "";
        AdditionalConfiguration["Keycloak:AuthorizationUrl"] = "";
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (JwtAuthority is { } jwt)
        {
            AdditionalConfiguration["Authentication:CredentialAuthority"] = "keycloak";
            AdditionalConfiguration["Keycloak:Authority"] = jwt.Issuer;
            AdditionalConfiguration["Keycloak:MetadataAddress"] = $"{jwt.Issuer}/.well-known/openid-configuration";
        }
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            JwtAuthority?.ConfigureServices(services);
            if (InstanceCerbosClient is not null)
            {
                services.RemoveAll<ICerbosClient>();
                services.AddSingleton(InstanceCerbosClient);
            }
            if (DatabaseInterceptor is { } interceptor)
                services.ConfigureDbContext<ExploreDbContext>(options => options.AddInterceptors(interceptor), ServiceLifetime.Singleton);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton(Clock);
        });
    }
}
