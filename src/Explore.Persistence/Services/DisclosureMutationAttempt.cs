using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;

namespace Explore.Persistence.Services;

internal sealed class DisclosureMutationAttempt(
    ExploreDbContext context, IHumanCommitScopePreparation human, ISerializableAttemptOwner owner)
    : IDisclosureMutationAttempt
{
    // A nested save can join only when both gates predate BEGIN. Destination authorization
    // also needs the original signed subject before the first transactional read.
    public Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken,
        Func<CancellationToken, Task>? prepare) =>
        context.ExecuteWithDisclosureGatesAsync(async token =>
        {
            await human.PrepareAsync(token);
            if (prepare is not null)
                await prepare(token);
            return await owner.ExecuteAsync(operation, token);
        }, cancellationToken);
}
