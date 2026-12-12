using System.Threading.Channels;
using Event.Testing.DataProtection;
using Explore.Domain.Constants;
using Explore.ServiceDefaults.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Event.Api.IntegrationTests.Fixtures;

public class CustomWebApplicationFactory : MigratedSqliteWebApplicationFactory
{

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        ConfigureHostDefaults(builder);
    }

    // Hosts that already own a provider use the common HTTP defaults without leasing a second database.
    protected void ConfigureHostDefaults(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        TestInstanceOperatorIdentityConfiguration.Apply(builder);

        // Force configuration to be available immediately
        builder.ConfigureAppConfiguration((context, config) =>
        {
            var inMemoryConfig = new Dictionary<string, string?>
            {
                {"Keycloak:Authority", "https://auth.example.com"},
                {"Keycloak:Realm", "ISLAMU"},
                {"Keycloak:Audience", "islamu-event-api"},
                {"Keycloak:RequireHttpsMetadata", "false"},
                {"Keycloak:MetadataAddress", "https://auth.example.com/.well-known/openid-configuration"},
                {"S3Settings:Region", "us-east-1"},
                {"S3Settings:BucketName", "test-bucket"},
                {"S3Settings:Endpoint", "https://s3.example.com"},
                {"Deployment:Mode", "SingleTenant"},
                {"Deployment:DefaultTenantId", PlatformDefaults.DefaultTenantId.ToString()},
            };
            config.AddInMemoryCollection(inMemoryConfig);
        });

        builder.ConfigureServices(services =>
        {
            // Override Redis with in-memory distributed cache for tests
            services.RemoveAll<IDistributedCache>();
            services.AddDistributedMemoryCache();
        });

        builder.ConfigureTestServices(services =>
        {
            TestHostServicePruner.RemoveNoisyHostedServices(services);
            services.RemoveAll<IExternalDataProtectionSource>();
            services.AddSingleton<IExternalDataProtectionSource>(provider =>
                new ExternalDataProtectionTestAuthority("api", provider.GetRequiredService<TimeProvider>()));
        });
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        catch (ChannelClosedException)
        {
            // The test host can surface duplicate OpenFeature shutdown on disposal under WebApplicationFactory.
        }
        catch (NullReferenceException)
        {
            // Preserve the existing legacy teardown tolerance used by other integration-test fixtures.
        }
        catch (ObjectDisposedException)
        {
            // OpenFeature can dispose shared shutdown primitives before WebApplicationFactory finishes teardown.
        }
    }
}
