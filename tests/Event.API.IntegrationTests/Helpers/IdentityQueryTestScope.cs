using Event.Testing.Persistence;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.Users.Handlers.Queries;
using Explore.Application.Features.Users.Requests.Queries;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Core.Interfaces;

namespace Event.Api.IntegrationTests.Helpers;

/// <summary>Runs the protected identity query against the clone's production repository.</summary>
public sealed class IdentityQueryTestScope : IAsyncInitializer, IAsyncDisposable
{
    private TestDatabase? _database;
    private AsyncServiceScope _scope;

    internal IQueryHandler<ResolveCurrentUserIdByIdentityRequest, Guid?> Query { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _database = await PersistenceTestDatabases.CloneAsync();
        _scope = _database.Services.CreateAsyncScope();
        Query = new ResolveCurrentUserIdByIdentityRequestHandler(
            _scope.ServiceProvider.GetRequiredService<IExternalLoginAuthenticationRepository>());
    }

    public async ValueTask DisposeAsync()
    {
        if (_database is null) return;
        try { await _scope.DisposeAsync(); }
        finally { await _database.DisposeAsync(); }
    }
}
