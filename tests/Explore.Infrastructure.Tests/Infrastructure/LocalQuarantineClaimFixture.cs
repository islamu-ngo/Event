using Event.Testing.Persistence;
using Explore.Application.Models.Storage;
using Explore.Domain;
using Explore.Persistence.Database;
using Explore.Persistence.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Explore.Infrastructure.Tests.Infrastructure;

internal sealed class LocalQuarantineClaimFixture : IAsyncDisposable
{
    private readonly TestDatabase _database;

    private LocalQuarantineClaimFixture(
        TestDatabase database,
        StorageReconciliationOwner owner,
        FileStorageQuarantineInput input)
    {
        _database = database;
        Owner = owner;
        Input = input;
    }

    internal StorageReconciliationOwner Owner { get; }
    internal FileStorageQuarantineInput Input { get; }
    internal FakeTimeProvider Time => _database.Time;

    internal static async Task<LocalQuarantineClaimFixture> CreateAsync(
        TestDatabaseTemplate template, string root, string key, long size, DateTime lastModified)
    {
        TestDatabase database = await template.CloneAsync();
        try
        {
            DateTime utcModified = lastModified.Kind == DateTimeKind.Utc
                ? lastModified
                : DateTime.SpecifyKind(lastModified, DateTimeKind.Utc);
            database.Time.SetUtcNow(new DateTimeOffset(utcModified).AddMinutes(1));
            var binding = StorageProviderBinding.Local(root);
            await using (var seed = await database.CreateGlobalContextAsync())
            {
                seed.Add(binding);
                await seed.SaveChangesAsync();
            }
            var owner = new StorageReconciliationOwner(
                database.Services.GetRequiredService<IGlobalExploreDbContextFactory>(),
                clock: database.Time);
            var work = await owner.AdmitLocalQuarantineAsync(binding.Id, key, size,
                utcModified, database.Time.GetUtcNow().UtcDateTime, "test-orphan", default)
                ?? throw new InvalidOperationException("Original quarantine admission failed.");
            var claim = (await owner.ClaimLocalQuarantineAsync(1, TimeSpan.FromMinutes(5), default))
                .Single(row => row.Id == work.Id);
            var input = new FileStorageQuarantineInput(claim.ObjectKey, claim.Id, claim.ObservedSize,
                claim.ObservedLastModifiedUtc, claim.ProviderBindingId, claim.ConcurrencyStamp,
                claim.LeaseExpiresAtUtc!.Value, claim.CanonicalPhysicalPath, claim.PhysicalPathHash);
            return new(database, owner, input);
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();
}
