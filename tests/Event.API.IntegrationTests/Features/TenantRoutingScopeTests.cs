using Event.Testing.Persistence;
using Explore.API.Configuration;
using Explore.API.Middleware;
using Explore.Application.Constants;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Services;
using Explore.Domain.Enums;
using Explore.Infrastructure;
using Explore.Infrastructure.Services;
using Explore.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Event.Api.IntegrationTests.Features;

public sealed class TenantRoutingScopeTests
{
    [Test]
    public async Task PreliminaryLookupDisposesItsLeaseBeforeBindingTheRequestTenant()
    {
        await using var database = await PersistenceTestDatabases.CloneAsync();
        Guid tenantId = Guid.CreateVersion7();
        ExploreDbContext? preliminary = null;
        DbContextId routingLease = default;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(database.Configuration);
        services.ConfigurePersistenceServices(database.Configuration, environmentName: "Testing");
        services.AddHttpContextAccessor();
        services.AddScoped<ITenantContextAccessor, TenantContextAccessor>();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddSingleton(Substitute.For<ITenantResolverService>());
        services.AddScoped<ITenantSlugCache>(provider =>
        {
            preliminary = provider.GetRequiredService<ExploreDbContext>();
            routingLease = preliminary.ContextId;
            var cache = Substitute.For<ITenantSlugCache>();
            cache.GetTenantIdBySlugAsync("selected", Arg.Any<CancellationToken>())
                .Returns(ValueTask.FromResult<Guid?>(tenantId));
            return cache;
        });
        await using var provider = services.BuildServiceProvider();
        await using var request = provider.CreateAsyncScope();
        var tenant = request.ServiceProvider.GetRequiredService<ITenantContextAccessor>();
        var http = new DefaultHttpContext { RequestServices = request.ServiceProvider };
        http.Request.Path = "/api/events";
        http.Request.Headers[TenantHeaderNames.TenantSlug] = "selected";
        bool reached = false;
        var middleware = new ApiTenantResolutionMiddleware(async _ =>
        {
            await Assert.That(preliminary).IsNotNull();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => preliminary!.Tenants.AnyAsync());
            await Assert.That(tenant.TenantId).IsEqualTo(tenantId);
            var ordinary = request.ServiceProvider.GetRequiredService<ExploreDbContext>();
            await Assert.That(ordinary.ContextId).IsNotEqualTo(routingLease);
            await Assert.That(ordinary.TenantFilterTenantId).IsEqualTo(tenantId);
            reached = true;
        }, Options.Create(new DeploymentSettings { Mode = DeploymentMode.MultiTenant }));
        var mode = Substitute.For<IDeploymentModeProvider>();
        mode.IsSingleTenantAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        await middleware.InvokeAsync(http, tenant, Substitute.For<IProblemDetailsService>(),
            mode, Options.Create(new McpAdapterSettings()), provider.GetRequiredService<IServiceScopeFactory>());

        await Assert.That(reached).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ExemptOrResolvedRequestsDoNotConstructRoutingDependencies(bool resolved)
    {
        var services = new ServiceCollection();
        await using var provider = services.BuildServiceProvider();
        var tenant = new TenantContextAccessor(new HttpContextAccessor());
        if (resolved) tenant.SetTenant(Guid.CreateVersion7());
        var http = new DefaultHttpContext { RequestServices = provider };
        http.Request.Path = resolved ? "/api/events" : "/api/System/probe";
        bool reached = false;
        var middleware = new ApiTenantResolutionMiddleware(_ =>
        {
            reached = true;
            return Task.CompletedTask;
        }, Options.Create(new DeploymentSettings { Mode = DeploymentMode.MultiTenant }));

        await middleware.InvokeAsync(http, tenant, Substitute.For<IProblemDetailsService>(),
            Substitute.For<IDeploymentModeProvider>(), Options.Create(new McpAdapterSettings()),
            provider.GetRequiredService<IServiceScopeFactory>());

        await Assert.That(reached).IsTrue();
    }
}
