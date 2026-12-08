using System.Security.Cryptography;
using System.Data.Common;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.EventResource;
using Explore.Application.Features.StorageObjects.Requests.Commands;
using Explore.Application.Models.Storage;
using Explore.Application.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.ValueObjects;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;

namespace Event.Persistence.IntegrationTests;

internal static class EventResourceFileProviderContractAssertions
{
    private static readonly DateTime Now = new(2040, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] Pdf = "%PDF-1.7\nprovider contract\n%%EOF"u8.ToArray();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static async Task AssertOverlappingQuotaReservationsAsync(PrimaryDatabaseProviderBehaviorFixture fixture)
    {
        await fixture.PrepareAsync();
        await AssertOverlappingQuotaReservationsAsync(
            interceptors => fixture.CreateSystemContext(interceptors),
            (tenantId, interceptors) => fixture.CreateTenantContext(tenantId, interceptors));
    }

    internal static async Task AssertOverlappingQuotaReservationsAsync(
        Func<IInterceptor[], ExploreDbContext> create,
        Func<Guid, IInterceptor[], ExploreDbContext> createTenant)
    {
        await using var privacy = await global::Event.Persistence.IntegrationTests.Moderation.ModerationNoticePrivacyFixture.CreateAsync();
        Func<ExploreDbContext> contextFactory = () => create([]);
        UploadSeed seed = await SeedUploadAsync(contextFactory);
        long existingBytes;
        await using (var snapshot = contextFactory())
            existingBytes = await snapshot.StorageObjects.Where(row =>
                row.TenantId == seed.TenantId && row.Provider == StorageProviders.Local).SumAsync(row => row.Size);
        await using (var accounting = createTenant(seed.TenantId, []))
        {
            await new EfCoreUnitOfWork(accounting).ExecuteSerializableAsync(async token =>
            {
                var counter = await new StorageUsageCounterRepository(accounting).RecalculateScopeAsync(
                    seed.TenantId, StorageProviders.Local, Now, token);
                await accounting.SaveChangesAsync(token);
                await Assert.That(counter.UsedBytes).IsEqualTo(existingBytes);
                return true;
            }, CancellationToken.None);
        }
        long quota = existingBytes + Pdf.Length;
        var reserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenderAuthorized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseContender = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenderEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var boundary = new ReservationTransactionBoundary(contenderEntered);
        using var deadline = new CancellationTokenSource(Timeout);
        await using var firstContext = createTenant(seed.TenantId, []);
        await using var secondContext = createTenant(seed.TenantId, [boundary]);
        var firstWorkflow = UploadWorkflow(firstContext, contextFactory, seed, privacy, quotaBytes: quota,
            beforeCapture: async token =>
            {
                reserved.TrySetResult();
                await release.Task.WaitAsync(token);
            });
        var secondWorkflow = UploadWorkflow(secondContext, contextFactory, seed, privacy, quotaBytes: quota,
            beforePolicy: async token =>
            {
                contenderAuthorized.TrySetResult();
                await releaseContender.Task.WaitAsync(token);
            });
        // SQLite's async transaction API can block synchronously while acquiring its
        // write lock. A separate execution thread lets the coordinator release the
        // first transaction after observing the exact second reservation attempt.
        var second = Task.Run(() => secondWorkflow.ReserveAsync(seed.ResourceId, Intent(seed.Version), deadline.Token));
        Task<Explore.Application.Responses.BaseCommandResponse<Explore.Application.DTOs.StorageObject.StorageUploadSessionDto>>? first = null;
        try
        {
            await contenderAuthorized.Task.WaitAsync(Timeout, deadline.Token);
            first = firstWorkflow.ReserveAsync(seed.ResourceId, Intent(seed.Version), deadline.Token);
            await reserved.Task.WaitAsync(Timeout, deadline.Token);
            boundary.Armed = true;
            releaseContender.TrySetResult();
            await contenderEntered.Task.WaitAsync(Timeout, deadline.Token);
        }
        finally
        {
            release.TrySetResult();
            releaseContender.TrySetResult();
            if (first is not null) await first.WaitAsync(Timeout);
            await second.WaitAsync(Timeout);
        }
        var winner = await first!.WaitAsync(Timeout, deadline.Token);
        var denied = await second.WaitAsync(Timeout, deadline.Token);
        await Assert.That(winner.IsSuccess).IsTrue();
        await Assert.That(denied.IsSuccess).IsFalse();
        await Assert.That(denied.FailureCode is Explore.Application.Responses.FailureCodes.QuotaExceeded
            or Explore.Application.Responses.FailureCodes.ConcurrencyConflict).IsTrue();
        await using var retryContext = createTenant(seed.TenantId, []);
        var retry = await UploadWorkflow(retryContext, contextFactory, seed, privacy, quotaBytes: quota)
            .ReserveAsync(seed.ResourceId, Intent(seed.Version), deadline.Token);
        await Assert.That(retry.FailureCode).IsEqualTo(Explore.Application.Responses.FailureCodes.QuotaExceeded);
        await using var verification = contextFactory();
        await Assert.That(await verification.StorageUploadSessions.CountAsync(row =>
            row.TenantId == seed.TenantId && row.Status == StorageUploadSessionStates.Reserved)).IsEqualTo(1);
        var counter = await verification.StorageUsageCounters.AsNoTracking().SingleAsync(row =>
            row.TenantId == seed.TenantId && row.Provider == StorageProviders.Local);
        await Assert.That(counter.ReservedBytes).IsEqualTo((long)Pdf.Length);
    }

    public static async Task AssertRevocationPrecedesFinalSnapshotAsync(
        PrimaryDatabaseProviderBehaviorFixture fixture)
    {
        await fixture.PrepareAsync();
        await AssertRevocationPrecedesFinalSnapshotAsync(() => fixture.CreateSystemContext());
    }

    public static async Task AssertFinalReadDoesNotReuseTrackedAuthorityAsync(
        PrimaryDatabaseProviderBehaviorFixture fixture)
    {
        await fixture.PrepareAsync();
        PublishedFile seed = await SeedPublishedFileAsync(
            () => fixture.CreateSystemContext(), EventResourceAudienceKindEnum.Public);
        await SetUnscannedPolicyAsync(() => fixture.CreateSystemContext(), allowed: true);

        await using var read = fixture.CreateSystemContext();
        await using var writer = fixture.CreateSystemContext();
        EventResource trackedResource = await read.EventResources.SingleAsync(row => row.Id == seed.ResourceId);
        var providerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var opened = new TrackingStream(Pdf);
        EventResourceContentService service = ContentService(read, seed, async cancellationToken =>
        {
            providerEntered.TrySetResult();
            await releaseProvider.Task.WaitAsync(cancellationToken);
            return new FileStorageReadResult(opened, "application/pdf", Pdf.Length, null);
        });
        using var deadline = new CancellationTokenSource(Timeout);
        Task<EventResourceAuthorityResult> pending = service.PrepareAsync(
            seed.ResourceId, new DateTimeOffset(Now.AddMinutes(1)), deadline.Token);
        try
        {
            await providerEntered.Task.WaitAsync(Timeout, deadline.Token);
            await Assert.That(read.Database.CurrentTransaction).IsNull();
            EventResource current = await writer.EventResources.SingleAsync(
                row => row.Id == seed.ResourceId, deadline.Token);
            current.Withdraw(current.ConcurrencyStamp, seed.SubjectUserId, Now.AddSeconds(30));
            await writer.SaveChangesAsync(deadline.Token);
        }
        finally
        {
            releaseProvider.TrySetResult();
        }

        await using EventResourceAuthorityResult result = await pending.WaitAsync(Timeout, deadline.Token);
        await Assert.That(trackedResource.PublicationStateId)
            .IsEqualTo((int)EventResourcePublicationStateEnum.Published);
        await Assert.That(result.Outcome).IsEqualTo(EventResourceAuthorityOutcome.NotFound);
        await Assert.That(result.Lease).IsNull();
        await Assert.That(opened.WasDisposed).IsTrue();
    }

    public static async Task AssertAttachmentHasOneOwnerAsync(
        PrimaryDatabaseProviderBehaviorFixture fixture)
    {
        await fixture.PrepareAsync();
        await AssertAttachmentHasOneOwnerAsync(
            () => fixture.CreateSystemContext(), tenantId => fixture.CreateTenantContext(tenantId));
    }

    public static async Task AssertPolicyTighteningDeniesNewAccessAsync(
        PrimaryDatabaseProviderBehaviorFixture fixture)
    {
        await fixture.PrepareAsync();
        await AssertPolicyTighteningDeniesNewAccessAsync(() => fixture.CreateSystemContext());
    }

    internal static async Task AssertRevocationPrecedesFinalSnapshotAsync(
        Func<ExploreDbContext> contextFactory)
    {
        PublishedFile seed = await SeedPublishedFileAsync(contextFactory,
            EventResourceAudienceKindEnum.AuthenticatedTenantMember);
        await SetUnscannedPolicyAsync(contextFactory, allowed: true);

        await using var read = contextFactory();
        await using var writer = contextFactory();
        TenantUser trackedMembership = await read.TenantUsers.SingleAsync(row =>
            row.TenantId == seed.TenantId && row.UserId == seed.SubjectUserId);
        bool independentConnections = !ReferenceEquals(
            read.Database.GetDbConnection(), writer.Database.GetDbConnection());
        var providerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var opened = new TrackingStream(Pdf);
        EventResourceContentService service = ContentService(read, seed, async cancellationToken =>
        {
            providerEntered.TrySetResult();
            await releaseProvider.Task.WaitAsync(cancellationToken);
            return new FileStorageReadResult(opened, "application/pdf", Pdf.Length, null);
        });
        using var deadline = new CancellationTokenSource(Timeout);
        Task<EventResourceAuthorityResult> pending = service.PrepareAsync(
            seed.ResourceId, new DateTimeOffset(Now.AddMinutes(1)), deadline.Token);
        try
        {
            await providerEntered.Task.WaitAsync(Timeout, deadline.Token);
            await Assert.That(read.Database.CurrentTransaction).IsNull();
            TenantUser membership = await writer.TenantUsers.SingleAsync(row =>
                row.TenantId == seed.TenantId && row.UserId == seed.SubjectUserId, deadline.Token);
            membership.StatusId = (int)TenantUserStatusEnum.Suspended;
            await writer.SaveChangesAsync(deadline.Token);
        }
        finally
        {
            releaseProvider.TrySetResult();
        }

        await using EventResourceAuthorityResult result = await pending.WaitAsync(Timeout, deadline.Token);
        await Assert.That(independentConnections).IsTrue();
        await Assert.That(trackedMembership.StatusId).IsEqualTo((int)TenantUserStatusEnum.Active);
        await Assert.That(result.Outcome).IsEqualTo(EventResourceAuthorityOutcome.NotFound);
        await Assert.That(result.Lease).IsNull();
        await Assert.That(opened.WasDisposed).IsTrue();
        await SetUnscannedPolicyAsync(contextFactory, allowed: false);
    }

    internal static async Task AssertAttachmentHasOneOwnerAsync(
        Func<ExploreDbContext> contextFactory, Func<Guid, ExploreDbContext> createTenant)
    {
        await using var privacy = await global::Event.Persistence.IntegrationTests.Moderation.ModerationNoticePrivacyFixture.CreateAsync();
        UploadSeed seed = await SeedUploadAsync(contextFactory);
        Guid firstSessionId;
        Guid secondSessionId;
        long existingBytes;
        long existingObjects;
        await using (ExploreDbContext reserve = createTenant(seed.TenantId))
        {
            var inventory = reserve.StorageObjects.AsNoTracking()
                .Where(row => row.TenantId == seed.TenantId && row.Provider == StorageProviders.Local);
            existingBytes = await inventory.SumAsync(row => row.Size);
            existingObjects = await inventory.LongCountAsync();
            EventResourceUploadTestConsumer workflow = UploadWorkflow(reserve, contextFactory, seed, privacy);
            var firstReservation = await workflow.ReserveAsync(seed.ResourceId, Intent(seed.Version), default);
            if (firstReservation.Id is null)
                throw new InvalidOperationException($"First upload reservation failed: {firstReservation.FailureCode}.");
            firstSessionId = firstReservation.Id.Id;
            var secondReservation = await workflow.ReserveAsync(seed.ResourceId, Intent(seed.Version), default);
            if (secondReservation.Id is null)
                throw new InvalidOperationException($"Second upload reservation failed: {secondReservation.FailureCode}.");
            secondSessionId = secondReservation.Id.Id;
        }

        var firstProviderEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(Timeout);
        await using var firstContext = createTenant(seed.TenantId);
        EventResourceUploadTestConsumer firstWorkflow = UploadWorkflow(firstContext, contextFactory, seed, privacy,
            async cancellationToken =>
            {
                firstProviderEntered.TrySetResult();
                await releaseFirstProvider.Task.WaitAsync(cancellationToken);
            });
        Task<Explore.Application.Responses.BaseCommandResponse<Explore.Application.DTOs.StorageObject.StorageUploadSessionDto>> first =
            FinalizeAsync(firstWorkflow, firstSessionId, deadline.Token);
        await firstProviderEntered.Task.WaitAsync(Timeout, deadline.Token);

        Explore.Application.Responses.BaseCommandResponse<Explore.Application.DTOs.StorageObject.StorageUploadSessionDto> winner;
        await using (ExploreDbContext secondContext = createTenant(seed.TenantId))
            winner = await FinalizeAsync(UploadWorkflow(secondContext, contextFactory, seed, privacy), secondSessionId, deadline.Token);
        releaseFirstProvider.TrySetResult();
        var loser = await first.WaitAsync(Timeout, deadline.Token);

        await Assert.That(winner.IsSuccess).IsTrue();
        await Assert.That(loser.IsSuccess).IsFalse();
        await Assert.That((await FinalizeAsync(firstWorkflow, firstSessionId, deadline.Token)).IsSuccess).IsFalse();
        if (winner.Id?.StorageObjectId is not { } winnerObjectId)
            throw new InvalidOperationException(
                $"Second finalize did not return a storage object (success={winner.IsSuccess}, code={winner.FailureCode}).");

        await using (ExploreDbContext conflictingOwner = contextFactory())
        {
            EventResource secondResource = await conflictingOwner.EventResources.SingleAsync(row => row.Id == seed.SecondResourceId,
                deadline.Token);
            secondResource.SetStoredFile(winnerObjectId, secondResource.ConcurrencyStamp, seed.UserId, Now);
            await Assert.That(() => conflictingOwner.SaveChangesAsync(deadline.Token)).Throws<DbUpdateException>();
        }

        await using ExploreDbContext verify = contextFactory();
        EventResource attached = await verify.EventResources.AsNoTracking()
            .SingleAsync(row => row.Id == seed.ResourceId, deadline.Token);
        await Assert.That(attached.StorageObjectId).IsEqualTo(winner.Id!.StorageObjectId);
        await Assert.That(await verify.EventResources.AsNoTracking()
            .CountAsync(row => row.StorageObjectId == winner.Id.StorageObjectId, deadline.Token)).IsEqualTo(1);
        await Assert.That(await verify.EventResourceAuditEntries.AsNoTracking().CountAsync(row =>
            row.EventResourceId == seed.ResourceId && row.Action == EventResourceAuditAction.ConfigureDelivery,
            deadline.Token)).IsEqualTo(1);
        StorageUsageCounter quota = await verify.StorageUsageCounters.AsNoTracking()
            .SingleAsync(row => row.TenantId == seed.TenantId, deadline.Token);
        await Assert.That(quota.ReservedBytes).IsEqualTo(0);
        await Assert.That(quota.UsedBytes).IsEqualTo(existingBytes + Pdf.Length);
        await Assert.That(quota.ObjectCount).IsEqualTo(existingObjects + 1);
        await Assert.That(await verify.StorageObjects.AsNoTracking().CountAsync(row =>
            row.OwningResourceId == seed.ResourceId && row.LifecycleState == StorageObjectLifecycleStates.Active,
            deadline.Token)).IsEqualTo(1);
        await Assert.That(await verify.StorageObjects.AsNoTracking().CountAsync(row =>
            row.OwningResourceId == seed.ResourceId && row.LifecycleState == StorageObjectLifecycleStates.DeleteRequested,
            deadline.Token)).IsEqualTo(1);
    }

    internal static async Task AssertPolicyTighteningDeniesNewAccessAsync(
        Func<ExploreDbContext> contextFactory)
    {
        PublishedFile seed = await SeedPublishedFileAsync(contextFactory, EventResourceAudienceKindEnum.Public);
        await SetUnscannedPolicyAsync(contextFactory, allowed: true);
        int opens = 0;

        await using (ExploreDbContext acceptedContext = contextFactory())
        {
            EventResourceContentService acceptedService = ContentService(acceptedContext, seed, _ =>
            {
                Interlocked.Increment(ref opens);
                return Task.FromResult(new FileStorageReadResult(
                    new MemoryStream(Pdf), "application/pdf", Pdf.Length, null));
            });
            await using EventResourceAuthorityResult accepted = await acceptedService.PrepareAsync(
                seed.ResourceId, new DateTimeOffset(Now.AddMinutes(1)), default);
            await Assert.That(accepted.Outcome).IsEqualTo(EventResourceAuthorityOutcome.Allowed);
            EventResourceHeaderResult header = await Authority(acceptedContext).CompleteHeadersAsync(accepted.Lease!, default);
            await Assert.That(header.Outcome).IsEqualTo(EventResourceAuthorityOutcome.Allowed);
            await using var prepared = (EventResourcePreparedContent)header.Preparation!;
            StorageObjectContentResult content = prepared.TakeContent();
            await using (content.Content)
                await Assert.That(content.Length).IsEqualTo(Pdf.Length);
        }
        await Assert.That(opens).IsEqualTo(1);

        await SetUnscannedPolicyAsync(contextFactory, allowed: false);
        await using ExploreDbContext deniedContext = contextFactory();
        EventResourceContentService deniedService = ContentService(deniedContext, seed, _ =>
        {
            Interlocked.Increment(ref opens);
            return Task.FromResult(new FileStorageReadResult(
                new MemoryStream(Pdf), "application/pdf", Pdf.Length, null));
        });
        await using EventResourceAuthorityResult denied = await deniedService.PrepareAsync(
            seed.ResourceId, new DateTimeOffset(Now.AddMinutes(1)), default);
        await Assert.That(denied.Outcome).IsNotEqualTo(EventResourceAuthorityOutcome.Allowed);
        await Assert.That(denied.Lease).IsNull();
        await Assert.That(opens).IsEqualTo(1);
    }

    internal static async Task AssertExactBoundVersionAsync(Func<ExploreDbContext> contextFactory, bool mutateDuringOpen,
        bool mutateBinding = false)
    {
        var seed = await SeedPublishedFileAsync(contextFactory, EventResourceAudienceKindEnum.Public);
        await SetUnscannedPolicyAsync(contextFactory, allowed: true);
        Guid objectId;
        await using (var setup = contextFactory())
        {
            objectId = (await setup.EventResources.SingleAsync(value => value.Id == seed.ResourceId)).StorageObjectId!.Value;
            await setup.StorageObjects.Where(value => value.Id == objectId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.ProviderVersionId, "exact-version"));
        }
        using var opened = new TrackingStream(Pdf);
        await using var context = contextFactory();
        var service = ContentService(context, seed, _ => throw new InvalidOperationException("Version-aware open is required."),
            async (input, ct) =>
            {
                // Behavior depends on selecting the bound version, not on invocation counts.
                if (input.ProviderVersionId != "exact-version")
                    return new FileStorageReadResult(new MemoryStream([]), "application/pdf", 0, null, "current-version");
                if (mutateDuringOpen)
                {
                    await using var mutation = contextFactory();
                    if (mutateBinding)
                    {
                        var otherBinding = StorageProviderBinding.Local(Path.GetFullPath("other-storage-target"));
                        mutation.Set<StorageProviderBinding>().Add(otherBinding);
                        await mutation.SaveChangesAsync(ct);
                        await mutation.StorageObjects.Where(value => value.Id == objectId)
                            .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.StorageProviderBindingId, otherBinding.Id), ct);
                    }
                    else
                        await mutation.StorageObjects.Where(value => value.Id == objectId)
                            .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.ProviderVersionId, "new-version"), ct);
                }
                return new FileStorageReadResult(opened, "application/pdf", Pdf.Length, null, "exact-version");
            });
        await using var result = await service.PrepareAsync(seed.ResourceId, new DateTimeOffset(Now.AddMinutes(1)), default);
        if (mutateDuringOpen)
        {
            await Assert.That(result.Lease).IsNull();
            await Assert.That(opened.WasDisposed).IsTrue();
        }
        else
        {
            await Assert.That(result.Outcome).IsEqualTo(EventResourceAuthorityOutcome.Allowed);
            var header = await Authority(context).CompleteHeadersAsync(result.Lease!, default);
            await Assert.That(header.Outcome).IsEqualTo(EventResourceAuthorityOutcome.Allowed);
            await using var preparation = (EventResourcePreparedContent)header.Preparation!;
            var content = preparation.TakeContent();
            await using (content.Content)
            {
                using var buffer = new MemoryStream();
                await content.Content.CopyToAsync(buffer);
                await Assert.That(buffer.ToArray().SequenceEqual(Pdf)).IsTrue();
            }
        }
        await SetUnscannedPolicyAsync(contextFactory, allowed: false);
    }

    private static async Task<PublishedFile> SeedPublishedFileAsync(
        Func<ExploreDbContext> contextFactory, EventResourceAudienceKindEnum audience)
    {
        await using var database = EventResourcePersistenceTests.TestDatabase.CreateProvider(contextFactory);
        var scope = await database.SeedScopeAsync();
        Guid subjectId = Guid.CreateVersion7();
        Guid resourceId = Guid.CreateVersion7();
        Guid storageId = Guid.CreateVersion7();
        string checksum = Convert.ToHexStringLower(SHA256.HashData(Pdf));
        await using ExploreDbContext context = contextFactory();
        Guid publisherId = (await context.Actors.Where(row => row.Id == scope.ActorId)
            .Select(row => row.UserId).SingleAsync())!.Value;
        var subject = new User
        {
            Id = subjectId,
            Pii = new UserPii
            {
                Email = $"provider-contract-{subjectId:N}@example.test",
                FirstName = "Resource",
                LastName = "Reader"
            }
        };
        context.Users.Add(subject);
        context.TenantUsers.AddRange(
            new TenantUser
            {
                Id = Guid.CreateVersion7(),
                TenantId = scope.TenantAId,
                Tenant = null!,
                UserId = publisherId,
                User = null!,
                ActorId = scope.ActorId,
                StatusId = (int)TenantUserStatusEnum.Active,
                CreatedAt = Now
            },
            new TenantUser
            {
                Id = Guid.CreateVersion7(),
                TenantId = scope.TenantAId,
                Tenant = null!,
                UserId = subjectId,
                User = subject,
                StatusId = (int)TenantUserStatusEnum.Active,
                CreatedAt = Now
            });
        var binding = StorageProviderBinding.Local(Path.GetFullPath("provider-contract-storage"));
        context.Set<StorageProviderBinding>().Add(binding);
        var storage = new StorageObject
        {
            StorageProviderBindingId = binding.Id,
            Id = storageId,
            TenantId = scope.TenantAId,
            Tenant = null!,
            FileTypeId = (int)FileTypeEnum.Document,
            FileType = null!,
            Provider = StorageProviders.Local,
            ObjectKey = $"provider-contract/{storageId:N}.pdf",
            FullName = "provider-contract.pdf",
            SafeDisplayName = "provider-contract.pdf",
            Extension = "pdf",
            ContentType = "application/pdf",
            Size = Pdf.Length,
            Sha256Checksum = checksum,
            Purpose = StorageObjectPurposes.EventResource,
            Visibility = StorageObjectVisibilities.PrivateOwner,
            OwningResourceKind = StorageOwningResourceKinds.EventResource,
            OwningResourceId = resourceId,
            LifecycleState = StorageObjectLifecycleStates.Active
        };
        storage.RecordEventResourceInspection(storageId, checksum);
        var parent = await context.Events.SingleAsync(row => row.Id == scope.EventAId);
        if (parent.EventStatusId != (int)EventStatusEnum.Published) parent.Publish(Now);
        parent.VisibilityTypeId = (int)VisibilityTypeEnum.Public;
        EventResource resource = EventResource.CreateDraft(resourceId, scope.TenantAId, scope.EventAId, null,
            new EventResourceMetadata
            {
                Title = "Provider contract material",
                Kind = (EventResourceKindEnum)1,
                DisclosureMode = EventResourceDisclosureModeEnum.EligibleOnly
            }, EventResourceDeliveryTypeEnum.StoredFile, EventResourceAvailability.Create(),
            [EventResourceAudienceRule.Create(scope.TenantAId, scope.EventAId, resourceId, audience)], publisherId, Now);
        resource.SetStoredFile(storageId, resource.ConcurrencyStamp, publisherId, Now);
        resource.Publish(new(scope.TenantAId, scope.EventAId, null, EventStatusEnum.Published,
            false, true, null, false, new(new(Now), new(Now.AddHours(1)), null, null)),
            true, resource.ConcurrencyStamp, publisherId, Now);
        context.AddRange(storage, resource);
        await context.SaveChangesAsync();
        return new(scope.TenantAId, resourceId, subjectId);
    }

    private static async Task<UploadSeed> SeedUploadAsync(Func<ExploreDbContext> contextFactory)
    {
        await using var database = EventResourcePersistenceTests.TestDatabase.CreateProvider(contextFactory);
        var scope = await database.SeedScopeAsync();
        await using ExploreDbContext context = contextFactory();
        Guid userId = (await context.Actors.Where(row => row.Id == scope.ActorId)
            .Select(row => row.UserId).SingleAsync())!.Value;
        (await context.Events.SingleAsync(row => row.Id == scope.EventAId)).OrganizerActorId = scope.ActorId;
        context.TenantUsers.Add(new TenantUser
        {
            Id = Guid.CreateVersion7(),
            TenantId = scope.TenantAId,
            Tenant = null!,
            UserId = userId,
            User = null!,
            ActorId = scope.ActorId,
            StatusId = (int)TenantUserStatusEnum.Active,
            CreatedAt = Now
        });
        EventResource resource = EventResourcePersistenceTests.CreateDraft(scope.TenantAId, scope.EventAId);
        EventResource second = EventResourcePersistenceTests.CreateDraft(scope.TenantAId, scope.EventAId);
        context.EventResources.AddRange(resource, second);
        await context.SaveChangesAsync();
        return new(scope.TenantAId, userId, resource.Id, second.Id, resource.ConcurrencyStamp);
    }

    private static EventResourceUploadTestConsumer UploadWorkflow(ExploreDbContext context,
        Func<ExploreDbContext> contextFactory, UploadSeed seed,
        global::Event.Persistence.IntegrationTests.Moderation.ModerationNoticePrivacyFixture privacy,
        Func<CancellationToken, Task>? beforeWrite = null,
        long quotaBytes = 10_000_000, Func<CancellationToken, Task>? beforeCapture = null,
        Func<CancellationToken, Task>? beforePolicy = null)
    {
        var repository = new EventResourceRepository(context);
        var unit = new EfCoreUnitOfWork(context);
        var governance = Substitute.For<IEventResourceGovernancePolicyReader>();
        governance.ReadAsync(seed.TenantId, Arg.Any<CancellationToken>())
            .Returns(EventResourceGovernancePolicy.Default(long.MaxValue));
        var routes = Substitute.For<IEventResourceProviderSnapshotReader>();
        routes.ReadAsync(seed.TenantId, Arg.Any<CancellationToken>())
            .Returns(new EventResourceProviderSnapshot(EventResourceProviderMode.Local, "", "default"));
        var authorization = Substitute.For<IEventResourceAuthorizationProvider>();
        authorization.CheckAsync(Arg.Any<EventResourceProviderInput>(), Arg.Any<CancellationToken>())
            .Returns(EventResourceProviderDecision.Allow);
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns(seed.TenantId);
        var user = Substitute.For<ICurrentUserService>();
        user.UserId.Returns(seed.UserId);
        user.IsAuthenticated.Returns(true);
        var storagePolicy = Substitute.For<IStoragePolicyResolver>();
        storagePolicy.ResolveAsync(seed.TenantId, Arg.Any<StoragePolicyIntent>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                if (beforePolicy is not null) await beforePolicy(call.ArgAt<CancellationToken>(2));
                return new ResolvedStoragePolicy(seed.TenantId, StorageProviders.Local, 1_000_000, quotaBytes,
                1_000_000, false, true, SettingSource.SystemDefault, SettingSource.SystemDefault,
                SettingSource.SystemDefault);
            });
        var provider = Substitute.For<IFileStorageProvider>();
        provider.Provider.Returns(StorageProviders.Local);
        provider.WriteAsync(Arg.Any<FileStorageWriteInput>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            if (beforeWrite is not null) await beforeWrite(call.ArgAt<CancellationToken>(1));
            FileStorageWriteInput input = call.ArgAt<FileStorageWriteInput>(0);
            using var buffer = new MemoryStream();
            await input.Content.CopyToAsync(buffer, call.ArgAt<CancellationToken>(1));
            byte[] bytes = buffer.ToArray();
            return new FileStorageWriteResult(StorageProviders.Local, input.ObjectKey!, bytes.Length, input.ContentType,
                Convert.ToHexStringLower(SHA256.HashData(bytes)));
        });
        var providers = Substitute.For<IStorageProviderBindingService>();
        providers.CaptureAsync(StorageProviders.Local, seed.TenantId, Arg.Any<CancellationToken>()).Returns(async call =>
        {
            if (beforeCapture is not null) await beforeCapture(call.ArgAt<CancellationToken>(2));
            var binding = StorageProviderBinding.Local(Path.GetFullPath("provider-contract-storage"));
            await context.Set<StorageProviderBinding>().AddAsync(binding);
            return binding;
        });
        providers.ResolveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(provider);
        var authority = new EventResourceAuthorityOrchestrator(unit,
            new EventResourceAuthoritySnapshotReader(repository, new EventAuthoritySnapshotService(context), governance,
                new ExternalApiKeyAuthenticationRepository(new SecurityTestSupport.AdministrativeAuthorityTestFactory(context)),
                Substitute.For<IConfiguredApiKeyResourceAuthorityReader>(),
                new Explore.Persistence.Services.EventResourceModerationSnapshotReader(context,
                    Substitute.For<Explore.Application.Contracts.Persistence.IModerationMachineSubjectBindingRepository>(),
                    global::Event.Persistence.IntegrationTests.Moderation.ModerationRecognitionResourceFixture.Reader(context))),
            routes, authorization, new ContractClock());
        return new(new EventResourceFileUploadWorkflow(repository, new StorageUploadSessionRepository(context), new StorageObjectRepository(context),
            new StorageUsageCounterRepository(context), new PrivacyErasureStateRepository(context), storagePolicy,
            providers, unit, new Explore.Persistence.Services.EventResourceUploadMutationBoundary(context,
                privacy.Authority(context, new ContractClock()), new Explore.Persistence.Services.EventResourceModerationSnapshotReader(context,
                    Substitute.For<Explore.Application.Contracts.Persistence.IModerationMachineSubjectBindingRepository>(),
                    global::Event.Persistence.IntegrationTests.Moderation.ModerationRecognitionResourceFixture.Reader(context)), new ContractClock()),
            new EventResourceStorageLifecycleService(new EventResourceStorageLifecycleRepository(context),
                unit, new ContractClock(), new Explore.Persistence.Services.EventDiscoveryEnrollmentGate(context)),
            authority, tenant, user, Substitute.For<IMachinePrincipalAccessor>(), new ContractClock(),
            new Explore.Persistence.Services.EventDiscoveryEnrollmentGate(context)));
    }

    private static EventResourceContentService ContentService(ExploreDbContext context, PublishedFile seed,
        Func<CancellationToken, Task<FileStorageReadResult>> open,
        Func<FileStorageReadInput, CancellationToken, Task<FileStorageReadResult>>? versionedOpen = null)
    {
        var provider = Substitute.For<IFileStorageProvider>();
        provider.Provider.Returns(StorageProviders.Local);
        provider.OpenReadAsync(Arg.Any<FileStorageReadInput>(), Arg.Any<CancellationToken>())
            .Returns(call => versionedOpen is null ? open(call.ArgAt<CancellationToken>(1))
                : versionedOpen(call.ArgAt<FileStorageReadInput>(0), call.ArgAt<CancellationToken>(1)));
        var providers = Substitute.For<IStorageProviderBindingService>();
        providers.ResolveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(provider);
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns(seed.TenantId);
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(seed.SubjectUserId);
        return new(Authority(context), new EventResourceRepository(context), providers, tenant, user,
            Substitute.For<IMachinePrincipalAccessor>());
    }

    private static EventResourceAuthorityOrchestrator Authority(ExploreDbContext context)
    {
        var unit = new EfCoreUnitOfWork(context);
        var mutationLock = new RelationalSettingMutationLock(context, unit);
        var governance = new EventResourceGovernancePolicyReader(
            SystemSettingRepository.CreateReadOnly(context, mutationLock), TenantSettingRepository.CreateReadOnly(context, mutationLock));
        var routes = Substitute.For<IEventResourceProviderSnapshotReader>();
        routes.ReadAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new EventResourceProviderSnapshot(EventResourceProviderMode.Local, "", "default"));
        var provider = Substitute.For<IEventResourceAuthorizationProvider>();
        provider.CheckAsync(Arg.Any<EventResourceProviderInput>(), Arg.Any<CancellationToken>())
            .Returns(EventResourceProviderDecision.Allow);
        var repository = new EventResourceRepository(context);
        return new(unit, new EventResourceAuthoritySnapshotReader(repository,
            new EventAuthoritySnapshotService(context), governance,
            new ExternalApiKeyAuthenticationRepository(new SecurityTestSupport.AdministrativeAuthorityTestFactory(context)),
            Substitute.For<IConfiguredApiKeyResourceAuthorityReader>(),
            new Explore.Persistence.Services.EventResourceModerationSnapshotReader(context,
                Substitute.For<Explore.Application.Contracts.Persistence.IModerationMachineSubjectBindingRepository>(),
                global::Event.Persistence.IntegrationTests.Moderation.ModerationRecognitionResourceFixture.Reader(context))),
            routes, provider, new ContractClock());
    }

    private static async Task SetUnscannedPolicyAsync(Func<ExploreDbContext> contextFactory, bool allowed)
    {
        await using ExploreDbContext context = contextFactory();
        var unit = new EfCoreUnitOfWork(context);
        var writer = new EventResourceSettingsWriter(context, new RelationalSettingMutationLock(context, unit), unit);
        EventResourceSettingsWriteResult result = await writer.ApplyInternalAsync(
            [new(null, GovernanceSettingKeys.EventResources.AllowUnscannedDocuments,
                EventResourceSettingMutationKind.SetValue, allowed ? "true" : "false")], null);
        await Assert.That(result.Success).IsTrue().Because(result.FailureCode ?? "accepted");
    }

    private static CreateEventResourceUploadSessionDto Intent(Guid version) => new()
    {
        ExpectedVersion = version,
        ExpectedSizeBytes = Pdf.Length,
        ContentType = "application/pdf",
        SafeDisplayName = "provider-contract.pdf",
        Extension = "pdf",
        IdempotencyKey = Guid.CreateVersion7().ToString("N")
    };

    private static async Task<Explore.Application.Responses.BaseCommandResponse<Explore.Application.DTOs.StorageObject.StorageUploadSessionDto>>
        FinalizeAsync(EventResourceUploadTestConsumer workflow, Guid id, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream(Pdf);
        return await workflow.FinalizeAsync(new FinalizeStorageUploadSessionCommand
        {
            UploadSessionId = id,
            Content = content,
            ContentLength = Pdf.Length,
            ContentType = "application/pdf"
        }, cancellationToken);
    }

    private sealed record PublishedFile(Guid TenantId, Guid ResourceId, Guid SubjectUserId);
    private sealed record UploadSeed(Guid TenantId, Guid UserId, Guid ResourceId, Guid SecondResourceId, Guid Version);
    private sealed class ContractClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private sealed class ReservationTransactionBoundary(TaskCompletionSource entered) : DbTransactionInterceptor
    {
        public bool Armed { get; set; }
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (Armed) entered.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class TrackingStream(byte[] content) : MemoryStream(content)
    {
        public bool WasDisposed { get; private set; }
        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }
}

[NotInParallel("PrimaryDatabaseProviderBehaviorContract")]
[ClassDataSource<EventResourceFileUploadTests.Database>(Shared = SharedType.PerClass)]
public sealed class NormalizedSqliteEventResourceFileProviderContractTests(
    EventResourceFileUploadTests.Database database)
{
    [Test]
    public Task OverlappingReservationsCannotExceedTenantQuota() =>
        EventResourceFileProviderContractAssertions.AssertOverlappingQuotaReservationsAsync(
            interceptors => database.CreateContext(interceptors),
            (tenantId, interceptors) => database.CreateTenantContext(tenantId, interceptors));

    [Test]
    public Task EventResourceRevocationPrecedesFinalSnapshot() =>
        EventResourceFileProviderContractAssertions.AssertRevocationPrecedesFinalSnapshotAsync(
            () => database.CreateContext());

    [Test]
    public Task EventResourceAttachmentHasOneOwner() =>
        EventResourceFileProviderContractAssertions.AssertAttachmentHasOneOwnerAsync(
            () => database.CreateContext(), tenantId => database.CreateTenantContext(tenantId));

    [Test]
    public Task EventResourcePolicyTighteningDeniesNewAccess() =>
        EventResourceFileProviderContractAssertions.AssertPolicyTighteningDeniesNewAccessAsync(
            () => database.CreateContext());

    [Test]
    public Task ExactBoundVersionIsOpened() => EventResourceFileProviderContractAssertions.AssertExactBoundVersionAsync(
        () => database.CreateContext(), mutateDuringOpen: false);

    [Test]
    public Task ChangedVersionBeforeFinalAuthorityGateDisposesPreparedContent() =>
        EventResourceFileProviderContractAssertions.AssertExactBoundVersionAsync(
            () => database.CreateContext(), mutateDuringOpen: true);

    [Test]
    public Task ChangedBindingBeforeFinalAuthorityGateDisposesPreparedContent() =>
        EventResourceFileProviderContractAssertions.AssertExactBoundVersionAsync(
            () => database.CreateContext(), mutateDuringOpen: true, mutateBinding: true);
}
