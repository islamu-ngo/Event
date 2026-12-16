using System.Data;
using Explore.Domain;
using Explore.Domain.ValueObjects;
using Explore.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Repositories;

public sealed partial class PublicEventDetailNativeContractTests
{
    [Test]
    public async Task SessionAgendaPlacementRevealsNoHomeValuesToRuntimeAndRequiresPublishedParent()
    {
        var seeded = await SeedAsync();
        var program = await SeedProgramAsync(seeded.Tenant, seeded.Event);
        Guid owner;
        Guid placementId;
        await using (var writer = fixture.CreateMigratorContext(new SelectedTenant(seeded.Tenant)))
        {
            owner = await writer.TenantUsers.Where(user => user.TenantId == seeded.Tenant)
                .Select(user => user.UserId).SingleAsync();
            var session = await writer.EventSessions.SingleAsync(row => row.Id == program.Session);
            var home = new Location
            {
                Id = Guid.CreateVersion7(),
                TenantId = seeded.Tenant,
                Tenant = null!,
                FullName = "Undisclosed home",
                Country = "Undisclosed country",
                City = "Undisclosed city",
                Timezone = "Europe/Brussels"
            };
            home.ClassifyAsPrivateHome(owner);
            home.SetProviderAddress("Undisclosed street", "Undisclosed postcode", GeoCoordinate.Create(50.84571, 4.35891));
            var placement = EventLocation.CreatePhysical(seeded.Tenant, seeded.Event, home.Id, owner, session.StartTime!.Value.UtcDateTime);
            var item = new EventSessionAgendaItem
            {
                Id = Guid.CreateVersion7(),
                TenantId = seeded.Tenant,
                Tenant = null!,
                Title = "Independent agenda venue",
                EventSession = session,
                EventSessionId = session.Id,
                StartTime = session.StartTime.Value,
                EndTime = session.EndTime!.Value
            };
            item.AssignEventLocation(placement);
            writer.AddRange(home, placement, placement.CreateInitialDisclosureAudit(), item);
            await writer.SaveChangesAsync();
            placementId = placement.Id;
        }

        await using var runtime = Open(PrimaryDatabaseRole.Runtime, seeded.Tenant);
        await using (var transaction = await runtime.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await using var command = runtime.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                SELECT * FROM islamu_event.public_event_program_locations(
                    @tenant, ARRAY[@event], ARRAY[@placement], ARRAY[NULL::uuid])
                """;
            command.Parameters.Add(new NpgsqlParameter("tenant", seeded.Tenant));
            command.Parameters.Add(new NpgsqlParameter("event", seeded.Event));
            command.Parameters.Add(new NpgsqlParameter("placement", placementId));
            await using (var result = await command.ExecuteReaderAsync())
            {
                await Assert.That(await result.ReadAsync()).IsTrue();
                await Assert.That(result.GetGuid(result.GetOrdinal("placement_id"))).IsEqualTo(placementId);
                foreach (string field in new[] { "full_name", "country", "city", "street_address", "postcode", "latitude", "longitude" })
                    await Assert.That(result.IsDBNull(result.GetOrdinal(field))).IsTrue().Because(field);
                for (int ordinal = 0; ordinal < result.FieldCount; ordinal++)
                    await Assert.That(result.GetValue(ordinal).ToString()).IsNotEqualTo(owner.ToString());
                await Assert.That(await result.ReadAsync()).IsFalse();
            }
            command.Parameters["tenant"].Value = Guid.CreateVersion7();
            var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync());
            await Assert.That(denied!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
            await transaction.RollbackAsync();
        }

        await using (var writer = fixture.CreateMigratorContext(new SelectedTenant(seeded.Tenant)))
        {
            (await writer.EventSessions.SingleAsync(row => row.Id == program.Session)).IsDeleted = true;
            await writer.SaveChangesAsync();
        }
        var hidden = await Explore.Persistence.Database.ProviderPrimitives.PublicProgramLocationQuery.ReadAsync(
            runtime, Binding(runtime), [(seeded.Event, placementId, null)], default);
        await Assert.That(hidden.Placements).IsEmpty();
    }
}
