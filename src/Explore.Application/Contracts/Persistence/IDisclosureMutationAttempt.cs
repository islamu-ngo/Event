namespace Explore.Application.Contracts.Persistence;

/// <summary>Holds discovery custody across one serializable disclosure change and its settlement.</summary>
public interface IDisclosureMutationAttempt
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken,
        Func<CancellationToken, Task>? prepare = null);
}
