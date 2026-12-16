using System.Data;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Database.ProviderPrimitives;

internal sealed class PublicEventProjectionReader(ExploreDbContext context, PublicEventDiscoveryReadBinding binding)
{
    internal async Task<TResult> ReadAsync<TResult>(Func<Task<TResult>> query, CancellationToken cancellationToken)
    {
        binding.RequireOriginalOwner(context);
        if (System.Transactions.Transaction.Current is not null)
            throw new UnauthorizedAccessException("public_detail_original_postgresql_owner_required");
        if (context.Database.CurrentTransaction is null)
        {
            return await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                binding.RequireOriginalOwner(context);
                await using var owned = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var result = await ReadAsync(query, cancellationToken);
                await owned.CommitAsync(cancellationToken);
                return result;
            });
        }

        binding.RequireSerializableOwner(context);
        var transaction = context.Database.CurrentTransaction.GetDbTransaction();
        await PostgresPublicEventDetailContract.RequireReadyAsync(context, binding.Enrollment, cancellationToken);
        var rows = await query();
        binding.RequireSerializableOwner(context);
        if (!ReferenceEquals(transaction, context.Database.CurrentTransaction!.GetDbTransaction()))
            throw new UnauthorizedAccessException("public_detail_transaction_substitution");
        return rows;
    }
}
