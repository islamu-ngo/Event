using System.Data;
using System.Data.Common;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Domain.Enums;
using Explore.Persistence.Database;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence;

public sealed partial class EfCoreUnitOfWork
{
    private bool _configuredAttemptStarted;
    private DbTransaction? _atprotoTransaction;
    private readonly List<Func<CancellationToken, Task>> _atprotoCommitGuards = [];

    // The PostgreSQL privacy counter is a different connection. The claim and the
    // verified AT session share this single primary attempt inside its identity gate.
    internal async Task<AtprotoSessionBootstrapResult> ExecuteConfiguredAtprotoAsync(
        Func<CancellationToken, Task<AtprotoSessionBootstrapResult>> operation, CancellationToken token)
    {
        if (_dbContext.SetupOwner is not { Provider: AuthenticationProviderKind.Atproto } owner)
            throw new UnauthorizedAccessException("Expected the selected AT enrollment owner.");
        BeginConfiguredAttempt();
        try
        {
            return await ExecuteCoreAsync(async ct =>
            {
                _atprotoTransaction = _dbContext.Database.CurrentTransaction!.GetDbTransaction();
                await owner.RequireCurrentAsync(_dbContext, ct);
                var result = await operation(ct);
                if (!result.Success || _atprotoCommitGuards.Count != 2)
                    throw new UnauthorizedAccessException("AT enrollment did not complete both claim and session.");
                _atprotoCommitGuards.Add(ct => owner.RequirePersistedSessionAsync(_dbContext, result, ct));
                return result;
            }, IsolationLevel.Serializable, token, async ct =>
            {
                foreach (var guard in _atprotoCommitGuards)
                {
                    RequireAtprotoTransaction();
                    await guard(ct);
                }
                RequireAtprotoTransaction();
            }, allowReplay: false);
        }
        finally
        {
            _atprotoTransaction = null;
            _atprotoCommitGuards.Clear();
        }
    }

    private async Task<T> ExecuteConfiguredEnrollmentAsync<T>(ConfiguredSetupOwner owner,
        Func<CancellationToken, Task<T>> operation, Func<CancellationToken, Task> beforeCommit, CancellationToken token)
    {
        if (owner.Provider == AuthenticationProviderKind.Keycloak)
        {
            BeginConfiguredAttempt();
            return await ExecuteCoreAsync(operation, IsolationLevel.Serializable, token, beforeCommit, allowReplay: false);
        }

        RequireAtprotoTransaction();
        await owner.RequireCurrentAsync(_dbContext, token);
        var result = await operation(token);
        RequireAtprotoTransaction();
        await _dbContext.SaveChangesAsync(token);
        RequireAtprotoTransaction();
        _atprotoCommitGuards.Add(beforeCommit);
        return result;
    }

    private void BeginConfiguredAttempt()
    {
        if (_configuredAttemptStarted || _dbContext.IdentityFenceOwnsTransaction
            || _dbContext.Database.CurrentTransaction is not null || ExecutionStrategy.Current?.RetriesOnFailure == true)
            throw new InvalidOperationException("Configured setup requires a fresh, single-use transaction owner.");
        _configuredAttemptStarted = true;
    }

    private void RequireAtprotoTransaction()
    {
        if (_atprotoTransaction is null
            || !ReferenceEquals(_atprotoTransaction, _dbContext.Database.CurrentTransaction?.GetDbTransaction()))
            throw new UnauthorizedAccessException("The selected AT enrollment transaction changed.");
    }

    internal void RequireTrustedSetupSettingsOwner(ExploreDbContext context)
    {
        if (!ReferenceEquals(_dbContext, context))
            throw new UnauthorizedAccessException("Setup settings must use the enrollment data owner.");
    }
}
