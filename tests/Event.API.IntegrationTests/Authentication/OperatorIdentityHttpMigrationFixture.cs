using System.Net;
using System.Net.Http.Json;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Persistence.Database;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Event.Api.IntegrationTests.Authentication;

/// <summary>
/// The three migrated operator HTTP suites retain real Local tickets, persisted
/// subject bindings and administrator grants. Observation clients start anonymous.
/// Identity preparation traverses the closed PUT command and its selected owner.
/// </summary>
internal sealed class OperatorIdentityHttpMigrationFixture : IAsyncDisposable
{
    internal LocalIdentityLifecycleHttpFixture Local { get; }
    internal IServiceProvider Services => Local.Host.Services;
    internal Guid Actor => Local.Binding.LocalSubjectId;

    private OperatorIdentityHttpMigrationFixture(LocalIdentityLifecycleHttpFixture local) => Local = local;

    internal static async Task<OperatorIdentityHttpMigrationFixture> CreateAsync(bool administrator = true,
        IInterceptor? commitObserver = null)
    {
        var local = await LocalIdentityLifecycleHttpFixture.CreateAsync(configureServices: services =>
        {
            if (commitObserver is not null)
                services.AddKeyedSingleton<IInterceptor>(typeof(IGlobalExploreDbContextFactory), commitObserver);
        });
        try
        {
            var fixture = new OperatorIdentityHttpMigrationFixture(local);
            if (administrator) await fixture.GrantAdministratorAsync();
            return fixture;
        }
        catch
        {
            await local.DisposeAsync();
            throw;
        }
    }

    internal HttpClient CreateClient() => Local.Host.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    internal async Task AuthorizeAsync(HttpClient client)
    {
        client.DefaultRequestHeaders.Authorization = new("Bearer", await Local.SignInAsync());
    }

    internal async Task<Guid> GrantAdministratorAsync()
    {
        await using var seed = await Local.CreateGlobalContextAsync();
        int roleId = await seed.Roles.Where(role => role.MasterCode == "platform.admin"
            && role.RoleScopeId == (int)RoleScopeEnum.Platform).Select(role => role.Id).SingleAsync();
        var grant = new PlatformUserRole
        {
            Id = Guid.CreateVersion7(),
            UserId = Actor,
            User = null!,
            RoleId = roleId,
            Role = null!,
            GrantedAt = Local.Clock.GetUtcNow().UtcDateTime
        };
        seed.PlatformUserRoles.Add(grant);
        await seed.SaveChangesAsync();
        return grant.Id;
    }

    internal async Task<BaseCommandResponse<InstanceOperatorIdentitySavedDocumentDto>> SaveAsync(
        SaveInstanceOperatorIdentityRequestDto request)
    {
        using var client = CreateClient();
        await AuthorizeAsync(client);
        using var response = await client.PutAsJsonAsync("/api/instance-operator-identity", request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        return (await response.Content
            .ReadFromJsonAsync<BaseCommandResponse<InstanceOperatorIdentitySavedDocumentDto>>())!;
    }

    public ValueTask DisposeAsync() => Local.DisposeAsync();
}
