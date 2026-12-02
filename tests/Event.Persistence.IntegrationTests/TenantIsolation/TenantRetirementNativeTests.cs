using System.Security.Claims;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Authorization;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.Tenants.Requests.Commands;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.Learning;
using Explore.Domain.Services.Discovery;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Event.Persistence.IntegrationTests.TenantIsolation;

/// <summary>
/// Native PostgreSQL witnesses for the dedicated TenantRetirement authority:
/// instance/tenant-origin target-only deletion, cross-tenant route rejection,
/// wrong-login/privilege/RLS drift denial, custody replacement, and atomic rollback.
/// </summary>
[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerClass)]
[NotInParallel]
public sealed class TenantRetirementNativeTests(PostgreSqlContainerFixture fixture)
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SupportedHandlerRetiresOnlySelectedTargetUsingDedicatedAuthority(bool tenantOrigin)
    {
        List<Cerbos.Api.V1.Request.CheckResourcesRequest>? pdpRequests = null;
        await using var authentication = await AuthenticatedSettingsFixture.CreateAsync(
            () => fixture.CreateTenantFilteredDbContext(),
            fixture,
            configure: AuthenticatedSettingsFixture.ConfigureTenantDeletionCerbos,
            configureServices: services =>
                pdpRequests = AuthenticatedSettingsFixture.RegisterAllowingTenantDeletionCerbos(services),
            deploymentMode: DeploymentMode.MultiTenant,
            createDefaultTenant: false);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        Guid targetId = Guid.CreateVersion7();
        Guid survivingId = Guid.CreateVersion7();
        var (sharedPictureId, originalPictureStamp) = await SeedTenantWithDiscoveryAndLearningAsync(
            survivingId, token, ownStorageObject: true);
        await SeedTenantWithDiscoveryAndLearningAsync(
            targetId, token, featuredImageId: tenantOrigin ? null : sharedPictureId);

        try
        {
            await AssertDirectTenantDeleteDeniedAsync(PrimaryDatabaseRole.Runtime, targetId, token);
            await AssertDirectTenantDeleteDeniedAsync(PrimaryDatabaseRole.Global, targetId, token);

            string? observedSessionUser = null;
            string? observedTenantSetting = null;
            bool deleted = await authentication.RunAuthenticatedRequestAsync(
                tenantOrigin ? targetId : null,
                async (services, _) =>
                {
                    var handler = services.GetRequiredService<ICommandHandler<DeleteTenantCommand, bool>>();
                    // Verify factory selection observes the dedicated login and original route GUC.
                    var retirementFactory = services.GetRequiredService<TenantRetirementDbContextFactory>();
                    await using (var probe = await retirementFactory.CreateAsync(tenantOrigin ? targetId : null, token))
                    {
                        observedSessionUser = await probe.Database
                            .SqlQueryRaw<string>("SELECT session_user::text AS \"Value\"")
                            .SingleAsync(token);
                        observedTenantSetting = await probe.Database
                            .SqlQueryRaw<string>("SELECT COALESCE(pg_catalog.current_setting('app.current_tenant_id', true), '') AS \"Value\"")
                            .SingleAsync(token);
                    }
                    return await handler.ExecuteAsync(new DeleteTenantCommand { Id = targetId }, token);
                }, token);

            await Assert.That(deleted).IsTrue();
            await Assert.That(observedSessionUser).IsEqualTo(fixture.NativeQueueEnrollment.TenantRetirementLogin);
            await Assert.That(observedTenantSetting)
                .IsEqualTo(tenantOrigin ? targetId.ToString("D") : string.Empty);
            await Assert.That(pdpRequests).IsNotNull();
            await Assert.That(pdpRequests!.Count).IsEqualTo(1);
            await Assert.That(pdpRequests[0].Resources.Single().Resource.Kind).IsEqualTo(ResourceKinds.Tenant);
            await Assert.That(pdpRequests[0].Resources.Single().Resource.Id).IsEqualTo(targetId.ToString("D"));
            await Assert.That(pdpRequests[0].Resources.Single().Actions.Single()).IsEqualTo(AuthorizationActions.Delete);

            await AssertTenantGraphStateAsync(targetId, expectedPresent: false, token);
            await AssertTenantGraphStateAsync(survivingId, expectedPresent: true, token);
            await using var observer = CreateInstanceSeed();
            var survivingPicture = await observer.StorageObjects.IgnoreQueryFilters()
                .SingleAsync(row => row.Id == sharedPictureId!.Value, token);
            if (!tenantOrigin)
                await Assert.That(survivingPicture.ConcurrencyStamp).IsNotEqualTo(originalPictureStamp!.Value);
            else
                await Assert.That(survivingPicture.ConcurrencyStamp).IsEqualTo(originalPictureStamp!.Value);
        }
        finally
        {
            await CleanupTenantsAsync([targetId, survivingId]);
        }
    }

    [Test]
    public async Task TenantOriginRouteCannotRetireDifferentTargetTenant()
    {
        List<Cerbos.Api.V1.Request.CheckResourcesRequest>? pdpRequests = null;
        await using var authentication = await AuthenticatedSettingsFixture.CreateAsync(
            () => fixture.CreateTenantFilteredDbContext(),
            fixture,
            configure: AuthenticatedSettingsFixture.ConfigureTenantDeletionCerbos,
            configureServices: services =>
                pdpRequests = AuthenticatedSettingsFixture.RegisterAllowingTenantDeletionCerbos(services),
            deploymentMode: DeploymentMode.MultiTenant,
            createDefaultTenant: false);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        Guid routeTenantId = Guid.CreateVersion7();
        Guid otherTargetId = Guid.CreateVersion7();
        await SeedTenantWithDiscoveryAndLearningAsync(routeTenantId, token);
        await SeedTenantWithDiscoveryAndLearningAsync(otherTargetId, token);

        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                authentication.RunAuthenticatedRequestAsync(
                    ambientTenantId: routeTenantId,
                    (services, _) => services.GetRequiredService<ICommandHandler<DeleteTenantCommand, bool>>()
                        .ExecuteAsync(new DeleteTenantCommand { Id = otherTargetId }, token),
                    token));

            await Assert.That(pdpRequests).IsNotNull();
            await Assert.That(pdpRequests!.Count).IsEqualTo(0);
            await AssertTenantGraphStateAsync(routeTenantId, expectedPresent: true, token);
            await AssertTenantGraphStateAsync(otherTargetId, expectedPresent: true, token);
        }
        finally
        {
            await CleanupTenantsAsync([routeTenantId, otherTargetId]);
        }
    }

    [Test]
    [Arguments("extra-delete-grant")]
    [Arguments("grant-option-drift")]
    [Arguments("rls-policy-drift")]
    public async Task PrivilegeOrPolicyDriftRejectsInstallerAndLiveRetirementReadiness(string driftCase)
    {
        await using var owned = new PostgreSqlContainerFixture();
        await owned.InitializeAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = timeout.Token;

        var migratorOptions = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(
            migratorOptions, owned.GetNativeQueueOptions(PrimaryDatabaseRole.Migrator));
        await using var migrator = new ExploreDbContext(migratorOptions.Options);
        migrator.BindTenantLease();

        var names = migrator.GetService<ISqlGenerationHelper>();
        string retirementLogin = names.DelimitIdentifier(owned.NativeQueueEnrollment.TenantRetirementLogin);
        string TableName(Type clrType)
        {
            var entity = migrator.Model.FindEntityType(clrType)!;
            return names.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        }
        string ColumnName(Type clrType, string property)
        {
            var entity = migrator.Model.FindEntityType(clrType)!;
            var store = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            return names.DelimitIdentifier(entity.FindProperty(property)!.GetColumnName(store)!);
        }

        // Baseline idempotency and wrong-login rejection before injecting drift.
        await PostgresTenantRetirementPermissions.ApplyAsync(migrator, owned.NativeQueueEnrollment, token);
        await using (var runtime = await new TenantExploreDbContextFactory(
            owned.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime)).CreateDbContextAsync(Guid.CreateVersion7(), token))
        {
            runtime.BindTenantLease();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                PostgresTenantRetirementPermissions.RequireCurrentAsync(runtime, owned.NativeQueueEnrollment, token));
        }

        var (mutateSql, restoreSql) = driftCase switch
        {
            "extra-delete-grant" => (
                $"GRANT DELETE ON {TableName(typeof(User))} TO {retirementLogin}",
                $"REVOKE DELETE ON {TableName(typeof(User))} FROM {retirementLogin}"),
            "grant-option-drift" => (
                $"GRANT SELECT ({ColumnName(typeof(Tenant), nameof(Tenant.Id))}) ON {TableName(typeof(Tenant))} TO {retirementLogin} WITH GRANT OPTION",
                $"REVOKE GRANT OPTION FOR SELECT ({ColumnName(typeof(Tenant), nameof(Tenant.Id))}) ON {TableName(typeof(Tenant))} FROM {retirementLogin}"),
            "rls-policy-drift" => (
                $"CREATE POLICY tenant_retirement_unexpected_drift ON {TableName(typeof(Explore.Domain.Event))} AS PERMISSIVE FOR ALL TO {retirementLogin} USING (true) WITH CHECK (true)",
                $"DROP POLICY IF EXISTS tenant_retirement_unexpected_drift ON {TableName(typeof(Explore.Domain.Event))}"),
            _ => throw new ArgumentOutOfRangeException(nameof(driftCase))
        };

        await migrator.Database.ExecuteSqlRawAsync(mutateSql, token);
        try
        {
            var installerDrift = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                PostgresTenantRetirementPermissions.ApplyAsync(migrator, owned.NativeQueueEnrollment, token));
            await Assert.That(installerDrift!.Message).IsEqualTo("tenant_retirement_permissions_drift");

            var factory = new TenantRetirementDbContextFactory(
                owned.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime),
                owned.GetNativeQueueOptions(PrimaryDatabaseRole.Global),
                owned.GetNativeQueueOptions(PrimaryDatabaseRole.TenantRetirement),
                owned.NativeQueueEnrollment);
            var readinessFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                factory.CreateAsync(null, token));
            await Assert.That(readinessFailure!.Message).IsEqualTo("postgres_tenant_runtime_authority_not_ready");
        }
        finally
        {
            await migrator.Database.ExecuteSqlRawAsync(restoreSql, CancellationToken.None);
        }

        await PostgresTenantRetirementPermissions.ApplyAsync(migrator, owned.NativeQueueEnrollment, token);
        var restoredFactory = new TenantRetirementDbContextFactory(
            owned.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime),
            owned.GetNativeQueueOptions(PrimaryDatabaseRole.Global),
            owned.GetNativeQueueOptions(PrimaryDatabaseRole.TenantRetirement),
            owned.NativeQueueEnrollment);
        await using var restored = await restoredFactory.CreateAsync(null, token);
        await PostgresTenantRetirementPermissions.RequireCurrentAsync(restored, owned.NativeQueueEnrollment, token);
    }

    [Test]
    [Arguments("principal")]
    [Arguments("request")]
    [Arguments("commit-failure")]
    public async Task CustodyReplacementOrCommitFailureRollsBackAtomically(string fault)
    {
        Action<IServiceProvider>? faultHook = null;
        await using var authentication = await AuthenticatedSettingsFixture.CreateAsync(
            () => fixture.CreateTenantFilteredDbContext(),
            fixture,
            configure: AuthenticatedSettingsFixture.ConfigureTenantDeletionCerbos,
            configureServices: services =>
            {
                AuthenticatedSettingsFixture.RegisterAllowingTenantDeletionCerbos(services);
                services.AddScoped<ISerializableAttemptOwner>(provider =>
                    new InterceptedAttemptOwner(
                        new EfCoreUnitOfWork(provider.GetRequiredService<ExploreDbContext>()),
                        provider,
                        () => faultHook));
            },
            deploymentMode: DeploymentMode.MultiTenant,
            createDefaultTenant: false);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        Guid targetId = Guid.CreateVersion7();
        await SeedTenantWithDiscoveryAndLearningAsync(targetId, token);

        try
        {
            HttpContext? originalHttp = null;
            ClaimsPrincipal? originalPrincipal = null;
            IHttpContextAccessor? capturedAccessor = null;

            await authentication.RunAuthenticatedRequestAsync(
                ambientTenantId: null,
                async (services, http) =>
                {
                    originalHttp = http;
                    originalPrincipal = http.User;
                    capturedAccessor = services.GetRequiredService<IHttpContextAccessor>();

                    faultHook = scopedProvider =>
                    {
                        if (fault == "principal")
                            originalHttp.User = new ClaimsPrincipal(originalPrincipal);
                        else if (fault == "request")
                            capturedAccessor.HttpContext = new DefaultHttpContext
                            {
                                RequestServices = scopedProvider,
                                User = originalPrincipal
                            };
                        else if (fault == "commit-failure")
                            throw new InvalidOperationException("simulated_tenant_retirement_commit_abort");
                    };

                    var handler = services.GetRequiredService<ICommandHandler<DeleteTenantCommand, bool>>();
                    try
                    {
                        if (fault == "commit-failure")
                        {
                            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                                handler.ExecuteAsync(new DeleteTenantCommand { Id = targetId }, token));
                            await Assert.That(failure!.Message).IsEqualTo("simulated_tenant_retirement_commit_abort");
                        }
                        else
                        {
                            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                                handler.ExecuteAsync(new DeleteTenantCommand { Id = targetId }, token));
                        }
                    }
                    finally
                    {
                        if (originalHttp is not null && originalPrincipal is not null)
                            originalHttp.User = originalPrincipal;
                        if (capturedAccessor is not null && originalHttp is not null)
                            capturedAccessor.HttpContext = originalHttp;
                        faultHook = null;
                    }
                    return true;
                }, token);

            await AssertTenantGraphStateAsync(targetId, expectedPresent: true, token);
        }
        finally
        {
            await CleanupTenantsAsync([targetId]);
        }
    }

    private ExploreDbContext CreateInstanceSeed()
    {
        var context = fixture.CreateDbContext();
        context.BindTenantLease();
        return context;
    }

    private async Task AssertDirectTenantDeleteDeniedAsync(
        PrimaryDatabaseRole role, Guid tenantId, CancellationToken token)
    {
        var options = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(options, fixture.GetNativeQueueOptions(role));
        await using var context = new ExploreDbContext(options.Options);
        context.BindTenantLease();
        var entity = context.Model.FindEntityType(typeof(Tenant))!;
        var sql = context.GetService<ISqlGenerationHelper>();
        string table = sql.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        string idColumn = sql.DelimitIdentifier(entity.FindProperty(nameof(Tenant.Id))!
            .GetColumnName(StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema()))!);
        await context.Database.OpenConnectionAsync(token);
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"DELETE FROM {table} WHERE {idColumn} = @id";
        command.Parameters.Add(new NpgsqlParameter("id", tenantId));
        var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(token));
        await Assert.That(denied!.SqlState).IsEqualTo("42501");
    }

    private async Task<(Guid? StorageObjectId, Guid? OriginalStamp)> SeedTenantWithDiscoveryAndLearningAsync(
        Guid tenantId, CancellationToken token, Guid? featuredImageId = null, bool ownStorageObject = false)
    {
        DateTime now = DateTime.UtcNow;
        await using var seed = CreateInstanceSeed();
        await using var humanGate = new HumanSecuritySourceGate(seed);
        await using var humanLease = await humanGate.AcquireAsync(token);
        await using var discoveryGate = new EventDiscoveryEnrollmentGate(seed);
        await using var discoveryLease = await discoveryGate.AcquireAsync(token);

        Guid userId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();
        Guid? storageObjectId = ownStorageObject ? Guid.CreateVersion7() : null;
        Guid? originalStamp = ownStorageObject ? Guid.CreateVersion7() : null;
        var user = new User
        {
            Id = userId,
            Pii = new UserPii { Email = $"retire-{tenantId:N}@example.test", FirstName = "Retire", LastName = "Fixture" },
            EmailVerified = true,
            CreatedAt = now
        };
        seed.Users.Add(user);
        seed.Actors.Add(new Actor
        {
            Id = actorId,
            ActorTypeId = (int)ActorTypeEnum.User,
            ActorType = null!,
            UserId = userId,
            Pii = new ActorPii { DisplayName = "Retirement Fixture" },
            CreatedAt = now
        });
        seed.Tenants.Add(new Tenant
        {
            Id = tenantId,
            FullName = $"Retirement Target {tenantId:N}",
            Slug = $"retire-{tenantId:N}",
            TenantStatusId = (int)TenantStatusEnum.Active,
            TenantStatus = null!,
            CreatedAt = now
        });
        await seed.SaveChangesAsync(token);

        var member = EventDiscoveryIdentity.Create(tenantId, EventDiscoverySourceKind.AtprotoRecord, $"member-{tenantId:N}");
        var primary = EventDiscoveryIdentity.Create(tenantId, EventDiscoverySourceKind.AtprotoRecord, $"primary-{tenantId:N}");
        if (ownStorageObject)
        {
            seed.StorageObjects.Add(new StorageObject
            {
                Id = storageObjectId!.Value,
                TenantId = tenantId,
                Tenant = null!,
                ActorId = actorId,
                FileTypeId = (int)FileTypeEnum.Image,
                FileType = null!,
                Provider = StorageProviders.LegacyExternal,
                SourceUri = $"https://media.example.test/{tenantId:N}.png",
                ObjectKey = null,
                FullName = "cover.png",
                SafeDisplayName = "cover.png",
                Extension = ".png",
                ContentType = "image/png",
                Size = 128,
                Visibility = StorageObjectVisibilities.PublicImage,
                Purpose = StorageObjectPurposes.EventImage,
                LifecycleState = StorageObjectLifecycleStates.Active,
                ConcurrencyStamp = originalStamp!.Value,
                CreatedAt = now
            });
        }
        seed.AddRange(
            new EventSeries
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                ActorId = actorId,
                Title = $"Retirement Series {tenantId:N}",
                FeaturedImageId = featuredImageId,
                IsPublished = false,
                VisibilityTypeId = (int)VisibilityTypeEnum.Public,
                VisibilityType = null!,
                CreatedAt = now
            },
            member,
            primary,
            new EventDiscoveryAlias
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                MemberIdentityId = member.Id,
                PrimaryIdentityId = primary.Id,
                RelationshipRevision = 1,
                ReviewerId = userId,
                ReasonCode = "same_event",
                ReviewedAtUtc = now
            },
            new EventDiscoverySnapshotReservation { TenantId = tenantId },
            EventDiscoverySnapshot.Create(
                Guid.CreateVersion7(), tenantId, new string('b', 64), 0, 0,
                now, now.AddMinutes(5), false, true, true,
                [EventDiscoverySnapshotItem.Create(
                    EventDiscoverySourceKind.AtprotoRecord, Guid.CreateVersion7(),
                    EventDiscoveryCanonicalKind.ReviewedIdentity, primary.Id, null)],
                new()),
            TenantLearningSpace.Create(Guid.CreateVersion7(), tenantId, now),
            UserLearningState.Create(Guid.CreateVersion7(), tenantId, userId, now));
        await seed.SaveChangesAsync(token);
        if (ownStorageObject)
        {
            originalStamp = await seed.StorageObjects.IgnoreQueryFilters()
                .Where(row => row.Id == storageObjectId!.Value)
                .Select(row => row.ConcurrencyStamp)
                .SingleAsync(token);
        }
        return (storageObjectId, originalStamp);
    }

    private async Task AssertTenantGraphStateAsync(Guid tenantId, bool expectedPresent, CancellationToken token)
    {
        await using var observer = CreateInstanceSeed();
        await Assert.That(await observer.Tenants.AnyAsync(row => row.Id == tenantId, token))
            .IsEqualTo(expectedPresent);
        await Assert.That(await observer.Set<EventDiscoveryIdentity>().IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.Set<EventDiscoveryAlias>().IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.Set<EventDiscoveryRevision>().IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.Set<EventDiscoverySnapshot>().IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.Set<EventDiscoverySnapshotItem>().IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.Set<EventDiscoverySnapshotReservation>().IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.TenantLearningSpaces.IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.UserLearningStates.IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
        await Assert.That(await observer.EventSeries.IgnoreQueryFilters()
            .AnyAsync(row => row.TenantId == tenantId, token)).IsEqualTo(expectedPresent);
    }

    private async Task CleanupTenantsAsync(Guid[] tenantIds)
    {
        await using var cleanup = CreateInstanceSeed();
        await using var humanGate = new HumanSecuritySourceGate(cleanup);
        await using var humanLease = await humanGate.AcquireAsync(CancellationToken.None);
        await using var discoveryGate = new EventDiscoveryEnrollmentGate(cleanup);
        await using var discoveryLease = await discoveryGate.AcquireAsync(CancellationToken.None);
        foreach (Guid tenantId in tenantIds)
            await cleanup.EventSeries.IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
        foreach (Guid tenantId in tenantIds)
            await cleanup.StorageObjects.IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
        foreach (Guid tenantId in tenantIds)
        {
            await cleanup.Set<EventDiscoveryAlias>().IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
            await cleanup.Set<EventDiscoveryIdentity>().IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
            await cleanup.Set<EventDiscoverySnapshotItem>().IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
            await cleanup.Set<EventDiscoverySnapshot>().IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
            await cleanup.Set<EventDiscoveryRevision>().IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
            await cleanup.Set<EventDiscoverySnapshotReservation>().IgnoreQueryFilters().Where(row => row.TenantId == tenantId).ExecuteDeleteAsync();
            await cleanup.Tenants.Where(row => row.Id == tenantId).ExecuteDeleteAsync();
        }
    }

    private sealed class InterceptedAttemptOwner(
        ISerializableAttemptOwner inner,
        IServiceProvider scopedProvider,
        Func<Action<IServiceProvider>?> hookAccessor) : ISerializableAttemptOwner
    {
        public Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) =>
            inner.ExecuteAsync(async token =>
            {
                T result = await operation(token);
                hookAccessor()?.Invoke(scopedProvider);
                return result;
            }, cancellationToken);

        public Task<T> ExecuteWithOriginalPrivacyAsync<T>(
            Explore.Application.Contracts.PrivacyErasure.IOriginalPrivacyIdentityFenceAuthority privacy,
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) =>
            inner.ExecuteWithOriginalPrivacyAsync(privacy, async token =>
            {
                T result = await operation(token);
                hookAccessor()?.Invoke(scopedProvider);
                return result;
            }, cancellationToken);
    }
}
