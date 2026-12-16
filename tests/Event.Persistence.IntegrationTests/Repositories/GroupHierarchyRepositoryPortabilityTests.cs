using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Microsoft.EntityFrameworkCore;

namespace Event.Persistence.IntegrationTests.Repositories;

[NotInParallel("PersistenceSqlite")]
public sealed class GroupHierarchyRepositoryPortabilityTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task HierarchyValidation_FileBackedSqlite_PreservesCycleDepthTenantAndSoftDeleteRules()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        var tenant = await new TenantBuilder().WithFullName("Hierarchy primary").SaveAsync(database);
        var otherTenant = await new TenantBuilder().WithFullName("Hierarchy other").SaveAsync(database);
        DateTime createdAt = database.Time.GetUtcNow().UtcDateTime;

        Guid otherRootId;
        Guid otherChildId;
        await using (var otherContext = await database.CreateTenantContextAsync(otherTenant.Id))
        {
            var otherRoot = await SeedGroupAsync(otherContext, otherTenant.Id, "Other Root");
            var otherChild = await SeedGroupAsync(otherContext, otherTenant.Id, "Other Child", otherRoot.Id);
            otherRootId = otherRoot.GroupId;
            otherChildId = otherChild.GroupId;
        }

        await using var context = await database.CreateTenantContextAsync(tenant.Id);
        var root = await SeedGroupAsync(context, tenant.Id, "Root");
        var child = await SeedGroupAsync(context, tenant.Id, "Child", root.Id);
        var repository = new GroupRepository(context);

        await Assert.That(await repository.WouldCreateHierarchyCycle(
            root.GroupId,
            child.GroupId,
            tenant.Id,
            CancellationToken.None)).IsTrue();
        await Assert.That(await repository.WouldCreateHierarchyCycle(
            otherRootId,
            otherChildId,
            tenant.Id,
            CancellationToken.None)).IsFalse();

        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => repository.WouldCreateHierarchyCycle(
                root.GroupId,
                child.GroupId,
                tenant.Id,
                cancellation.Token));
        }

        GroupTenant? deepParent = null;
        GroupTenant? allowedParent = null;
        GroupTenant? allowedMoveParent = null;
        for (var depth = 1; depth <= GroupHierarchyRules.MaxDepth; depth++)
        {
            deepParent = await SeedGroupAsync(
                context,
                tenant.Id,
                $"Depth {depth}",
                deepParent?.Id);
            if (depth == GroupHierarchyRules.MaxDepth - 1)
            {
                allowedParent = deepParent;
            }

            if (depth == GroupHierarchyRules.MaxDepth - 2)
            {
                allowedMoveParent = deepParent;
            }
        }

        await Assert.That(await repository.WouldExceedHierarchyDepth(
            allowedParent!.GroupId,
            tenant.Id,
            GroupHierarchyRules.MaxDepth,
            CancellationToken.None)).IsFalse();
        await Assert.That(await repository.WouldExceedHierarchyDepth(
            deepParent!.GroupId,
            tenant.Id,
            GroupHierarchyRules.MaxDepth,
            CancellationToken.None)).IsTrue();

        var movingRoot = await SeedGroupAsync(context, tenant.Id, "Moving Root");
        await SeedGroupAsync(context, tenant.Id, "Moving Child", movingRoot.Id);
        await Assert.That(await repository.WouldExceedHierarchyDepthForMove(
            movingRoot.GroupId,
            allowedMoveParent!.GroupId,
            tenant.Id,
            GroupHierarchyRules.MaxDepth,
            CancellationToken.None)).IsFalse();
        await Assert.That(await repository.WouldExceedHierarchyDepthForMove(
            movingRoot.GroupId,
            deepParent.GroupId,
            tenant.Id,
            GroupHierarchyRules.MaxDepth,
            CancellationToken.None)).IsTrue();

        child.IsDeleted = true;
        await context.SaveChangesAsync();
        await Assert.That(await repository.WouldCreateHierarchyCycle(
            root.GroupId,
            child.GroupId,
            tenant.Id,
            CancellationToken.None)).IsFalse();

        var cycleA = await SeedGroupAsync(context, tenant.Id, "Existing Cycle A");
        var cycleB = await SeedGroupAsync(context, tenant.Id, "Existing Cycle B", cycleA.Id);
        cycleA.ParentGroupTenantId = cycleB.Id;
        await context.SaveChangesAsync();
        await Assert.That(await repository.WouldCreateHierarchyCycle(
            movingRoot.GroupId,
            cycleA.GroupId,
            tenant.Id,
            CancellationToken.None)).IsFalse();
        await Assert.That(await repository.WouldExceedHierarchyDepth(
            cycleA.GroupId,
            tenant.Id,
            GroupHierarchyRules.MaxDepth,
            CancellationToken.None)).IsTrue();

        Guid lockedGroupId;
        // This fixture writes protected rows inside the hierarchy transaction.
        // Retain both production gates before BEGIN and through commit.
        await using (var humanGate = new HumanSecuritySourceGate(context))
        await using (var humanCustody = await humanGate.AcquireAsync())
        await using (var enrollmentGate = new EventDiscoveryEnrollmentGate(context))
        await using (var enrollmentCustody = await enrollmentGate.AcquireAsync())
        {
            lockedGroupId = await repository.ExecuteWithHierarchyMutationLock(
                tenant.Id,
                async token => (await SeedGroupAsync(
                    context,
                    tenant.Id,
                    "Locked SQLite Mutation",
                    cancellationToken: token)).Id,
                CancellationToken.None);
        }
        await Assert.That(await context.GroupTenants.AnyAsync(
            participation => participation.Id == lockedGroupId)).IsTrue();

        async Task<GroupTenant> SeedGroupAsync(
            ExploreDbContext owner,
            Guid tenantId,
            string fullName,
            Guid? parentGroupTenantId = null,
            CancellationToken cancellationToken = default)
        {
            var group = new Group
            {
                Id = Guid.CreateVersion7(),
                FullName = fullName,
                CreatedAt = createdAt,
                ConcurrencyStamp = Guid.CreateVersion7()
            };
            var participation = new GroupTenant
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                Tenant = null!,
                GroupId = group.Id,
                Group = group,
                ApprovalStatusId = (int)ApprovalStatusEnum.Approved,
                ApprovalStatus = null!,
                ParentGroupTenantId = parentGroupTenantId,
                CreatedAt = createdAt,
                ConcurrencyStamp = Guid.CreateVersion7()
            };
            owner.GroupTenants.Add(participation);
            await owner.SaveChangesAsync(cancellationToken);
            return participation;
        }
    }
}
