using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Event.Api.IntegrationTests.Fixtures;

/// <summary>Synchronize independent reads before either request can hold the SQLite writer reservation.</summary>
internal sealed class ConcurrentReadBarrier<TEntity> : DbCommandInterceptor
{
    private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> _readers = new();
    public bool Enabled { get; set; }
    public int Arrivals => _readers.Count;

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (Enabled && !_bothArrived.Task.IsCompleted && eventData.Context is { } context
            && command.CommandText.Contains($"\"{context.Model.FindEntityType(typeof(TEntity))!.GetTableName()}\"",
                StringComparison.Ordinal) && _readers.TryAdd(context.ContextId.InstanceId, 0))
        {
            if (_readers.Count == 2)
                _bothArrived.TrySetResult();
            await _bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        }
        return result;
    }
}
