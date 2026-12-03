using System.Net;
using System.Text.Json;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Configuration;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Event.Api.IntegrationTests.Features;

public sealed partial class OrganizerOnboardingRolloutTests
{
    [Test]
    public async Task FreshRuntimeHasOnlyTenantScopedOnboardingRights()
    {
        await using var host = new StorageHost { SeedActiveDefaultTenant = true };
        using var client = host.CreateClient();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Explore.Persistence.ExploreDbContext>();
        string? configuredLogin = host.Services.GetRequiredService<IConfiguration>()["Database:Runtime:Username"];
        await using var connection = new Npgsql.NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT current_user::text, relname, r.rolsuper OR r.rolbypassrls OR c.relowner=r.oid,
                   relrowsecurity AND relforcerowsecurity, has_any_column_privilege(c.oid,'SELECT'),
                   has_any_column_privilege(c.oid,'INSERT'), has_any_column_privilege(c.oid,'UPDATE'),
                   has_table_privilege(c.oid,'DELETE,TRUNCATE')
            FROM pg_catalog.pg_class c CROSS JOIN pg_catalog.pg_roles r
            WHERE r.rolname=current_user AND c.relname IN
                ('organizer_payment_provider_connections','organizer_payment_provider_account_operations')
            ORDER BY relname
            """;
        await using var reader = await command.ExecuteReaderAsync();
        var observed = new List<string>();
        while (await reader.ReadAsync())
        {
            await Assert.That(reader.GetString(0)).IsEqualTo(configuredLogin);
            observed.Add($"{reader.GetString(1)} admin={reader.GetBoolean(2)} rls={reader.GetBoolean(3)} read={reader.GetBoolean(4)} insert={reader.GetBoolean(5)} update={reader.GetBoolean(6)} delete={reader.GetBoolean(7)}");
        }
        await Assert.That(string.Join("; ", observed)).IsEqualTo("organizer_payment_provider_account_operations admin=False rls=True read=True insert=True update=True delete=False; organizer_payment_provider_connections admin=False rls=True read=True insert=True update=False delete=False");
    }

    [Test]
    public async Task DisableWithDurableReservationPreservesOriginalBindingAndBoundsBacklog()
    {
        await using var host = new StorageHost { SeedActiveDefaultTenant = true, AuthorizationProviderOverride = new StubAuthorizationProvider() };
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.AuthHeaderName, TestAuthHandler.CreateAuthHeaderValue(host.User));
        await using (var seed = host.CreateMigratorContext())
        {
            seed.Users.Add(new User { Id = host.User, Pii = new UserPii { Email = $"pilot-{host.User:N}@example.test", FirstName = "Controlled", LastName = "Organizer" } });
            await seed.SaveChangesAsync();
            seed.Actors.Add(new Actor { Id = host.Organizer, UserId = host.User, ActorTypeId = (int)ActorTypeEnum.User, ActorType = null!, Pii = new ActorPii { DisplayName = "Controlled organizer" } });
            await seed.SaveChangesAsync();
        }
        async Task<OrganizerPaymentProviderAccountOperation[]> Observe()
        {
            await using var observer = host.CreateMigratorContext();
            return await observer.Set<OrganizerPaymentProviderAccountOperation>().AsNoTracking()
                .Where(o => o.OrganizerActorId == host.Organizer && o.TenantId == host.Tenant).ToArrayAsync();
        }
        var config = host.Services.GetRequiredService<IConfiguration>();
        var post = $"/api/events/{host.EventId:D}/ticketing/payment-connection/onboarding";
        config[FeatureFlagPilotManifest.ConfigurationKey] = """{"key":"payments-organizer-connections","revision":"internal","enabled":true,"basisPoints":10000}""";
        await Assert.That(await Observe()).IsEmpty();
        var pending = client.PostAsync(post, null);
        Guid admitted;
        try
        {
            var entered = host.Handoff.Task.WaitAsync(TimeSpan.FromSeconds(30));
            if (await Task.WhenAny(entered, pending) == pending)
            {
                using var early = await pending;
                throw new InvalidOperationException($"Start returned {early.StatusCode} before the provider handoff: {host.Failure.Boundary}");
            }
            await entered;
            var reservation = (await Observe()).Single();
            admitted = reservation.Id;
            await Assert.That(reservation.IsUnresolved).IsTrue();
            await Assert.That(reservation.ProviderIdempotencyKey).IsEqualTo(host.ProviderKey);
            config[FeatureFlagPilotManifest.ConfigurationKey] = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                using var denied = await client.PostAsync(post, null);
                await Assert.That(denied.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
            }
            var during = (await Observe()).Single();
            await Assert.That((during.Id, during.StatusId, during.ConcurrencyStamp)).IsEqualTo((reservation.Id, reservation.StatusId, reservation.ConcurrencyStamp));
            await Assert.That(host.Issued).IsEmpty();
        }
        finally { host.Release.TrySetResult(OrganizerPaymentProviderAccountCreationResult.Created("acct_pilot_settled")); }
        using var settled = await pending;
        await Assert.That(settled.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var final = (await Observe()).Single();
        await Assert.That((final.Id, final.IsUnresolved, final.ExternalAccountId)).IsEqualTo((admitted, false, "acct_pilot_settled"));
        await using var check = host.CreateMigratorContext();
        var connection = await check.OrganizerPaymentProviderConnections.AsNoTracking().SingleAsync(c => c.Id == final.ConnectionId);
        await Assert.That((connection.TenantId, connection.OrganizerActorId, connection.ExternalAccountId)).IsEqualTo((host.Tenant, host.Organizer, "acct_pilot_settled"));
        // Ask by operation ID alone: the database policy, not an EF tenant predicate, must fence the row.
        async Task<bool> VisibleTo(Guid tenant)
        {
            await using var scope = host.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantContextAccessor>().BindExecutionTenant(tenant);
            var db = scope.ServiceProvider.GetRequiredService<Explore.Persistence.ExploreDbContext>();
            var mapping = db.Model.FindEntityType(typeof(OrganizerPaymentProviderAccountOperation))!;
            var names = db.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>();
            var table = names.DelimitIdentifier(mapping.GetTableName()!, mapping.GetSchema());
            await db.Database.OpenConnectionAsync();
            await using var query = db.Database.GetDbConnection().CreateCommand();
            query.CommandText = $"SELECT EXISTS (SELECT 1 FROM {table} WHERE id=@id)";
            var id = query.CreateParameter();
            id.ParameterName = "id";
            id.Value = admitted;
            query.Parameters.Add(id);
            return await query.ExecuteScalarAsync() is true;
        }
        await Assert.That(await VisibleTo(host.Tenant)).IsTrue();
        await Assert.That(await VisibleTo(Guid.CreateVersion7())).IsFalse();
        using var later = await client.PostAsync(post, null);
        await Assert.That(later.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(host.Issued.Single()).IsEqualTo(connection.ExternalAccountId);
    }

    private sealed class StorageFailureCapture : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
    {
        public string? Boundary { get; private set; }
        public ValueTask<bool> TryHandleAsync(Microsoft.AspNetCore.Http.HttpContext _, Exception failure, CancellationToken token)
        {
            var cause = failure.GetBaseException();
            Boundary = cause is Npgsql.PostgresException pg ? $"{pg.SqlState}:{pg.TableName}:{pg.ConstraintName} {pg.MessageText}" : cause.GetType().Name + ": " + cause.Message;
            Boundary += " at " + failure.StackTrace?.Split('\n').FirstOrDefault();
            return ValueTask.FromResult(false);
        }
    }

    private sealed class StorageHost : RolloutHost
    {
        public StorageFailureCapture Failure { get; } = new();
        public string? ProviderKey { get; private set; }
        public TaskCompletionSource Handoff { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<OrganizerPaymentProviderAccountCreationResult> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void ConfigureProvider(IServiceCollection services, IOrganizerPaymentOnboardingProvider provider)
        {
            services.Insert(0, ServiceDescriptor.Singleton<Microsoft.AspNetCore.Diagnostics.IExceptionHandler>(Failure));
            provider.CreateAccountAsync(Arg.Any<OrganizerPaymentProviderAccountCreationRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var request = call.Arg<OrganizerPaymentProviderAccountCreationRequest>();
                ProviderKey = request.ProviderIdempotencyKey;
                Handoff.SetResult();
                return Release.Task;
            });
        }
    }
}
