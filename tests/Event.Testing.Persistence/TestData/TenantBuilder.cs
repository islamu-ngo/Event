using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Event.Testing.Persistence.TestData;

/// <summary>
/// Builds and saves a valid <see cref="Tenant"/> through the production global factory. Identities are
/// version-7 GUIDs, which discovery enrollment requires of every new tenant.
/// </summary>
public sealed class TenantBuilder
{
    private Guid? _id;
    private string? _fullName;
    private string? _slug;
    private TenantStatusEnum _status = TenantStatusEnum.Active;

    public TenantBuilder WithId(Guid id)
    {
        if (id.Version != 7)
            throw new ArgumentException("Tenant identities must be version-7 GUIDs.", nameof(id));
        _id = id;
        return this;
    }

    public TenantBuilder WithFullName(string fullName)
    {
        _fullName = fullName;
        return this;
    }

    public TenantBuilder WithSlug(string slug)
    {
        _slug = slug;
        return this;
    }

    public TenantBuilder WithStatus(TenantStatusEnum status)
    {
        _status = status;
        return this;
    }

    /// <summary>Saves the tenant in <paramref name="database"/> and returns it detached.</summary>
    public async Task<Tenant> SaveAsync(TestDatabase database, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        Guid id = _id ?? Guid.CreateVersion7();

        await using ExploreDbContext context = await database.CreateGlobalContextAsync(cancellationToken);
        // The status is a seeded lookup row; attaching it keeps the required navigation truthful.
        TenantStatus status = await context.TenantStatuses
            .SingleAsync(row => row.Id == (int)_status, cancellationToken);
        var tenant = new Tenant
        {
            Id = id,
            FullName = _fullName ?? $"Test tenant {id:N}",
            Slug = _slug ?? $"tenant-{id:N}",
            TenantStatusId = status.Id,
            TenantStatus = status,
            CreatedAt = database.Time.GetUtcNow().UtcDateTime,
        };
        context.Tenants.Add(tenant);
        await context.SaveChangesAsync(cancellationToken);
        return tenant;
    }
}
