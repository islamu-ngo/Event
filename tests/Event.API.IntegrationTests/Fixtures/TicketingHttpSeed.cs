using Event.Api.IntegrationTests.Builders;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Event.Api.IntegrationTests.Fixtures;

internal static class TicketingHttpSeed
{
    public static async Task AddOrganizerAsync(
        ExploreDbContext db, Guid tenantId, Guid userId, Guid actorId)
    {
        if (!await db.Tenants.AnyAsync(tenant => tenant.Id == tenantId))
            db.Tenants.Add(new TenantBuilder().WithId(tenantId).Build());

        db.Users.Add(new UserBuilder().WithId(userId).Build());
        db.Actors.Add(new ActorBuilder().WithId(actorId).WithUserId(userId).Build());
        db.TenantUsers.Add(new TenantUser
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Tenant = null!,
            UserId = userId,
            User = null!,
            StatusId = (int)TenantUserStatusEnum.Active,
            JoinedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    public static void AddEvent(
        ExploreDbContext db, Guid tenantId, Guid eventId, Guid actorId, bool platformManaged = true)
    {
        var target = new EventBuilder().WithId(eventId).WithTenantId(tenantId).WithActorId(actorId).Build();
        target.OrganizerActorId = actorId;
        if (platformManaged)
        {
            target.ParticipationConfiguration = EventParticipationConfiguration.Create(
                eventId, tenantId, (int)ParticipationHandlingModeEnum.PlatformManaged,
                (int)AdvanceRegistrationObligationEnum.Required, (int)IdentityAccessModeEnum.AccountRequired,
                null, DateTime.UtcNow);
        }

        db.Events.Add(target);
    }

    public static void AddCatalog(
        ExploreDbContext db, Guid tenantId, Guid eventId, TicketCatalogStatusEnum status, bool includeItems)
    {
        var catalog = EventTicketCatalogVersion.Create(tenantId, eventId, "EUR", 1);
        if (includeItems)
        {
            var pool = EventCapacityPool.Create(tenantId, eventId, "Main", 10, 900,
                CapacityHoldPolicyEnum.TimedHoldOnSelection, CapacityOversellPolicyEnum.Disallow, true);
            var ticket = EventTicketType.Create(Guid.CreateVersion7(), tenantId, catalog.Id,
                "General", "EUR", TicketPricingModeEnum.Free, null, null, null,
                ParticipantDataCollectionModeEnum.None, pool.Id, null, null, false, false,
                null, null, null, null);
            catalog.AddTicketType(ticket, pool);
            catalog.AddEntitlement(ticket, TicketTypeEntitlement.CreateForEvent(ticket.Id, tenantId, eventId, 1));
            db.EventCapacityPools.Add(pool);
        }

        if (status == TicketCatalogStatusEnum.Published)
            catalog.Publish();

        db.EventTicketCatalogVersions.Add(catalog);
    }

    public static async Task SetInstancePaymentsAsync(ExploreDbContext db, bool enabled)
    {
        var current = await db.PaidEventPolicyVersions.SingleOrDefaultAsync(policy =>
            policy.TenantId == null && policy.IsActive);
        if (current is null)
        {
            current = PaidEventPolicyVersion.CreateDefaultInstance();
            db.PaidEventPolicyVersions.Add(current);
            await db.SaveChangesAsync();
        }

        if (current.IsPaymentsEnabled == enabled)
            return;

        var next = current.CreateRevision(enabled, [ActorTypeEnum.User], false, ["EUR"], null,
            current.RefundProtections, [], false, null);
        // Release the active uniqueness slot before inserting its replacement.
        await db.SaveChangesAsync();
        db.PaidEventPolicyVersions.Add(next);
        await db.SaveChangesAsync();
    }

    public static void AddTenantPaymentsPolicy(ExploreDbContext db, Guid tenantId, bool enabled) =>
        db.PaidEventPolicyVersions.Add(PaidEventPolicyVersion.CreateTenant(
            tenantId, enabled, [ActorTypeEnum.User], false, ["EUR"], null,
            PaidEventPolicyVersion.CreateDefaultInstance().RefundProtections, [], false, null));
}
