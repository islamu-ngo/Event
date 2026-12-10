using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Domain;
using Explore.Domain.Learning;
using Explore.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Explore.Infrastructure.Tests.Persistence;

/// <summary>
/// The contract every persistence-backed test relies on: databases come from the production migrator,
/// contexts from the production factories, and each test owns an isolated clone with a controllable clock.
/// </summary>
[ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
public sealed class TestDatabaseContractTests(TestDatabaseTemplate template)
{
    [Test]
    public async Task TenantContext_IsLeasedToExactlyItsTenant()
    {
        await using TestDatabase database = await template.CloneAsync();
        Tenant tenant = await new TenantBuilder().SaveAsync(database);

        await using ExploreDbContext tenantContext = await database.CreateTenantContextAsync(tenant.Id);
        await using ExploreDbContext globalContext = await database.CreateGlobalContextAsync();

        // HumanSecuritySourceGate and every other custody check start from this precondition (cause A).
        tenantContext.RequireBoundTenantLease();
        globalContext.RequireBoundTenantLease();
        await Assert.That(tenantContext.TenantFilterTenantId).IsEqualTo(tenant.Id);
        await Assert.That(globalContext.TenantFilterTenantId).IsNull();
    }

    [Test]
    public async Task TenantQueryFilter_HidesAnotherTenantsRows()
    {
        await using TestDatabase database = await template.CloneAsync();
        Tenant owner = await new TenantBuilder().SaveAsync(database);
        Tenant other = await new TenantBuilder().SaveAsync(database);
        Guid spaceId = Guid.CreateVersion7();

        await using (ExploreDbContext ownerContext = await database.CreateTenantContextAsync(owner.Id))
        {
            ownerContext.Add(TenantLearningSpace.Create(spaceId, owner.Id, database.Time.GetUtcNow().UtcDateTime));
            await ownerContext.SaveChangesAsync();
        }

        await using ExploreDbContext ownerReader = await database.CreateTenantContextAsync(owner.Id);
        await using ExploreDbContext otherReader = await database.CreateTenantContextAsync(other.Id);
        await Assert.That(await ownerReader.Set<TenantLearningSpace>().AnyAsync(row => row.Id == spaceId)).IsTrue();
        await Assert.That(await otherReader.Set<TenantLearningSpace>().AnyAsync(row => row.Id == spaceId)).IsFalse();
    }

    [Test]
    public async Task Clones_DoNotShareWrites()
    {
        await using TestDatabase writer = await template.CloneAsync();
        await using TestDatabase bystander = await template.CloneAsync();

        Tenant tenant = await new TenantBuilder().SaveAsync(writer);

        await using ExploreDbContext writerReader = await writer.CreateGlobalContextAsync();
        await using ExploreDbContext bystanderReader = await bystander.CreateGlobalContextAsync();
        await Assert.That(await writerReader.Tenants.AnyAsync(row => row.Id == tenant.Id)).IsTrue();
        await Assert.That(await bystanderReader.Tenants.AnyAsync(row => row.Id == tenant.Id)).IsFalse();
    }

    [Test]
    public async Task Template_IsProvisionedByTheProductionMigrator()
    {
        await using TestDatabase database = await template.CloneAsync();
        await using ExploreDbContext context = await database.CreateGlobalContextAsync();

        // EnsureCreated leaves no migration history and seeds nothing; the production migrator does both.
        await Assert.That(await context.Database.GetPendingMigrationsAsync()).IsEmpty();
        await Assert.That(await context.Database.GetAppliedMigrationsAsync()).IsNotEmpty();
        await Assert.That(await context.LocationKinds.AnyAsync()).IsTrue();
    }

    [Test]
    public async Task ProductionServices_ReadTheTestsFakeClock()
    {
        await using TestDatabase database = await template.CloneAsync();
        DateTimeOffset start = database.Time.GetUtcNow();

        database.Time.Advance(TimeSpan.FromHours(3));

        TimeProvider resolved = database.Services.GetRequiredService<TimeProvider>();
        await Assert.That(resolved).IsSameReferenceAs(database.Time);
        await Assert.That(resolved.GetUtcNow()).IsEqualTo(start + TimeSpan.FromHours(3));
    }

    [Test]
    public async Task TenantBuilder_SavesATenantWithAVersion7Identity()
    {
        await using TestDatabase database = await template.CloneAsync();

        Tenant tenant = await new TenantBuilder().SaveAsync(database);

        await using ExploreDbContext reader = await database.CreateGlobalContextAsync();
        Tenant? stored = await reader.Tenants.AsNoTracking().SingleOrDefaultAsync(row => row.Id == tenant.Id);
        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Id.Version).IsEqualTo(7);
        await Assert.That(stored.Slug).IsEqualTo(tenant.Slug);
    }

    [Test]
    public async Task UserBuilder_SavesAUserWithAVersion7Identity()
    {
        await using TestDatabase database = await template.CloneAsync();

        User user = await new UserBuilder().SaveAsync(database);

        await using ExploreDbContext reader = await database.CreateGlobalContextAsync();
        User? stored = await reader.Users.AsNoTracking().SingleOrDefaultAsync(row => row.Id == user.Id);
        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Id.Version).IsEqualTo(7);
    }

    [Test]
    public async Task ConcurrentClones_DoNotCollideOnTemplateWalRecovery()
    {
        TestDatabase[] clones = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => template.CloneAsync()));
        try
        {
            foreach (TestDatabase clone in clones)
            {
                await using ExploreDbContext reader = await clone.CreateGlobalContextAsync();
                await Assert.That(await reader.LocationKinds.AnyAsync()).IsTrue();
            }
        }
        finally
        {
            foreach (TestDatabase clone in clones)
            {
                await clone.DisposeAsync();
            }
        }
    }
}
