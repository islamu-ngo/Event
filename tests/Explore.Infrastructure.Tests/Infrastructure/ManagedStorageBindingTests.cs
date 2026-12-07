using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using CarpaNet;
using Event.Testing.Persistence;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Secrets;
using Explore.Application.Contracts.Services.Registration;
using Explore.Application.DTOs.StorageObject;
using Explore.Application.Features.Federation.Atproto.Models;
using Explore.Application.Features.StorageObjects.Handlers.Commands;
using Explore.Application.Features.StorageObjects.Requests.Commands;
using Explore.Application.Models.Storage;
using Explore.Application.Services;
using Explore.Application.Telemetry;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Infrastructure.Services.Federation;
using Explore.Infrastructure.Services.Registration.Providers.SubmissionSinks;
using Explore.Infrastructure.Storage;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using Explore.Tests.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Explore.Infrastructure.Tests.Infrastructure;

[NotInParallel("StorageTargetSqlite")]
public sealed class ManagedStorageBindingTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task HistoricalLocalBindingCannotBypassHostedPublicRootExclusion()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        string publicRoot = Directory.CreateDirectory(Path.Combine(env.Root, "wwwroot")).FullName;
        var host = Substitute.For<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        host.ContentRootPath.Returns(env.Root);
        host.WebRootPath.Returns(publicRoot);
        var historical = StorageProviderBinding.Local(publicRoot);
        env.Context.Set<StorageProviderBinding>().Add(historical);
        await env.Context.SaveChangesAsync();
        var service = new StorageProviderBindingService(new StorageProviderBindingRepository(env.Context),
            env.Database.Settings, Substitute.For<IRetainedSecretResolver>(),
            Microsoft.Extensions.Options.Options.Create(new LocalFileStorageOptions
            {
                RootPath = env.OtherRoot,
                CreateRootIfMissing = false
            }), Substitute.For<IS3ClientFactory>(), NullLoggerFactory.Instance, host);
        var persisted = await env.Context.Set<StorageProviderBinding>().AsNoTracking()
            .SingleAsync(row => row.Id == historical.Id);
        await Assert.ThrowsAsync<OptionsValidationException>(() => service.ResolveAsync(persisted.Id, default));
        await Assert.That(Directory.GetFileSystemEntries(publicRoot).Length).IsEqualTo(0);
        var approved = StorageProviderBinding.Local(env.OtherRoot);
        env.Context.Set<StorageProviderBinding>().Add(approved);
        await env.Context.SaveChangesAsync();
        await Assert.That(await service.ResolveAsync(approved.Id, default) is LocalFileStorageProvider).IsTrue();
    }

    internal static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAEElEQVR4nGP8ywACLGCSAQANEQED1LYyQAAAAABJRU5ErkJggg==");

    [Test]
    public async Task GenericReservationFinalizationReadAndDeleteKeepTheReservedRoot()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        var reserve = new CreateStorageUploadSessionCommandHandler(env.Policy, env.Sessions, env.Counters,
            new PrivacyErasureStateRepository(env.Context), env.Database, env.User, env.Unit, env.Metrics, env.Bindings, env.Time);
        var reservation = await reserve.ExecuteAsync(new CreateStorageUploadSessionCommand
        {
            UploadSessionDto = new CreateStorageUploadSessionDto
            {
                ContentType = "image/png",
                ExpectedSizeBytes = Png.Length,
                SafeDisplayName = "image.png",
                Extension = "png",
                Purpose = StorageObjectPurposes.EventImage,
                Visibility = StorageObjectVisibilities.PublicImage,
                IdempotencyKey = Guid.CreateVersion7().ToString("N")
            }
        }, default);
        await Assert.That(reservation.IsSuccess).IsTrue();
        var saved = await env.Sessions.GetForAuthorizationAsync(reservation.Id!.Id, default);
        var original = saved!.StorageProviderBindingId!.Value;
        env.Options.RootPath = env.OtherRoot;
        var lifecycle = new EventResourceStorageLifecycleRepository(env.Context);
        var finalizer = new FinalizeStorageUploadSessionCommandHandler(env.Bindings, env.Policy, env.Sessions,
            env.Counters, env.Objects, new PrivacyErasureStateRepository(env.Context), lifecycle, env.Database,
            env.User, env.Unit, env.Metrics, env.EnrollmentGate, clock: env.Time);
        using var content = new MemoryStream(Png);
        var finalized = await finalizer.ExecuteAsync(new FinalizeStorageUploadSessionCommand
        {
            UploadSessionId = saved.Id,
            Content = content,
            ContentLength = Png.Length,
            ContentType = "image/png"
        }, default);
        await Assert.That(finalized.IsSuccess).IsTrue();
        await Assert.That(finalized.Projection).IsNull();
        var metadata = (await env.Objects.GetForGenericAccessAsync(finalized.Response!.Id!.StorageObjectId!.Value, default))!;
        var quota = await env.Counters.GetByTenantAndProviderAsync(metadata.TenantId, metadata.Provider, default);
        await Assert.That(quota!.UsedBytes).IsEqualTo((long)Png.Length);
        await Assert.That(quota.ReservedBytes).IsEqualTo(0L);
        await Assert.That(quota.ObjectCount).IsEqualTo(1L);
        await Assert.That(metadata.StorageProviderBindingId).IsEqualTo(original);
        await Assert.That(File.Exists(Path.Combine(env.Root, metadata.ObjectKey!))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(env.OtherRoot, metadata.ObjectKey!))).IsFalse();
        var reader = new StorageObjectContentReader(env.Objects, env.Bindings, env.User,
            NullLogger<StorageObjectContentReader>.Instance, env.Metrics);
        var opened = await reader.OpenAsync(metadata.Id, true, default);
        await Assert.That(opened).IsNotNull();
        await using (var stream = opened!.Content)
        {
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes);
            await Assert.That(bytes.ToArray()).IsEquivalentTo(Png);
        }
        // A later HTTP request has a fresh identity map.
        env.Context.ChangeTracker.Clear();
        var deletion = new DeleteStorageObjectCommandHandler(env.Objects, lifecycle, env.Unit, env.Time, env.EnrollmentGate);
        var admitted = await deletion.ExecuteAsync(new DeleteStorageObjectCommand { Id = metadata.Id }, default);
        await Assert.That(admitted.IsSuccess).IsTrue();
        await Assert.That(File.Exists(Path.Combine(env.Root, metadata.ObjectKey!))).IsTrue();
        await Assert.That(await env.Context.StorageObjects.AnyAsync(row => row.Id == metadata.Id)).IsFalse();
        var tombstones = new StorageObjectDeletionTombstoneRepository(env.Context);
        var work = await env.Context.Set<StorageObjectDeletionTombstone>().SingleAsync(row => row.Id == metadata.Id);
        await Assert.That(work.ProviderBindingId).IsEqualTo(original);
        var cleanup = new EventResourceStorageCleanupService(tombstones, env.Bindings, env.Time,
            NullLogger<EventResourceStorageCleanupService>.Instance, lifecycle, env.Unit);
        var cleaned = await cleanup.ProcessDueAsync(20, false, default);
        await Assert.That(cleaned.DeletedCount).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(env.Root, metadata.ObjectKey!))).IsFalse();
    }

    [Test]
    public async Task RejectedSignatureAcknowledgesStoppedProducerWithoutWritingBytes()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        var reserve = new CreateStorageUploadSessionCommandHandler(env.Policy, env.Sessions, env.Counters,
            new PrivacyErasureStateRepository(env.Context), env.Database, env.User, env.Unit, env.Metrics, env.Bindings, env.Time);
        var reservation = await reserve.ExecuteAsync(new CreateStorageUploadSessionCommand
        {
            UploadSessionDto = new CreateStorageUploadSessionDto
            {
                ContentType = "image/png",
                ExpectedSizeBytes = Png.Length,
                SafeDisplayName = "rejected.png",
                Extension = "png",
                Purpose = StorageObjectPurposes.EventImage,
                Visibility = StorageObjectVisibilities.PublicImage,
                IdempotencyKey = Guid.CreateVersion7().ToString("N")
            }
        }, default);
        await Assert.That(reservation.IsSuccess).IsTrue();
        var lifecycle = new EventResourceStorageLifecycleRepository(env.Context);
        var finalizer = new FinalizeStorageUploadSessionCommandHandler(env.Bindings, env.Policy, env.Sessions,
            env.Counters, env.Objects, new PrivacyErasureStateRepository(env.Context), lifecycle, env.Database,
            env.User, env.Unit, env.Metrics, env.EnrollmentGate, clock: env.Time);
        using var rejected = new MemoryStream(new byte[Png.Length]);
        var result = await finalizer.ExecuteAsync(new FinalizeStorageUploadSessionCommand
        {
            UploadSessionId = reservation.Id!.Id,
            Content = rejected,
            ContentLength = Png.Length,
            ContentType = "image/png"
        }, default);
        await Assert.That(result.Response!.FailureCode).IsEqualTo(Explore.Application.Responses.FailureCodes.StorageUploadContentSignatureMismatch);
        env.Context.ChangeTracker.Clear();
        var custody = await env.Context.StorageObjectDeletionTombstones.SingleAsync(row => row.Id == reservation.Id.Id);
        await Assert.That(custody.State).IsEqualTo(StorageObjectDeletionState.Ready);
        await Assert.That(File.Exists(Path.Combine(env.Root, custody.ObjectKey))).IsFalse();
        await Assert.That(await env.Context.StorageUploadSessions.AnyAsync(row => row.Id == custody.Id)).IsFalse();
        await Assert.That(await env.Context.StorageObjects.AnyAsync(row => row.Id == custody.Id)).IsFalse();
        var cleanup = new EventResourceStorageCleanupService(
            new StorageObjectDeletionTombstoneRepository(env.Context), env.Bindings, env.Time,
            NullLogger<EventResourceStorageCleanupService>.Instance, lifecycle, env.Unit);
        await Assert.That((await cleanup.ProcessDueAsync(20, false, default)).DeletedCount).IsEqualTo(1);
        await Assert.That(await env.Context.StorageObjectDeletionTombstones.AnyAsync(row => row.Id == custody.Id)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GenericProviderAcknowledgementAfterPrivacyErasureSettlesExactCleanupTarget(bool canceled)
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var reserve = new CreateStorageUploadSessionCommandHandler(env.Policy, env.Sessions, env.Counters,
            new PrivacyErasureStateRepository(env.Context), env.Database, env.User, env.Unit, env.Metrics, env.Bindings, env.Time);
        var reservation = await reserve.ExecuteAsync(new CreateStorageUploadSessionCommand
        {
            UploadSessionDto = new CreateStorageUploadSessionDto
            {
                ContentType = "image/png",
                ExpectedSizeBytes = Png.Length,
                SafeDisplayName = "image.png",
                Extension = "png",
                Purpose = StorageObjectPurposes.EventImage,
                Visibility = StorageObjectVisibilities.PublicImage,
                IdempotencyKey = Guid.CreateVersion7().ToString("N")
            }
        }, timeout.Token);
        await Assert.That(reservation.IsSuccess).IsTrue();
        var saved = await env.Sessions.GetForAuthorizationAsync(reservation.Id!.Id, timeout.Token);
        var bindingId = saved!.StorageProviderBindingId!.Value;
        var barrier = new ProviderCompletionBarrier(env.Bindings);
        var lifecycle = new EventResourceStorageLifecycleRepository(env.Context);
        var finalizer = new FinalizeStorageUploadSessionCommandHandler(barrier, env.Policy, env.Sessions,
            env.Counters, env.Objects, new PrivacyErasureStateRepository(env.Context), lifecycle, env.Database,
            env.User, env.Unit, env.Metrics, env.EnrollmentGate, clock: env.Time);
        using var content = new MemoryStream(Png);
        var finalization = finalizer.ExecuteAsync(new FinalizeStorageUploadSessionCommand
        {
            UploadSessionId = reservation.Id!.Id,
            Content = content,
            ContentLength = Png.Length,
            ContentType = "image/png"
        }, timeout.Token);

        await barrier.ProviderCompleted.WaitAsync(timeout.Token);
        try
        {
            if (canceled)
            {
                var cancel = new CancelStorageUploadSessionCommandHandler(
                    env.Policy, env.Sessions, env.Counters, lifecycle, env.Database, env.User, env.Unit, env.Metrics,
                    env.EnrollmentGate, clock: env.Time);
                var response = await cancel.ExecuteAsync(new CancelStorageUploadSessionCommand
                {
                    UploadSessionId = reservation.Id.Id
                }, timeout.Token);
                await Assert.That(response.IsSuccess).IsTrue();
                await Assert.That(response.Response!.Id!.Status).IsEqualTo(StorageUploadSessionStates.Canceled);
            }
            else
            {
                await new UserLocationPrivacyErasureRepository(env.Context, env.Time)
                    .EraseProviderBackedLocalUserMetadataAsync(env.Database.ActorId, timeout.Token);
            }
        }
        finally
        {
            barrier.ReleaseAcknowledgement();
        }

        var finalized = await finalization.WaitAsync(timeout.Token);
        await Assert.That(finalized.IsSuccess).IsFalse();
        env.Context.ChangeTracker.Clear();
        var tombstone = await env.Context.StorageObjectDeletionTombstones.AsNoTracking()
            .SingleAsync(row => row.Id == reservation.Id.Id, timeout.Token);
        await Assert.That(tombstone.State).IsEqualTo(StorageObjectDeletionState.Ready);
        await Assert.That(tombstone.ProviderBindingId).IsEqualTo(bindingId);
        await Assert.That(tombstone.ProviderObjectVersion).IsNull();
        await Assert.That(await env.Context.StorageUploadSessions.IgnoreQueryFilters()
            .AnyAsync(row => row.Id == reservation.Id.Id, timeout.Token)).IsFalse();
        await Assert.That(await env.Context.StorageObjects.IgnoreQueryFilters()
            .AnyAsync(row => row.Id == reservation.Id.Id, timeout.Token)).IsFalse();
        await Assert.That(File.Exists(Path.Combine(env.Root, tombstone.ObjectKey))).IsTrue();

        var cleanup = new EventResourceStorageCleanupService(
            new StorageObjectDeletionTombstoneRepository(env.Context), env.Bindings, env.Time,
            NullLogger<EventResourceStorageCleanupService>.Instance, lifecycle, env.Unit);
        var cleaned = await cleanup.ProcessDueAsync(20, false, timeout.Token);
        await Assert.That(cleaned.DeletedCount).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(env.Root, tombstone.ObjectKey))).IsFalse();
        await Assert.That(await env.Context.StorageObjectDeletionTombstones.AsNoTracking()
            .AnyAsync(row => row.Id == reservation.Id.Id, timeout.Token)).IsFalse();
    }

    [Test]
    public async Task CsvSinkCommitsCapturedTargetAndMetadataWithoutInventingAUser()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        var request = CsvRequest(env.Database.TenantId);
        var sink = new CsvRegistrationProviderSubmissionSink(env.Producer, env.Objects, env.Unit, env.EnrollmentGate, env.Time);
        await sink.AcceptAsync(request, default);
        env.Options.RootPath = env.OtherRoot;
        var stored = (await env.Objects.GetAll()).Single();
        var quota = await env.Counters.GetByTenantAndProviderAsync(stored.TenantId, stored.Provider, default);
        await Assert.That(quota).IsNotNull();
        await Assert.That(quota!.UsedBytes).IsEqualTo(stored.Size);
        await Assert.That(quota.ObjectCount).IsEqualTo(1L);
        await Assert.That(stored.StorageProviderBindingId).IsNotNull();
        await Assert.That(stored.CreatedBy).IsNull();
        await Assert.That(stored.OwningResourceId).IsEqualTo(request.RegistrationSubmissionId);
        await Assert.That(await env.Context.Set<StorageProducerOperation>().CountAsync()).IsEqualTo(0);
        var target = await env.Bindings.ResolveTargetAsync(stored.StorageProviderBindingId, stored.Provider, default);
        var read = await target.OpenReadAsync(new(stored.ObjectKey!, stored.ContentType), default);
        await using var stream = read.Content;
        using var text = new StreamReader(stream);
        await Assert.That(await text.ReadToEndAsync()).IsEqualTo("\"name\"\n\"Amina\"\n");
        await Assert.That(File.Exists(Path.Combine(env.OtherRoot, stored.ObjectKey!))).IsFalse();
    }

    [Test]
    [Arguments("ascii")]
    [Arguments("utf8")]
    [Arguments("quotes")]
    public async Task OversizedRegistrationCsvCannotAcquireProviderCustody(string content)
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        string value = content switch
        {
            "ascii" => new string('a', 65_530),
            "utf8" => new string('\u00e9', 32_765),
            "quotes" => new string('"', 32_765),
            _ => throw new ArgumentOutOfRangeException(nameof(content))
        };
        var request = CsvRequest(env.Database.TenantId) with
        {
            Answers = new Dictionary<string, string> { ["k"] = value }
        };
        var sink = new CsvRegistrationProviderSubmissionSink(env.Producer, env.Objects, env.Unit, env.EnrollmentGate, env.Time);
        await Assert.ThrowsAsync<RegistrationProviderSubmissionDeliveryException>(() => sink.AcceptAsync(request, default));
        await Assert.That(await env.Context.Set<StorageProducerOperation>().CountAsync()).IsEqualTo(0);
        await Assert.That(await env.Context.StorageProviderBindings.CountAsync()).IsEqualTo(0);
        await Assert.That(await env.Context.StorageObjects.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task ExactRegistrationCsvBudgetProducesExactPrivateBytes()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        string value = new('a', 65_529);
        var request = CsvRequest(env.Database.TenantId) with
        {
            Answers = new Dictionary<string, string> { ["k"] = value }
        };
        var sink = new CsvRegistrationProviderSubmissionSink(env.Producer, env.Objects, env.Unit, env.EnrollmentGate, env.Time);
        await sink.AcceptAsync(request, default);
        var stored = await env.Context.StorageObjects.AsNoTracking().SingleAsync();
        await Assert.That(stored.Size).IsEqualTo(65_536L);
        var provider = await env.Bindings.ResolveTargetAsync(stored.StorageProviderBindingId, stored.Provider, default);
        var opened = await provider.OpenReadAsync(new(stored.ObjectKey!, stored.ContentType), default);
        await using var stream = opened.Content;
        using var reader = new StreamReader(stream);
        await Assert.That(await reader.ReadToEndAsync()).IsEqualTo($"\"k\"\n\"{value}\"\n");
    }

    [Test]
    public async Task FederationStagingAndAbandonmentKeepTheExactCapturedTarget()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        const string did = "did:plc:z72i7hdynmk6r22z27h6tvur";
        string cid = ATCid.FromSha256Hash(SHA256.HashData(Png)).Value;
        var gateway = new AtprotoThumbnailBlobGateway(_ => new ThumbnailHandler(did), env.Producer,
            env.Policy, Png.Length, TimeSpan.FromSeconds(10));
        var staged = await gateway.FetchAndStageAsync(new(did, cid, "image/png", Png.Length),
            env.Database.TenantId, default);
        await Assert.That(staged).IsNotNull();
        env.Options.RootPath = env.OtherRoot;
        var operation = await env.Context.Set<StorageProducerOperation>().AsNoTracking().SingleAsync();
        await Assert.That(operation.ProviderBindingId).IsEqualTo(staged!.BindingId);
        await Assert.That(operation.ProducerSettled).IsTrue();
        await gateway.CleanupAsync(staged, default);
        var work = await env.Context.StorageObjectDeletionTombstones.AsNoTracking().SingleAsync();
        await Assert.That(work.ProviderBindingId).IsEqualTo(staged.BindingId);
        await Assert.That(work.ObjectKey).IsEqualTo(staged.Write.ObjectKey);
        await Assert.That(work.State).IsEqualTo(StorageObjectDeletionState.Ready);
        await Assert.That(await env.Context.Set<StorageProducerOperation>().CountAsync()).IsEqualTo(0);
        var cleanup = new EventResourceStorageCleanupService(new StorageObjectDeletionTombstoneRepository(env.Context),
            env.Bindings, env.Time, NullLogger<EventResourceStorageCleanupService>.Instance,
            new EventResourceStorageLifecycleRepository(env.Context), env.Unit);
        var result = await cleanup.ProcessDueAsync(10, false, default);
        await Assert.That(result.DeletedCount).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(env.Root, staged.Write.ObjectKey))).IsFalse();
    }

    [Test]
    public async Task InterruptedProducerKeepsDurableUnsettledCleanupAuthority()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        using var content = new InspectingStream(async () =>
        {
            await Assert.That(env.Context.Database.CurrentTransaction).IsNull();
            await Assert.That(await env.Context.Set<StorageProducerOperation>().AsNoTracking().CountAsync()).IsEqualTo(1);
            throw new IOException("Interrupted producer.");
        });
        await Assert.ThrowsAsync<IOException>(() => env.Producer.WriteAsync(StorageProviders.Local,
            new(env.Database.TenantId, content, "text/plain", "file.txt", "txt", 1, 1), default));
        var work = await env.Context.StorageObjectDeletionTombstones.AsNoTracking().SingleAsync();
        await Assert.That(work.State).IsEqualTo(StorageObjectDeletionState.AwaitingProducer);
        await Assert.That(work.ProviderBindingId).IsNotEqualTo(Guid.Empty);
        await Assert.That(await env.Context.Set<StorageProducerOperation>().CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task RetiredProducerCannotActivateAndBindingMismatchFailsClosed()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        using var content = new MemoryStream("data"u8.ToArray());
        var staged = await env.Producer.WriteAsync(StorageProviders.Local,
            new(env.Database.TenantId, content, "text/plain", "file.txt", "txt", 4, 4), default);
        await env.Producer.RetireAsync(staged.OperationId, staged.TenantId, default);
        var operation = await env.Unit.ExecuteSerializableAsync(
            ct => env.Objects.FenceProducerAsync(staged.OperationId, staged.TenantId, ct));
        await Assert.That(operation).IsNull();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            env.Bindings.ResolveTargetAsync(null, StorageProviders.Local, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            env.Bindings.ResolveTargetAsync(staged.BindingId, StorageProviders.S3Compatible, default));
        var known = await env.Objects.ListKnownObjectKeysAsync([staged.BindingId], [staged.Write.ObjectKey], default);
        await Assert.That(known).Contains(staged.Write.ObjectKey);
    }

    [Test]
    public async Task DeletedMetadataRetainsItsBindingWhenExistingErasureClearsTheKey()
    {
        await using var env = await StorageTestEnvironment.CreateAsync(DatabaseTemplate);
        var binding = StorageProviderBinding.Local(env.Root);
        env.Context.Add(binding);
        var stored = new StorageObject
        {
            Id = Guid.CreateVersion7(),
            TenantId = env.Database.TenantId,
            Tenant = null!,
            FileTypeId = (int)FileTypeEnum.Document,
            FileType = null!,
            Provider = binding.Provider,
            StorageProviderBindingId = binding.Id,
            ObjectKey = "objects/retired.pdf",
            FullName = "file.pdf",
            SafeDisplayName = "file.pdf",
            Extension = "pdf",
            Purpose = StorageObjectPurposes.Document,
            Visibility = StorageObjectVisibilities.AuthenticatedTenant,
            LifecycleState = StorageObjectLifecycleStates.Active
        };
        await env.Objects.Create(stored);
        stored.ObjectKey = null;
        stored.MarkDeleted(null, env.Time.GetUtcNow().UtcDateTime);
        await env.Objects.Update(stored);
        env.Context.ChangeTracker.Clear();
        var retained = await env.Context.StorageObjects.IgnoreQueryFilters().SingleAsync(value => value.Id == stored.Id);
        await Assert.That(retained.ObjectKey).IsNull();
        await Assert.That(retained.StorageProviderBindingId).IsEqualTo(binding.Id);
        await Assert.That(await env.Objects.GetForGenericAccessAsync(stored.Id, default)).IsNull();
    }

    internal static RegistrationProviderSubmissionSinkRequest CsvRequest(Guid tenantId, DateTime? now = null)
    {
        DateTime timestamp = now ?? TestDatabase.ClockStart.UtcDateTime;
        var tuple = CsvRegistrationProviderSubmissionSink.SupportedTuple;
        var connection = RegistrationProviderConnection.Create(tenantId, "CSV", RegistrationProviderKindEnum.ExternalApi,
            RegistrationProviderDeploymentKindEnum.HostedSaas, tuple.ProviderCode, tuple.ProviderDeploymentCode,
            tuple.ApiVersion, tuple.AdapterPolicyVersion, tuple.ConformanceEvidenceRevision,
            "https://operator.example.test", "https://operator.example.test", StorageProviders.Local, null, null, timestamp);
        var binding = RegistrationProviderBinding.Create(tenantId, connection.Id, Guid.CreateVersion7(), Guid.CreateVersion7(),
            RegistrationProviderPresentationModeEnum.Manual, RegistrationProviderCollectionModeEnum.MirrorOnly,
            RegistrationProviderCompletionModeEnum.Callback, RegistrationProviderTrustLevelEnum.SelectedFields, null, timestamp);
        return new(tenantId, binding, connection, tuple, Guid.CreateVersion7(), Guid.CreateVersion7(),
            new Dictionary<string, string> { ["name"] = "Amina" }, null);
    }

    private sealed class ThumbnailHandler(string did) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpContent content;
            if (request.RequestUri!.Host == "plc.directory")
                content = new StringContent($$"""{"id":"{{did}}","service":[{"id":"#atproto_pds","type":"AtprotoPersonalDataServer","serviceEndpoint":"https://pds.example.test"}]}""");
            else
            {
                content = new ByteArrayContent(Png);
                content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class InspectingStream(Func<Task> inspect) : MemoryStream(new byte[1])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inspect();
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class ProviderCompletionBarrier(IStorageProviderBindingService inner)
        : IStorageProviderBindingService
    {
        private readonly TaskCompletionSource _providerCompleted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _acknowledgementReleased =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ProviderCompleted => _providerCompleted.Task;

        public Task<StorageProviderBinding> CaptureAsync(
            string provider,
            Guid tenantId,
            CancellationToken cancellationToken) =>
            inner.CaptureAsync(provider, tenantId, cancellationToken);

        public async Task<IFileStorageProvider> ResolveAsync(
            Guid bindingId,
            CancellationToken cancellationToken) =>
            new BarrierProvider(await inner.ResolveAsync(bindingId, cancellationToken), this);

        public void ReleaseAcknowledgement() => _acknowledgementReleased.TrySetResult();

        private sealed class BarrierProvider(IFileStorageProvider inner, ProviderCompletionBarrier barrier)
            : IFileStorageProvider
        {
            public string Provider => inner.Provider;

            public async Task<FileStorageWriteResult> WriteAsync(
                FileStorageWriteInput input,
                CancellationToken cancellationToken)
            {
                var result = await inner.WriteAsync(input, cancellationToken);
                barrier._providerCompleted.TrySetResult();
                await barrier._acknowledgementReleased.Task.WaitAsync(cancellationToken);
                return result;
            }

            public Task<bool> ExistsAsync(
                FileStorageExistsInput input,
                CancellationToken cancellationToken) =>
                inner.ExistsAsync(input, cancellationToken);

            public Task<FileStorageReadResult> OpenReadAsync(
                FileStorageReadInput input,
                CancellationToken cancellationToken) =>
                inner.OpenReadAsync(input, cancellationToken);

            public Task<FileStorageDeleteResult> DeleteAsync(
                FileStorageDeleteInput input,
                CancellationToken cancellationToken) =>
                inner.DeleteAsync(input, cancellationToken);

            public Task<FileStorageProviderStatus> TestAsync(
                CancellationToken cancellationToken,
                bool testWritePermissions = false) =>
                inner.TestAsync(cancellationToken, testWritePermissions);
        }
    }
}

internal sealed class StorageTestEnvironment : IAsyncDisposable
{
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly ExploreDbContext _context;

    private StorageTestEnvironment(SmtpSettingsDatabase database, ExploreDbContext context)
    {
        Database = database;
        _context = context;
        Root = Directory.CreateTempSubdirectory("storage-target-").FullName;
        OtherRoot = Directory.CreateTempSubdirectory("storage-replacement-").FullName;
        Options = new LocalFileStorageOptions { RootPath = Root, CreateRootIfMissing = false };
        User = new CurrentUser(database.ActorId);
        Bindings = new StorageProviderBindingService(new StorageProviderBindingRepository(Context), database.Settings,
            Substitute.For<IRetainedSecretResolver>(), Microsoft.Extensions.Options.Options.Create(Options),
            Substitute.For<IS3ClientFactory>(), NullLoggerFactory.Instance);
        Objects = new StorageObjectRepository(Context);
        Unit = new EfCoreUnitOfWork(Context);
        EnrollmentGate = new EventDiscoveryEnrollmentGate(Context);
        Producer = new ManagedStorageProducer(Bindings, Objects, Unit, Time);
        Sessions = new StorageUploadSessionRepository(Context);
        Counters = new StorageUsageCounterRepository(Context);
        Policy = new StoragePolicyResolver(database.Settings, database,
            new FileStorageProviderResolver([new LocalFileStorageProvider(
                Microsoft.Extensions.Options.Options.Create(Options), NullLogger<LocalFileStorageProvider>.Instance)]));
        Metrics = new BusinessMetrics(_services.GetRequiredService<IMeterFactory>());
    }

    public SmtpSettingsDatabase Database { get; }
    public ExploreDbContext Context => _context;
    public TimeProvider Time => Database.Database.Time;
    public string Root { get; }
    public string OtherRoot { get; }
    public LocalFileStorageOptions Options { get; }
    public ICurrentUserService User { get; }
    public StorageProviderBindingService Bindings { get; }
    public StorageObjectRepository Objects { get; }
    public EfCoreUnitOfWork Unit { get; }
    public EventDiscoveryEnrollmentGate EnrollmentGate { get; }
    public ManagedStorageProducer Producer { get; }
    public StorageUploadSessionRepository Sessions { get; }
    public StorageUsageCounterRepository Counters { get; }
    public StoragePolicyResolver Policy { get; }
    public BusinessMetrics Metrics { get; }

    public static async Task<StorageTestEnvironment> CreateAsync(TestDatabaseTemplate template)
    {
        SmtpSettingsDatabase database = await SmtpSettingsDatabase.CreateAsync(template);
        try
        {
            ExploreDbContext context = await database.Database.CreateTenantContextAsync(database.TenantId);
            return new(database, context);
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Metrics.Dispose();
        await _services.DisposeAsync();
        await EnrollmentGate.DisposeAsync();
        await _context.DisposeAsync();
        await Database.DisposeAsync();
        Directory.Delete(Root, true);
        Directory.Delete(OtherRoot, true);
    }

    private sealed record CurrentUser(Guid Id) : ICurrentUserService
    {
        public Guid? UserId => Id;
        public bool IsAuthenticated => true;
    }
}
