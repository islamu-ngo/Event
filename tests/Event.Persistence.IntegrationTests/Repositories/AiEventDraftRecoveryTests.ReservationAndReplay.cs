using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Authorization;
using Explore.Application.Exceptions;
using Explore.Application.Models.Storage;
using Explore.Application.Features.Events.Requests.Commands;
using Explore.Application.Features.AiAssistant.Requests.Commands;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Ai;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace Event.Persistence.IntegrationTests.Repositories;

public sealed partial class AiEventDraftRecoveryTests
{
    [Test]
    public async Task AcquisitionReturnsTheOriginalExecutionAndReservedEvent()
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var repository = fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>();

        var first = await repository.AcquireAsync(identity, CancellationToken.None);
        var replay = await repository.AcquireAsync(identity, CancellationToken.None);

        await Assert.That(first).IsNotNull();
        await Assert.That(replay!.Id).IsEqualTo(first!.Id);
        await Assert.That(replay.ReservedEventId).IsEqualTo(first.ReservedEventId);
        await Assert.That(replay.PrimaryEventId).IsNull();
        await Assert.That(await fixture.Context.AiToolExecutions.CountAsync()).IsEqualTo(1);
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(0);
    }

    [Test]
    [Arguments("payload")]
    [Arguments("principal")]
    [Arguments("actor")]
    [Arguments("action")]
    [Arguments("conversation")]
    [Arguments("confirmation")]
    [Arguments("message")]
    public async Task ChangedIdentityCannotAcquireOrRecoverExecution(string changed)
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var repository = fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>();
        var first = await repository.AcquireAsync(identity, CancellationToken.None);
        var altered = changed switch
        {
            "payload" => identity with { PayloadDigest = AiToolExecution.DigestPayload(Payload + " ") },
            "principal" => identity with { PrincipalUserId = Guid.CreateVersion7() },
            "actor" => identity with { ActingActorId = Guid.CreateVersion7() },
            "action" => identity with { ProposedActionId = Guid.CreateVersion7() },
            "conversation" => identity with { ConversationId = Guid.CreateVersion7() },
            "message" => identity with { ActionMessageId = Guid.CreateVersion7() },
            _ => identity with { ConfirmedAt = identity.ConfirmedAt.AddTicks(1) }
        };

        await Assert.That(await repository.AcquireAsync(altered, CancellationToken.None)).IsNull();
        await Assert.That(await repository.ReadAsync(altered, CancellationToken.None)).IsNull();
        await Assert.That((await repository.ReadAsync(identity, CancellationToken.None))!.Id).IsEqualTo(first!.Id);
        await Assert.That(await fixture.Context.AiToolExecutions.CountAsync()).IsEqualTo(1);
    }

    [Test]
    [Arguments("user")]
    [Arguments("actor")]
    [Arguments("conversation")]
    [Arguments("payload")]
    [Arguments("confirmation")]
    [Arguments("tenant-membership")]
    [Arguments("tenant")]
    [Arguments("kind")]
    public async Task ChangedPersistedAuthorityCannotRecoverOrCreatePrimary(string changed)
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var repository = fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>();
        var execution = await repository.AcquireAsync(identity, CancellationToken.None);
        switch (changed)
        {
            case "user":
                await fixture.Context.Users.Where(value => value.Id == fixture.UserId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.IsDeleted, true));
                break;
            case "actor":
                await fixture.Context.Actors.Where(value => value.Id == fixture.ActorId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.IsSuspended, true));
                break;
            case "conversation":
                await fixture.Context.AiConversations.Where(value => value.Id == identity.ConversationId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.IsDeleted, true));
                break;
            case "payload":
                await fixture.Context.AiProposedActions.Where(value => value.Id == identity.ProposedActionId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.PayloadJson, Payload + " "));
                break;
            case "tenant-membership":
                await fixture.Context.TenantUsers.Where(value => value.UserId == fixture.UserId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.IsDeleted, true));
                break;
            case "tenant":
                await fixture.Context.Tenants.Where(value => value.Id == fixture.TenantId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.TenantStatusId, (int)TenantStatusEnum.Suspended));
                break;
            case "kind":
                await fixture.Context.AiProposedActions.Where(value => value.Id == identity.ProposedActionId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.KindId, (int)AiProposedActionKind.PublishEvent));
                break;
            default:
                await fixture.Context.AiProposedActions.Where(value => value.Id == identity.ProposedActionId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.ConfirmedBy, (Guid?)null));
                break;
        }

        await Assert.That(await repository.ReadAsync(identity, CancellationToken.None)).IsNull();
        var admitted = await fixture.Services.GetRequiredService<IUnitOfWork>().ExecuteSerializableAsync(
            token => repository.ReadForPrimaryCreationAsync(identity, execution!.Id, execution.ReservedEventId!.Value, token));
        await Assert.That(admitted).IsNull();
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task PrimaryCommitReplayReturnsOneEventAndOneOwnershipGraph()
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var repository = fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>();
        var execution = await repository.AcquireAsync(identity, CancellationToken.None);
        var command = CreateEventCommand.FromAiDraft(execution!, Payload);
        var first = await fixture.ExecuteAsync<CreateEventCommand, BaseCommandResponse<Guid>>(command);
        await Assert.That(first.IsSuccess).IsTrue().Because(first.FailureCode ?? first.Message ?? "Native creation failed.");
        fixture.Context.ChangeTracker.Clear();

        // The acknowledgement is deliberately discarded. A fresh scope must recover the persisted effect.
        await using var recovery = fixture.CreateScope();
        var recovered = await recovery.ServiceProvider.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .ReadAsync(identity, CancellationToken.None);
        var replay = await recovery.ServiceProvider.GetRequiredService<ICommandHandler<CreateEventCommand, BaseCommandResponse<Guid>>>()
            .ExecuteAsync(CreateEventCommand.FromAiDraft(recovered!, Payload), CancellationToken.None);

        await Assert.That(replay.IsSuccess).IsTrue();
        await Assert.That(replay.Id).IsEqualTo(execution!.ReservedEventId);
        await Assert.That(recovered!.PrimaryEventId).IsEqualTo(first.Id);
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(1);
        await Assert.That(await fixture.Context.EventRoleAssignments.CountAsync()).IsEqualTo(0);
        await Assert.That(await fixture.Context.EventParticipationConfigurations.CountAsync()).IsEqualTo(1);
        await Assert.That(await fixture.Context.EventSessions.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task JsonRoundTripCannotCarryServerOnlyRecoveryBinding()
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var execution = await fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .AcquireAsync(identity, CancellationToken.None);
        var trusted = CreateEventCommand.FromAiDraft(execution!, Payload);
        string json = JsonSerializer.Serialize(trusted);
        // Even an explicitly posted property cannot populate the trusted internal binding.
        using var document = JsonDocument.Parse(json);
        json = JsonSerializer.Serialize(new
        {
            EventDto = document.RootElement.GetProperty("EventDto"),
            AiDraftOrigin = new
            {
                Identity = identity,
                ExecutionId = execution!.Id,
                ReservedEventId = execution.ReservedEventId
            }
        });
        var ordinary = JsonSerializer.Deserialize<CreateEventCommand>(json)!;

        var first = await fixture.ExecuteAsync<CreateEventCommand, BaseCommandResponse<Guid>>(ordinary);
        var second = await fixture.ExecuteAsync<CreateEventCommand, BaseCommandResponse<Guid>>(trusted);

        await Assert.That(first.IsSuccess).IsTrue();
        await Assert.That(second.IsSuccess).IsTrue();
        await Assert.That(first.Id).IsNotEqualTo(execution!.ReservedEventId);
        await Assert.That(second.Id).IsEqualTo(execution.ReservedEventId);
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CommitBeforeLostAcknowledgementOrCancellationRetainsOnePrimary(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var fault = new PrimaryCommitControl(cancellation) { CancelAfterCommit = cancel, FailAfterCommit = !cancel };
        await using var fixture = await CreateFixtureAsync(
            services => services.ConfigureDbContext<ExploreDbContext>(
                options => options.AddInterceptors(fault), ServiceLifetime.Singleton));
        var identity = await SeedAsync(fixture);
        var execution = await fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .AcquireAsync(identity, CancellationToken.None);
        fault.Target = execution!.ReservedEventId;
        var handler = fixture.Services.GetRequiredService<ICommandHandler<CreateEventCommand, BaseCommandResponse<Guid>>>();
        if (cancel)
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                handler.ExecuteAsync(CreateEventCommand.FromAiDraft(execution, Payload), cancellation.Token));
        else
        {
            var reconciled = await handler.ExecuteAsync(CreateEventCommand.FromAiDraft(execution, Payload), cancellation.Token);
            await Assert.That(reconciled.IsSuccess).IsTrue();
            await Assert.That(reconciled.Id).IsEqualTo(execution.ReservedEventId);
        }
        await Assert.That(fault.Target).IsNull();

        await using var scope = fixture.CreateScope();
        var recovered = await scope.ServiceProvider.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .ReadAsync(identity, CancellationToken.None);
        var replay = await scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateEventCommand, BaseCommandResponse<Guid>>>()
            .ExecuteAsync(CreateEventCommand.FromAiDraft(recovered!, Payload), CancellationToken.None);
        await Assert.That(replay.IsSuccess).IsTrue();
        await Assert.That(recovered!.PrimaryEventId).IsEqualTo(execution.ReservedEventId);
        await Assert.That(replay.Id).IsEqualTo(execution.ReservedEventId);
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(1);
        await Assert.That(await fixture.Context.EventSessions.CountAsync()).IsEqualTo(1);
        await Assert.That(await fixture.Context.EventParticipationConfigurations.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task CancellationBeforePrimaryCommitRollsBackGraphButRetainsOriginalReservation()
    {
        using var cancellation = new CancellationTokenSource();
        var fault = new PrimaryCommitControl(cancellation) { CancelBeforeCommit = true };
        await using var fixture = await CreateFixtureAsync(
            services => services.ConfigureDbContext<ExploreDbContext>(
                options => options.AddInterceptors(fault), ServiceLifetime.Singleton));
        var identity = await SeedAsync(fixture);
        var execution = await fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .AcquireAsync(identity, CancellationToken.None);
        fault.Target = execution!.ReservedEventId;
        var handler = fixture.Services.GetRequiredService<ICommandHandler<CreateEventCommand, BaseCommandResponse<Guid>>>();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            handler.ExecuteAsync(CreateEventCommand.FromAiDraft(execution, Payload), cancellation.Token));
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(0);
        await Assert.That(await fixture.Context.EventSessions.CountAsync()).IsEqualTo(0);

        await using var scope = fixture.CreateScope();
        var recovered = await scope.ServiceProvider.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .AcquireAsync(identity, CancellationToken.None);
        await Assert.That(recovered!.Id).IsEqualTo(execution.Id);
        await Assert.That(recovered.ReservedEventId).IsEqualTo(execution.ReservedEventId);
        await Assert.That(recovered.PrimaryEventId).IsNull();
        var retry = await scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateEventCommand, BaseCommandResponse<Guid>>>()
            .ExecuteAsync(CreateEventCommand.FromAiDraft(recovered, Payload), CancellationToken.None);
        await Assert.That(retry.IsSuccess).IsTrue();
        await Assert.That(retry.Id).IsEqualTo(execution.ReservedEventId);
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task ConcurrentAcquisitionsConvergeOnOneReservation()
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int arrived = 0;
        async Task<AiToolExecution?> AcquireAsync()
        {
            await using var scope = fixture.CreateScope();
            if (Interlocked.Increment(ref arrived) == 2) ready.TrySetResult();
            await start.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return await scope.ServiceProvider.GetRequiredService<IAiEventDraftRecoveryRepository>()
                .AcquireAsync(identity, CancellationToken.None);
        }
        Task<AiToolExecution?> first = Task.Run(AcquireAsync);
        Task<AiToolExecution?> second = Task.Run(AcquireAsync);
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally
        {
            start.TrySetResult();
        }
        var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(results[0]).IsNotNull();
        await Assert.That(results[1]!.Id).IsEqualTo(results[0]!.Id);
        await Assert.That(results[1]!.ReservedEventId).IsEqualTo(results[0]!.ReservedEventId);
        await Assert.That(await fixture.Context.AiToolExecutions.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task ContendingNativeCreatorsObserveTheCommittedPrimaryInsteadOfBuildingAnotherGraph()
    {
        using var cancellation = new CancellationTokenSource();
        var control = new PrimaryCommitControl(cancellation) { HoldBeforeCommit = true };
        var contender = new ContendingConnection(control);
        await using var fixture = await CreateFixtureAsync(services =>
        {
            services.ConfigureDbContext<ExploreDbContext>(
                options => options.AddInterceptors(control, contender), ServiceLifetime.Singleton);
        });
        var identity = await SeedAsync(fixture);
        var execution = await fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .AcquireAsync(identity, CancellationToken.None);
        control.Target = execution!.ReservedEventId;
        async Task<BaseCommandResponse<Guid>> CreateAsync()
        {
            await using var scope = fixture.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateEventCommand, BaseCommandResponse<Guid>>>()
                .ExecuteAsync(CreateEventCommand.FromAiDraft(execution, Payload), cancellation.Token);
        }
        Task<BaseCommandResponse<Guid>> first = Task.Run(CreateAsync);
        Task<BaseCommandResponse<Guid>>? second = null;
        try
        {
            await control.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            second = Task.Run(CreateAsync);
            await contender.Opened.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await Assert.That(second.IsCompleted).IsFalse();
        }
        finally
        {
            control.Release.TrySetResult();
        }
        var created = await first.WaitAsync(TimeSpan.FromSeconds(30));
        var replay = await second!.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(created.IsSuccess).IsTrue();
        await Assert.That(replay.IsSuccess).IsTrue();
        await Assert.That(replay.Id).IsEqualTo(created.Id);
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(1);
        await Assert.That(await fixture.Context.EventSessions.CountAsync()).IsEqualTo(1);
    }

    private sealed class ContendingConnection(PrimaryCommitControl first) : DbConnectionInterceptor
    {
        internal TaskCompletionSource Opened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (first.Entered.Task.IsCompleted && !first.Release.Task.IsCompleted)
                Opened.TrySetResult();
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task ChangedAuthenticatedPrincipalAndForeignTenantCannotUseRetainedIdentity()
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var repository = fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>();
        var execution = await repository.AcquireAsync(identity, CancellationToken.None);
        var http = fixture.Services.GetRequiredService<IHttpContextAccessor>().HttpContext!;
        var principal = http.User;
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.CreateVersion7().ToString())], "fixture"));
        await Assert.That(await repository.ReadAsync(identity, CancellationToken.None)).IsNull();
        http.User = principal;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.AcquireAsync(identity with { TenantId = Guid.CreateVersion7() }, CancellationToken.None));
        await Assert.That((await repository.ReadAsync(identity, CancellationToken.None))!.Id).IsEqualTo(execution!.Id);
    }

    [Test]
    public async Task PostedExecutionIdentityWithoutPersistedAcquisitionCannotBecomeProvenance()
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var action = await fixture.Context.AiProposedActions.AsNoTracking().SingleAsync(value => value.Id == identity.ProposedActionId);
        var forged = AiToolExecution.ReserveEventDraft(Guid.CreateVersion7(), Guid.CreateVersion7(),
            action, fixture.UserId, fixture.ActorId, null, null);
        var result = await fixture.ExecuteAsync<CreateEventCommand, BaseCommandResponse<Guid>>(
            CreateEventCommand.FromAiDraft(forged, Payload));
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.FailureCode).IsEqualTo("ai_event_draft_authority_changed");
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task MutationOfMappedPayloadCannotReuseConfirmedIdentity()
    {
        await using var fixture = await CreateFixtureAsync();
        var identity = await SeedAsync(fixture);
        var execution = await fixture.Services.GetRequiredService<IAiEventDraftRecoveryRepository>()
            .AcquireAsync(identity, CancellationToken.None);
        var command = CreateEventCommand.FromAiDraft(execution!, Payload);
        var changed = command with { EventDto = command.EventDto with { Title = "Different event" } };
        var result = await fixture.ExecuteAsync<CreateEventCommand, BaseCommandResponse<Guid>>(changed);
        await Assert.That(result.FailureCode).IsEqualTo("ai_event_draft_authority_changed");
        await Assert.That(await fixture.Context.Events.CountAsync()).IsEqualTo(0);
    }
}
