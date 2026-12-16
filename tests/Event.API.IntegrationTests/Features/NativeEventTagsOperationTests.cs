using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Persistence.Database;
using Event.Api.IntegrationTests.Builders;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Authorization;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.Event;
using Explore.Application.DTOs.EventTags;
using Explore.Application.DTOs.Tag;
using Explore.Application.Exceptions;
using Explore.Application.Features.EventTags.Requests.Commands;
using Explore.Application.Features.EventTags.Requests.Queries;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Persistence;
using Explore.Application.Contracts.Operations;
using Explore.Application.Operations.Decorators;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Npgsql;

namespace Event.Api.IntegrationTests.Features;

[NotInParallel]
[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerAssembly)]
public sealed class NativeEventTagsOperationTests(PostgreSqlContainerFixture postgres)
{
    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql)]
    [Arguments(PrimaryDatabaseProvider.Sqlite)]
    public async Task OwnerDeletesUsingPersistedParent_NotAssignmentId(PrimaryDatabaseProvider databaseProvider)
    {
        await using var factory = await CreateFactoryAsync(databaseProvider);
        var data = await SeedAsync(factory);
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        await Assert.That(await Send(scope, new DeleteEventTagsCommand { Id = data.AssignmentId })).IsTrue();
        await Assert.That(await Send(scope, new GetEventTagsDetailsRequest(data.AssignmentId))).IsNull();
        await Assert.That(async () => await Send(scope, new DeleteEventTagsCommand { Id = data.AssignmentId }))
            .Throws<AuthorizationException>();
        await Assert.That((await ListAsync(factory)).Select(row => row.Id)).IsEquivalentTo(new[] { data.OtherAssignmentId });
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql)]
    [Arguments(PrimaryDatabaseProvider.Sqlite)]
    public async Task SourceOwnerCannotRelocateToUnauthorizedSameTenantDestination(PrimaryDatabaseProvider databaseProvider)
    {
        await using var factory = await CreateFactoryAsync(databaseProvider);
        var data = await SeedAsync(factory);
        var before = await ListAsync(factory);
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        var original = await Send(scope, new GetEventTagsDetailsRequest(data.AssignmentId));
        await Assert.That(async () => await Send(scope, Create(data.OtherEventId, data.SecondTagId)))
            .Throws<AuthorizationException>();
        await Assert.That(async () => await Send(scope, Move(original, data.OtherEventId, data.SecondTagId) with
        { EventId = data.ForeignEventId, TenantId = data.ForeignTenantId })).Throws<AuthorizationException>();
        await Assert.That(await Send(scope, new GetEventTagsDetailsRequest(original.Id))).IsEqualTo(original);
        await Assert.That(await ListAsync(factory)).IsEquivalentTo(before);
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql)]
    [Arguments(PrimaryDatabaseProvider.Sqlite)]
    public async Task BothAuthorized_RelocationChangesOnlyRequestedFields(PrimaryDatabaseProvider databaseProvider)
    {
        await using var factory = await CreateFactoryAsync(databaseProvider);
        var data = await SeedAsync(factory);
        await using (var db = await factory.CreateSeedContextAsync())
        {
            db.EventRoleAssignments.Add(EventRoleAssignment.Create(PlatformDefaults.DefaultTenantId,
                data.OtherEventId, data.OwnerId, (int)RoleEnum.EventManager,
                EventRoleAssignmentStatus.Active, factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime.AddMinutes(-1), null, data.OtherOwnerId));
            await db.SaveChangesAsync();
        }
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        var destinationAuthority = await scope.ServiceProvider.GetRequiredService<IEventAuthoritySnapshotService>()
            .GetForUserAndEventsAsync(PlatformDefaults.DefaultTenantId, data.OwnerId, [data.OtherEventId],
                factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime, TestContext.Current!.Execution.CancellationToken);
        await Assert.That(destinationAuthority.Events[data.OtherEventId].IsManager).IsTrue();
        await Assert.That(destinationAuthority.Events[data.OtherEventId].PermissionCodes).Contains(PermissionCodes.EventUpdate);
        var original = await Send(scope, new GetEventTagsDetailsRequest(data.AssignmentId));
        var cache = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Caching.Hybrid.HybridCache>();
        var sourceKey = $"event:detail:{PlatformDefaults.DefaultTenantId:D}:{data.EventId:D}";
        var destinationKey = $"event:detail:{PlatformDefaults.DefaultTenantId:D}:{data.OtherEventId:D}";
        var listKey = $"tag-assignment-test:{data.EventId}";
        await cache.SetAsync(sourceKey, "original-source", tags:
            [Explore.Application.Caching.CacheTags.Events, Explore.Application.Caching.CacheTags.EventDetails,
                Explore.Application.Caching.CacheTags.Event(data.EventId)]);
        await cache.SetAsync(destinationKey, "original-destination", tags:
            [Explore.Application.Caching.CacheTags.Events, Explore.Application.Caching.CacheTags.EventDetails,
                Explore.Application.Caching.CacheTags.Event(data.OtherEventId)]);
        await cache.SetAsync(listKey, "original-list", tags:
            [Explore.Application.Caching.CacheTags.EventListByTenant(PlatformDefaults.DefaultTenantId)]);
        var result = await Send(scope, Move(original, data.OtherEventId, data.SecondTagId));
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(await cache.GetOrCreateAsync(sourceKey, _ => ValueTask.FromResult("refreshed"))).IsEqualTo("refreshed");
        await Assert.That(await cache.GetOrCreateAsync(destinationKey, _ => ValueTask.FromResult("refreshed"))).IsEqualTo("refreshed");
        await Assert.That(await cache.GetOrCreateAsync(listKey, _ => ValueTask.FromResult("refreshed"), tags:
            [Explore.Application.Caching.CacheTags.EventListByTenant(PlatformDefaults.DefaultTenantId)])).IsEqualTo("refreshed");
        var updated = await Send(scope, new GetEventTagsDetailsRequest(original.Id));
        await Assert.That(updated.EventId).IsEqualTo(data.OtherEventId);
        await Assert.That(updated.TagId).IsEqualTo(data.SecondTagId);
        await Assert.That(updated.TenantId).IsEqualTo(PlatformDefaults.DefaultTenantId);
        await Assert.That(updated.ConcurrencyStamp).IsNotEqualTo(original.ConcurrencyStamp);
        await Assert.That(original.EventId).IsEqualTo(data.EventId);
        await Assert.That((await ListAsync(factory)).Any(row => row.EventId == data.EventId)).IsFalse();
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql)]
    [Arguments(PrimaryDatabaseProvider.Sqlite)]
    public async Task MissingForeignAndWrongOwnerAssignments_FailClosedWithoutMutation(PrimaryDatabaseProvider databaseProvider)
    {
        await using var factory = await CreateFactoryAsync(databaseProvider);
        var data = await SeedAsync(factory);
        var before = await ListAsync(factory);
        var foreignBefore = await ListAsync(factory, data.ForeignTenantId);
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        foreach (var id in new[] { Guid.CreateVersion7(), data.ForeignAssignmentId, data.OtherAssignmentId })
        {
            await Assert.That(async () => await Send(scope, new DeleteEventTagsCommand { Id = id }))
                .Throws<AuthorizationException>();
            await Assert.That(async () => await Send(scope, new UpdateEventTagsCommand
            {
                EventTagId = id,
                EventId = data.EventId,
                TenantId = PlatformDefaults.DefaultTenantId,
                EventTagsDto = new() { Tag = new() { TagId = data.SecondTagId } }
            })).Throws<AuthorizationException>();
        }
        await Assert.That(await Send(scope, new GetEventTagsDetailsRequest(data.ForeignAssignmentId))).IsNull();
        using (var member = factory.Services.CreateScope())
        {
            await factory.AuthenticateScopeAsync(member, data.MemberId);
            await Assert.That(async () => await Send(member, Create(data.EventId, data.SecondTagId)))
                .Throws<AuthorizationException>();
        }
        await Assert.That(await ListAsync(factory)).IsEquivalentTo(before);
        await Assert.That(await ListAsync(factory, data.ForeignTenantId)).IsEquivalentTo(foreignBefore);
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql, false)]
    [Arguments(PrimaryDatabaseProvider.PostgreSql, true)]
    [Arguments(PrimaryDatabaseProvider.Sqlite, false)]
    [Arguments(PrimaryDatabaseProvider.Sqlite, true)]
    public async Task DestinationDenialAndOutage_PrecedeTrackedMutationAndCacheEviction(PrimaryDatabaseProvider databaseProvider, bool unavailable)
    {
        Guid destinationId = Guid.Empty;
        AuthorizationRequest? observed = null;
        var provider = Substitute.For<IAuthorizationProvider>();
        provider.AuthorizeAsync(Arg.Any<AuthorizationRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<AuthorizationRequest>();
            ArgumentNullException.ThrowIfNull(request);
            if (request.ResourceId != destinationId.ToString())
                return AuthorizationDecision.Allow(AuthorizationProviderMetadata.Cerbos);
            observed = request;
            return AuthorizationDecision.Deny(AuthorizationProviderMetadata.Cerbos,
                unavailable ? AuthorizationDecisionReasonCodes.ProviderUnavailable : AuthorizationDecisionReasonCodes.Denied);
        });
        await using var factory = await CreateFactoryAsync(databaseProvider, provider);
        var data = await SeedAsync(factory);
        destinationId = data.OtherEventId;
        var before = await ListAsync(factory);
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        var original = await Send(scope, new GetEventTagsDetailsRequest(data.AssignmentId));
        var cache = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Caching.Hybrid.HybridCache>();
        var key = $"event:detail:{PlatformDefaults.DefaultTenantId:D}:{data.EventId:D}";
        await cache.SetAsync(key, "original", tags:
            [Explore.Application.Caching.CacheTags.Events, Explore.Application.Caching.CacheTags.EventDetails,
                Explore.Application.Caching.CacheTags.Event(data.EventId)]);
        Func<Task> move = async () => { await Send(scope, Move(original, destinationId, data.SecondTagId)); };
        if (unavailable)
            await Assert.That(move).Throws<AuthorizationProviderUnavailableException>();
        else
            await Assert.That(move).Throws<AuthorizationException>();
        await Assert.That(await Send(scope, new GetEventTagsDetailsRequest(original.Id))).IsEqualTo(original);
        await Assert.That(await ListAsync(factory)).IsEquivalentTo(before);
        await Assert.That(await cache.GetOrCreateAsync(key, _ => ValueTask.FromResult("evicted"))).IsEqualTo("original");
        await Assert.That(observed).IsNotNull();
        await Assert.That(observed!.ResourceKind).IsEqualTo(ResourceKinds.Event);
        await Assert.That(observed.Action).IsEqualTo(AuthorizationActions.Update);
        var facts = (EventAuthorizationFacts)observed.Facts!;
        await Assert.That(facts.EventId).IsEqualTo(destinationId);
        await Assert.That(facts.TenantId).IsEqualTo(PlatformDefaults.DefaultTenantId);
        await Assert.That(facts.UserId).IsEqualTo(data.OtherOwnerId);
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql, false)]
    [Arguments(PrimaryDatabaseProvider.PostgreSql, true)]
    [Arguments(PrimaryDatabaseProvider.Sqlite, false)]
    [Arguments(PrimaryDatabaseProvider.Sqlite, true)]
    public async Task SourceDenialAndOutage_BlockEveryWriteWithUnchangedTrackedAndFreshState(PrimaryDatabaseProvider databaseProvider, bool unavailable)
    {
        var provider = Substitute.For<IAuthorizationProvider>();
        provider.AuthorizeAsync(Arg.Any<AuthorizationRequest>(), Arg.Any<CancellationToken>())
            .Returns(AuthorizationDecision.Deny(AuthorizationProviderMetadata.Cerbos,
                unavailable ? AuthorizationDecisionReasonCodes.ProviderUnavailable : AuthorizationDecisionReasonCodes.Denied));
        await using var factory = await CreateFactoryAsync(databaseProvider, provider);
        var data = await SeedAsync(factory);
        var before = await ListAsync(factory);
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        var original = await Send(scope, new GetEventTagsDetailsRequest(data.AssignmentId));
        Func<Task>[] writes =
        [
            async () => { await Send(scope, Create(data.EventId, data.SecondTagId)); },
            async () => { await Send(scope, Move(original, data.OtherEventId, data.SecondTagId)); },
            async () => { await Send(scope, new DeleteEventTagsCommand { Id = original.Id }); }
        ];
        foreach (var write in writes)
        {
            if (unavailable)
                await Assert.That(write).Throws<AuthorizationProviderUnavailableException>();
            else
                await Assert.That(write).Throws<AuthorizationException>();
            await Assert.That(await Send(scope, new GetEventTagsDetailsRequest(original.Id))).IsEqualTo(original);
        }
        await Assert.That(await ListAsync(factory)).IsEquivalentTo(before);
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql)]
    [Arguments(PrimaryDatabaseProvider.Sqlite)]
    public async Task ValidationConcurrencyTenantAndRelationshipReads_RemainIntact(PrimaryDatabaseProvider databaseProvider)
    {
        await using var factory = await CreateFactoryAsync(databaseProvider);
        var data = await SeedAsync(factory);
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        var created = await Send(scope, Create(data.EventId, data.SecondTagId) with
        { EventTagsDto = new() { EventId = data.EventId, TagId = data.SecondTagId, TenantId = data.ForeignTenantId } });
        await Assert.That(created.IsSuccess).IsTrue();
        var original = await Send(scope, new GetEventTagsDetailsRequest(created.Id));
        await Assert.That(original.TenantId).IsEqualTo(PlatformDefaults.DefaultTenantId);
        await Assert.That((await Send(scope, Create(data.EventId, data.SecondTagId))).IsSuccess).IsFalse();
        await Assert.That((await Send(scope, Create(data.EventId, data.ForeignTagId))).IsSuccess).IsFalse();
        var empty = Move(original, data.EventId, data.SecondTagId) with { EventTagsDto = new() };
        await Assert.That((await Send(scope, empty)).IsSuccess).IsFalse();
        await Assert.That((await Send(scope, Move(original, data.ForeignEventId, data.SecondTagId))).IsSuccess).IsFalse();
        await Assert.That((await Send(scope, Move(original, data.EventId, data.ForeignTagId))).IsSuccess).IsFalse();
        await Assert.That((await Send(scope, Move(original, data.EventId, Guid.CreateVersion7()))).IsSuccess).IsFalse();
        await Assert.That((await Send(scope, Move(original, data.EventId, data.TagId))).IsSuccess).IsFalse();
        await Assert.That(await Send(scope, new GetEventTagsDetailsRequest(original.Id))).IsEqualTo(original);
        await Assert.That(async () => await Send(scope, Move(original, data.EventId, data.SecondTagId) with
        { ExpectedConcurrencyStamp = Guid.CreateVersion7() })).Throws<ConcurrencyConflictException>();
        var changed = await Send(scope, Move(original, data.EventId, data.SecondTagId) with
        { EventId = data.ForeignEventId, TenantId = data.ForeignTenantId });
        await Assert.That(changed.IsSuccess).IsTrue();
        await Assert.That((await Send(scope, new GetEventTagsDetailsRequest(original.Id))).ConcurrencyStamp)
            .IsNotEqualTo(original.ConcurrencyStamp);

        using var readScope = Scope(factory);
        var detail = await Send(readScope, new GetEventTagsDetailsRequest(original.Id));
        await Assert.That(detail.EventTitle).IsNull();
        await Assert.That(detail.TagFullName).IsNull();
        await Assert.That(await Send(readScope, new GetEventTagsDetailsRequest(Guid.CreateVersion7()))).IsNull();
        var tags = await Send(readScope, new GetTagsByEventRequest(data.OtherEventId));
        await Assert.That(tags.Select(tag => tag.FullName)).IsEquivalentTo(new[] { "Community" });
        var events = await Send(readScope, new GetEventsByTagRequest(data.TagId));
        await Assert.That(events.Select(item => item.Id)).IsEquivalentTo(new[] { data.EventId, data.OtherEventId });
        await Assert.That(events.Single(item => item.Id == data.OtherEventId).Title).IsEqualTo("Other Event");
        await Assert.That(await Send(readScope, new GetTagsByEventRequest(data.ForeignEventId))).IsEmpty();
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql)]
    [Arguments(PrimaryDatabaseProvider.Sqlite)]
    public async Task PublicTagLookupsOmitAssignmentsOnUnpublishedParents(PrimaryDatabaseProvider provider)
    {
        await using var factory = await CreateFactoryAsync(provider);
        var data = await SeedAsync(factory);
        Guid draftId;
        Guid assignmentId;
        await using (var seed = await factory.CreateSeedContextAsync(PlatformDefaults.DefaultTenantId))
        {
            var parent = await seed.Events.SingleAsync(parentEvent => parentEvent.Id == data.EventId);
            var draft = new EventBuilder().WithTitle("Unpublished tag parent").WithStatus(EventStatusEnum.Draft)
                .WithTenantId(parent.TenantId).WithActorId(parent.ActorId).Build();
            var assignment = Assignment(draft.Id, data.TagId, parent.TenantId);
            seed.AddRange(draft, assignment);
            await seed.SaveChangesAsync();
            draftId = draft.Id;
            assignmentId = assignment.Id;
        }
        using var scope = Scope(factory);
        await Assert.That(await Send(scope, new GetEventTagsDetailsRequest(assignmentId))).IsNull();
        await Assert.That((await ListAsync(factory)).Select(row => row.Id)).IsEquivalentTo(
            new[] { data.AssignmentId, data.OtherAssignmentId });
        await Assert.That(await Send(scope, new GetTagsByEventRequest(draftId))).IsEmpty();
        await Assert.That((await Send(scope, new GetEventsByTagRequest(data.TagId))).Select(row => row.Id))
            .IsEquivalentTo(new[] { data.EventId, data.OtherEventId });
    }

    [Test]
    public async Task PostgresTagOperationsRetainOriginalAssignmentAndRollbackAndDenyDirectAccess()
    {
        await using var factory = await CreateFactoryAsync(PrimaryDatabaseProvider.PostgreSql);
        var data = await SeedAsync(factory);
        using var scope = factory.Services.CreateScope();
        await factory.AuthenticateScopeAsync(scope, data.OwnerId);
        var database = scope.ServiceProvider.GetRequiredService<ExploreDbContext>();
        var assignments = scope.ServiceProvider.GetRequiredService<IEventTagsRepository>();
        var token = TestContext.Current!.Execution.CancellationToken;
        var original = (await assignments.FindForMutationAsync(data.AssignmentId, token))!;
        var tenant = PlatformDefaults.DefaultTenantId;
        var before = await RevisionAsync(tenant);
        var foreignBefore = await RevisionAsync(data.ForeignTenantId);
        await Assert.ThrowsAsync<OperationCanceledException>(() => assignments.ExecuteMutationAsync<bool>(async inner =>
        {
            original.TagId = data.SecondTagId;
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
                assignments.UpdateAssignmentAsync(original, data.OtherEventId, inner));
            await assignments.UpdateAssignmentAsync(original, data.EventId, inner);
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
                assignments.UpdateAssignmentAsync(original, data.EventId, inner));
            var changed = (await assignments.FindForMutationAsync(data.AssignmentId, inner))!;
            await Assert.That(changed.TagId).IsEqualTo(data.SecondTagId);
            await Assert.That(changed.ConcurrencyStamp).IsNotEqualTo(original.ConcurrencyStamp);
            throw new OperationCanceledException(inner);
        }, token));
        await Assert.That(await RevisionAsync(tenant)).IsEqualTo(before);
        var restored = (await assignments.FindForMutationAsync(data.AssignmentId, token))!;
        await Assert.That(restored.TagId).IsEqualTo(data.TagId);
        await Assert.That(restored.ConcurrencyStamp).IsEqualTo(original.ConcurrencyStamp);
        restored.TagId = data.ForeignTagId;
        var foreign = await Assert.ThrowsAsync<InvalidOperationException>(() => assignments.ExecuteMutationAsync(async transactionToken =>
        {
            await assignments.UpdateAssignmentAsync(restored, data.EventId, transactionToken);
            return true;
        }, token));
        await Assert.That(foreign!.Message).IsEqualTo("tracked_tenant_authority_mismatch");
        // A set-based update bypasses tracked validation, exercising each physical
        // composite foreign key independently on a fresh fixture connection.
        foreach (var (targetEventId, targetTagId) in new[] { (data.EventId, data.ForeignTagId), (data.ForeignEventId, data.SecondTagId) })
        {
            await using var independentWriter = await factory.CreateSeedContextAsync(tenant);
            var rejected = await Assert.ThrowsAsync<PostgresException>(() => independentWriter.EventTags
                .Where(assignment => assignment.TenantId == tenant && assignment.Id == data.AssignmentId)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(assignment => assignment.EventId, targetEventId)
                    .SetProperty(assignment => assignment.TagId, targetTagId), token));
            await Assert.That(rejected!.SqlState).IsEqualTo(PostgresErrorCodes.ForeignKeyViolation);
        }
        await Assert.That(await RevisionAsync(tenant)).IsEqualTo(before);
        var runtimeAssignments = database.EventTags.Where(assignment => assignment.Id == data.AssignmentId);
        await RequireRuntimeDenialAsync(() => runtimeAssignments.AsNoTracking().AnyAsync(token));
        await RequireRuntimeDenialAsync(() => runtimeAssignments.ExecuteUpdateAsync(update => update
            .SetProperty(assignment => assignment.TagId, data.SecondTagId)
            .SetProperty(assignment => assignment.UpdatedBy, data.OwnerId), token));
        await RequireRuntimeDenialAsync(() => runtimeAssignments.ExecuteDeleteAsync(token));
        // Runtime already advances discovery for its own tenant. It cannot reassign rows or advance another tenant.
        var revisions = database.Set<EventDiscoveryRevision>();
        await RequireRuntimeDenialAsync(() => revisions.Where(revision => revision.TenantId == tenant)
            .ExecuteUpdateAsync(update => update.SetProperty(revision => revision.TenantId, tenant), token));
        int foreignUpdates = await revisions.Where(revision => revision.TenantId == data.ForeignTenantId)
            .ExecuteUpdateAsync(update => update.SetProperty(
                revision => revision.DisclosureEpoch, revision => revision.DisclosureEpoch + 1), token);
        await Assert.That(foreignUpdates).IsEqualTo(0);
        await Assert.That(await RevisionAsync(data.ForeignTenantId)).IsEqualTo(foreignBefore);
        await Assert.That(await RevisionAsync(tenant)).IsEqualTo(before);

        static async Task RequireRuntimeDenialAsync(Func<Task> attemptedAccess)
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(attemptedAccess);
            await Assert.That(denied!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
        }

        var request = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext!;
        var originalPrincipal = request.User;
        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => assignments.ExecuteMutationAsync(async transactionToken =>
            {
                restored.TagId = data.SecondTagId;
                await assignments.UpdateAssignmentAsync(restored, data.EventId, transactionToken);
                request.User = new System.Security.Claims.ClaimsPrincipal(originalPrincipal);
                return true;
            }, token));
        }
        finally
        {
            request.User = originalPrincipal;
        }
        var afterSubstitution = await assignments.FindForMutationAsync(data.AssignmentId, token);
        await Assert.That(afterSubstitution!.ConcurrencyStamp).IsEqualTo(original.ConcurrencyStamp);
        await Assert.That(await RevisionAsync(tenant)).IsEqualTo(before);
        await Assert.That((await Send(scope, Create(data.EventId, data.SecondTagId))).IsSuccess).IsTrue();
        await Assert.That(await RevisionAsync(tenant)).IsEqualTo(before + 1);
        await Assert.That(await RevisionAsync(data.ForeignTenantId)).IsEqualTo(foreignBefore);

        async Task<long> RevisionAsync(Guid tenantId)
        {
            await using var reader = await factory.CreateSeedContextAsync(tenantId);
            return await reader.Set<EventDiscoveryRevision>().AsNoTracking()
                .Where(item => item.TenantId == tenantId).Select(item => item.DisclosureEpoch).SingleOrDefaultAsync(token);
        }
    }

    [Test]
    public async Task Sqlite_EnforcesUniquenessAndBothTenantCompositeForeignKeys()
    {
        await using var factory = await CreateFactoryAsync(PrimaryDatabaseProvider.Sqlite);
        var data = await SeedAsync(factory);
        var before = await ListAsync(factory);
        var token = TestContext.Current!.Execution.CancellationToken;
        const int uniqueConstraint = 2067;
        const int foreignKeyConstraint = 787;
        await using (var duplicate = await factory.CreateSeedContextAsync(PlatformDefaults.DefaultTenantId))
        {
            duplicate.EventTags.Add(Assignment(data.EventId, data.TagId, PlatformDefaults.DefaultTenantId));
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync(token));
            await Assert.That(failure!.GetBaseException() is SqliteException { SqliteExtendedErrorCode: uniqueConstraint }).IsTrue();
        }

        (Guid EventId, Guid TagId)[] foreign =
        [
            (data.EventId, data.ForeignTagId),
            (data.ForeignEventId, data.TagId)
        ];
        foreach (var pair in foreign)
        {
            await using var db = await factory.CreateSeedContextAsync(PlatformDefaults.DefaultTenantId);
            db.EventTags.Add(Assignment(pair.EventId, pair.TagId, PlatformDefaults.DefaultTenantId));
            var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(token));
            await Assert.That(rejected!.Message).IsEqualTo("tracked_tenant_authority_mismatch");

            // The tracked guard rejects this before SQL. Exercise the database constraint
            // independently on the original tenant's persisted assignment.
            await using var writer = await factory.CreateSeedContextAsync(PlatformDefaults.DefaultTenantId);
            var failure = await Assert.ThrowsAsync<SqliteException>(() => writer.EventTags
                .Where(row => row.Id == data.AssignmentId && row.TenantId == PlatformDefaults.DefaultTenantId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.EventId, pair.EventId)
                    .SetProperty(row => row.TagId, pair.TagId), token));
            await Assert.That(failure!.SqliteExtendedErrorCode).IsEqualTo(foreignKeyConstraint);
        }
        await Assert.That(await ListAsync(factory)).IsEquivalentTo(before);
    }

    private static async Task<BaseCommandResponse<Guid>> Send(IServiceScope scope, CreateEventTagsCommand request)
    {
        var port = scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateEventTagsCommand, BaseCommandResponse<Guid>>>();
        await Assert.That(port).IsTypeOf<AuthorizationCommandHandlerDecorator<CreateEventTagsCommand, BaseCommandResponse<Guid>>>();
        return await port.ExecuteAsync(request, default);
    }

    private static async Task<BaseCommandResponse<Guid>> Send(IServiceScope scope, UpdateEventTagsCommand request)
    {
        var port = scope.ServiceProvider.GetRequiredService<ICommandHandler<UpdateEventTagsCommand, BaseCommandResponse<Guid>>>();
        await Assert.That(port).IsTypeOf<AuthorizationCommandHandlerDecorator<UpdateEventTagsCommand, BaseCommandResponse<Guid>>>();
        return await port.ExecuteAsync(request, default);
    }

    private static async Task<bool> Send(IServiceScope scope, DeleteEventTagsCommand request)
    {
        var port = scope.ServiceProvider.GetRequiredService<ICommandHandler<DeleteEventTagsCommand, bool>>();
        await Assert.That(port).IsTypeOf<AuthorizationCommandHandlerDecorator<DeleteEventTagsCommand, bool>>();
        return await port.ExecuteAsync(request, default);
    }

    private static async Task<EventTagsDto> Send(IServiceScope scope, GetEventTagsDetailsRequest request)
    {
        var port = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetEventTagsDetailsRequest, EventTagsDto>>();
        await Assert.That(port).IsTypeOf<AuthorizationQueryHandlerDecorator<GetEventTagsDetailsRequest, EventTagsDto>>();
        return await port.QueryAsync(request, default);
    }

    private static async Task<List<EventTagsListDto>> Send(IServiceScope scope, GetEventTagsListRequest request)
    {
        var port = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetEventTagsListRequest, List<EventTagsListDto>>>();
        await Assert.That(port).IsTypeOf<AuthorizationQueryHandlerDecorator<GetEventTagsListRequest, List<EventTagsListDto>>>();
        return await port.QueryAsync(request, default);
    }

    private static async Task<List<TagListDto>> Send(IServiceScope scope, GetTagsByEventRequest request)
    {
        var port = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetTagsByEventRequest, List<TagListDto>>>();
        await Assert.That(port).IsTypeOf<AuthorizationQueryHandlerDecorator<GetTagsByEventRequest, List<TagListDto>>>();
        return await port.QueryAsync(request, default);
    }

    private static async Task<List<EventListDto>> Send(IServiceScope scope, GetEventsByTagRequest request)
    {
        var port = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetEventsByTagRequest, List<EventListDto>>>();
        await Assert.That(port).IsTypeOf<AuthorizationQueryHandlerDecorator<GetEventsByTagRequest, List<EventListDto>>>();
        return await port.QueryAsync(request, default);
    }

    private static CreateEventTagsCommand Create(Guid eventId, Guid tagId) => new()
    { EventTagsDto = new() { EventId = eventId, TagId = tagId } };

    private static UpdateEventTagsCommand Move(EventTagsDto row, Guid eventId, Guid tagId) => new()
    {
        EventTagId = row.Id,
        EventId = row.EventId,
        TenantId = row.TenantId,
        ExpectedConcurrencyStamp = row.ConcurrencyStamp,
        EventTagsDto = new() { Event = new() { EventId = eventId }, Tag = new() { TagId = tagId } }
    };

    private static IServiceScope Scope(SignedHumanWebApplicationFactory factory, Guid? tenantId = null)
    {
        var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextAccessor>().SetTenant(tenantId ?? PlatformDefaults.DefaultTenantId);
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider
        };
        return scope;
    }

    private static async Task<List<EventTagsListDto>> ListAsync(SignedHumanWebApplicationFactory factory, Guid? tenantId = null)
    {
        using var scope = Scope(factory, tenantId: tenantId);
        return await Send(scope, new GetEventTagsListRequest());
    }

    private static EventTags Assignment(Guid eventId, Guid tagId, Guid tenantId) => new()
    {
        Id = Guid.CreateVersion7(),
        ConcurrencyStamp = Guid.CreateVersion7(),
        EventId = eventId,
        TagId = tagId,
        TenantId = tenantId,
        Event = null!,
        Tag = null!,
        Tenant = null!
    };

    private async Task<SignedHumanWebApplicationFactory> CreateFactoryAsync(
        PrimaryDatabaseProvider provider, IAuthorizationProvider? authorization = null)
    {
        if (provider is not (PrimaryDatabaseProvider.PostgreSql or PrimaryDatabaseProvider.Sqlite))
            throw new ArgumentOutOfRangeException(nameof(provider));
        if (provider == PrimaryDatabaseProvider.PostgreSql)
            await postgres.ResetAsync();
        return new SignedHumanWebApplicationFactory(provider == PrimaryDatabaseProvider.PostgreSql ? postgres : null)
        {
            AdditionalConfiguration =
            {
                ["Authorization:Provider"] = "local",
                ["Testing:DisableDeploymentModeCache"] = "true"
            },
            AuthorizationProviderOverride = authorization
        };
    }

    private static async Task<SeedData> SeedAsync(SignedHumanWebApplicationFactory factory)
    {
        await using var db = await factory.CreateSeedContextAsync();
        var tenant = new TenantBuilder().WithId(PlatformDefaults.DefaultTenantId).WithSlug("event-tags").Build();
        var foreignTenant = new TenantBuilder().WithSlug("foreign-event-tags").Build();
        var owner = new UserBuilder().WithEmail($"tag-owner-{Guid.CreateVersion7():N}@example.test").Build();
        var member = new UserBuilder().WithEmail($"tag-member-{Guid.CreateVersion7():N}@example.test").Build();
        var otherOwner = new UserBuilder().WithEmail($"tag-other-{Guid.CreateVersion7():N}@example.test").Build();
        var ownerActor = new ActorBuilder().WithUserId(owner.Id).WithDisplayName("Owner").Build();
        var otherActor = new ActorBuilder().WithUserId(otherOwner.Id).WithDisplayName("Other owner").Build();
        var local = new EventBuilder().WithStatus(EventStatusEnum.Published).WithTitle("Owned Event").WithTenantId(tenant.Id).WithActorId(ownerActor.Id).Build();
        local.Actor = ownerActor;
        local.Tenant = tenant;
        var other = new EventBuilder().WithStatus(EventStatusEnum.Published).WithTitle("Other Event").WithTenantId(tenant.Id).WithActorId(otherActor.Id).Build();
        other.Actor = otherActor;
        other.Tenant = tenant;
        var foreign = new EventBuilder().WithStatus(EventStatusEnum.Published).WithTitle("Foreign Event").WithTenantId(foreignTenant.Id).WithActorId(ownerActor.Id).Build();
        foreign.Actor = ownerActor;
        foreign.Tenant = foreignTenant;
        var tag = new Tag { Id = Guid.CreateVersion7(), FullName = "Community", MasterCode = "COMMUNITY", TenantId = tenant.Id, Tenant = tenant };
        var secondTag = new Tag { Id = Guid.CreateVersion7(), FullName = "Workshop", MasterCode = "WORKSHOP", TenantId = tenant.Id, Tenant = tenant };
        var foreignTag = new Tag { Id = Guid.CreateVersion7(), FullName = "Foreign", MasterCode = "FOREIGN", TenantId = foreignTenant.Id, Tenant = foreignTenant };
        factory.BindAccounts(db, owner.Id, member.Id, otherOwner.Id);
        var memberActor = new ActorBuilder().WithUserId(member.Id).WithDisplayName("Member").Build();
        db.AddRange(memberActor, Membership(tenant, owner, ownerActor), Membership(tenant, otherOwner, otherActor),
            Membership(tenant, member, memberActor), Membership(foreignTenant, owner, ownerActor));
        db.AddRange(tenant, foreignTenant, owner, member, otherOwner, ownerActor, otherActor,
            local, other, foreign, tag, secondTag, foreignTag);
        var assignment = Assignment(local.Id, tag.Id, tenant.Id);
        var otherAssignment = Assignment(other.Id, tag.Id, tenant.Id);
        var foreignAssignment = Assignment(foreign.Id, foreignTag.Id, foreignTenant.Id);
        db.EventTags.AddRange(assignment, otherAssignment, foreignAssignment);
        db.EventRoleAssignments.Add(EventRoleAssignment.Create(tenant.Id, local.Id, owner.Id,
            (int)RoleEnum.EventOwner, EventRoleAssignmentStatus.Active, factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime.AddMinutes(-1), null, owner.Id));
        await db.SaveChangesAsync();
        return new(owner.Id, member.Id, otherOwner.Id, local.Id, other.Id, foreign.Id, foreignTenant.Id,
            tag.Id, secondTag.Id, foreignTag.Id, assignment.Id, otherAssignment.Id, foreignAssignment.Id);
    }

    private static TenantUser Membership(Tenant tenant, User user, Actor actor) => new()
    {
        Id = Guid.CreateVersion7(),
        TenantId = tenant.Id,
        Tenant = tenant,
        UserId = user.Id,
        User = user,
        ActorId = actor.Id,
        Actor = actor,
        StatusId = (int)TenantUserStatusEnum.Active
    };

    private sealed record SeedData(Guid OwnerId, Guid MemberId, Guid OtherOwnerId, Guid EventId, Guid OtherEventId,
        Guid ForeignEventId, Guid ForeignTenantId, Guid TagId, Guid SecondTagId, Guid ForeignTagId,
        Guid AssignmentId, Guid OtherAssignmentId, Guid ForeignAssignmentId);
}
