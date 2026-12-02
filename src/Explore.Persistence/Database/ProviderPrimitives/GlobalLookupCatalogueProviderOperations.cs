using System.Data;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Database.ProviderPrimitives;

/// <summary>Materializes fixed global catalogue rows through ordinary EF scalar mappings and filters.</summary>
internal static class GlobalLookupCatalogueProviderOperations
{
    internal sealed class AuthorizedReadScope(ExploreDbContext context, Action requireOwner)
    {
        internal async Task<List<T>> ReadAsync<T>(CancellationToken cancellationToken) where T : class
        {
            PostgresLookupCatalogueReadPermissions.ValidateModel(context, typeof(T));
            requireOwner();
            var items = await context.Set<T>().AsNoTracking().ToListAsync(cancellationToken);
            requireOwner();
            return items;
        }
    }

    internal static Task<List<T>> ReadAsync<T>(ExploreDbContext context,
        PostgresNativeQueueEnrollment? enrollment, CancellationToken cancellationToken) where T : class
    {
        RequireInitialOwner(context);
        PostgresLookupCatalogueReadPermissions.ValidateModel(context, typeof(T));
        return ReadBatchAsync(context, enrollment, (scope, token) => scope.ReadAsync<T>(token), cancellationToken);
    }

    internal static async Task<TResult> ReadBatchAsync<TResult>(ExploreDbContext context,
        PostgresNativeQueueEnrollment? enrollment,
        Func<AuthorizedReadScope, CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken)
    {
        RequireInitialOwner(context);
        var connection = context.Database.GetDbConnection();
        if (context.Database.CurrentTransaction is null)
        {
            return await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                if (!ReferenceEquals(connection, context.Database.GetDbConnection()))
                    throw new UnauthorizedAccessException("global_lookup_connection_substitution");
                await using var owned = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var result = await ReadBatchAsync(context, enrollment, read, cancellationToken);
                await owned.CommitAsync(cancellationToken);
                return result;
            });
        }

        var transaction = context.Database.CurrentTransaction.GetDbTransaction();
        RequireOwner();
        await PostgresLookupCatalogueReadPermissions.RequireReadyAsync(context, enrollment, cancellationToken);
        RequireOwner();
        var resultValue = await read(new AuthorizedReadScope(context, RequireOwner), cancellationToken);
        RequireOwner();
        return resultValue;

        void RequireOwner()
        {
            context.ValidateTenantLease();
            if (context.TenantFilterTenantId is not null || context.IsTenantFilterBypassed
                || !ReferenceEquals(connection, context.Database.GetDbConnection())
                || connection.State != ConnectionState.Open
                || !ReferenceEquals(transaction, context.Database.CurrentTransaction?.GetDbTransaction())
                || !ReferenceEquals(connection, transaction.Connection)
                || transaction.IsolationLevel != IsolationLevel.Serializable)
                throw new UnauthorizedAccessException("global_lookup_connection_or_transaction_substitution");
        }
    }

    private static void RequireInitialOwner(ExploreDbContext context)
    {
        if (System.Transactions.Transaction.Current is not null
            || context.BindTenantLease() is not null || context.IsTenantFilterBypassed)
            throw new UnauthorizedAccessException("global_lookup_original_global_owner_required");
    }
}
