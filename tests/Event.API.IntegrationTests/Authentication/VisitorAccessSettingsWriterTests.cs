using System.Text.Json;
using System.Text.Json.Nodes;
using EventVisitorCapabilitySqliteFixture = Event.Api.IntegrationTests.Authentication.ResourceVisitorAuthenticatedFixture;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Secrets;
using Explore.Application.Contracts.Services;
using Explore.Application.Contracts.Operations;
using Explore.Application.DTOs.Event;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.DTOs.Instance;
using Explore.Application.DTOs.Settings;
using Explore.Application.Features.InstanceAdmin.Requests.Commands;
using Explore.Application.Features.ConfigurationManifest.Application;
using Explore.Application.Features.ConfigurationManifest.Importing;
using Explore.Application.Features.ConfigurationManifest.Requests.Queries;
using Explore.Application.Features.Events;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.Models.Common;
using Explore.Application.Features.Settings.Requests.Commands;
using Explore.Application.Responses;
using Explore.Application.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.Settings;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Repositories;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using ISLAMU.Wire.Contracts.ConfigurationPortability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Api.IntegrationTests.Authentication;

[NotInParallel]
public sealed class VisitorAccessSettingsWriterTests
{
    private const string Conflict = "visitor_access_account_required_conflict";
    private static string ModeKey => GovernanceSettingKeys.PublicExperience.VisitorAccessMode;

    [Test]
    public async Task Publication_boundary_does_not_flush_or_discard_pending_caller_changes()
    {
        await using var fixture = await EventVisitorCapabilitySqliteFixture.CreateAsync();
        var seeded = await fixture.SeedEventAsync();
        var tracked = await fixture.Context.Events.SingleAsync(row => row.Id == seeded.Id);
        var original = tracked.Title;
        tracked.Title = "Unsaved caller-owned title";
        var boundary = fixture.Services.GetRequiredService<IEventPublicationMutationBoundary>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => boundary.ExecuteAsync(seeded.Id,
            _ => Task.FromResult(BaseCommandResponse.Success(seeded.Id, "Must not flush caller state")), default));
        await Assert.That(fixture.Context.Entry(tracked).State).IsEqualTo(EntityState.Modified);
        await Assert.That(tracked.Title).IsEqualTo("Unsaved caller-owned title");
        await Assert.That(await fixture.Context.Events.AsNoTracking().Where(row => row.Id == seeded.Id)
            .Select(row => row.Title).SingleAsync()).IsEqualTo(original);
        await Assert.That(fixture.Context.Database.CurrentTransaction).IsNull();
    }

    [Test]
    [Arguments("AnonymousOnly")]
    [Arguments("DirectoryListingOnly")]
    public async Task InstanceModeChange_RejectsInheritedAccountRequiredConfiguration(string mode)
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        var entity = await fixture.SeedEventAsync(accountRequired: true);
        await using var selected = await fixture.Services.GetRequiredService<IPolicyMutationExecutionScopeFactory>()
            .CreateAsync(PolicyMutationScope.Instance, CancellationToken.None);
        var preparation = selected.Services.GetRequiredService<IHumanCommitScopePreparation>();
        await preparation.PrepareAsync(CancellationToken.None);
        var result = await selected.Services.GetRequiredService<IVisitorAccessSettingsWriter>().ApplyAsync([new(null, ModeKey,
            VisitorAccessSettingMutationKind.SetValue, $"\"{mode}\"")],
            preparation.Subject ?? throw new InvalidOperationException("The original authenticated owner is required."),
            SettingsMutationOperation.InstanceSettings, fixture.UserId);
        await Assert.That(result.FailureCode).IsEqualTo(Conflict);
        await Assert.That(result.DeferredNotifications).IsEmpty();
        var stored = await fixture.Services.GetRequiredService<IEventParticipationConfigurationRepository>()
            .GetByEventAndTenantAsync(entity.Id, fixture.TenantId, CancellationToken.None);
        await Assert.That(stored!.ConcurrencyStamp).IsEqualTo(entity.ParticipationConfiguration!.ConcurrencyStamp);
        await Assert.That((await fixture.Services.GetRequiredService<IVisitorAccessCapabilityResolver>()
            .ResolveAsync(fixture.TenantId)).AllowsAccountRequiredParticipation).IsTrue();
    }

    [Test]
    public async Task InstanceProviderMutation_IncludesOtherTenantsWithNoOverrides()
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        await SelectUnusablePrimaryLoginAsync(fixture);
        await RetainOperatorLoginAsync(fixture, AuthenticationProviderKind.Atproto);
        Guid otherTenantId = Guid.CreateVersion7();
        await using (var context = fixture.CreateIndependentContext())
        {
            context.TenantContext = new SeedTenant(otherTenantId);
            context.BindTenantLease();
            await using var human = new Explore.Persistence.Security.HumanSecuritySourceGate(context);
            await using var humanLease = await human.AcquireAsync();
            await using var discovery = new EventDiscoveryEnrollmentGate(context);
            await using var discoveryLease = await discovery.AcquireAsync();
            var tenant = new Tenant
            {
                Id = otherTenantId,
                FullName = "Inherited visitor scope",
                Slug = $"inherited-{otherTenantId:N}",
                TenantStatusId = (int)TenantStatusEnum.Active,
                TenantStatus = null!
            };
            var entity = new Explore.Domain.Event
            {
                Id = Guid.CreateVersion7(),
                Title = "Other tenant registration",
                TenantId = otherTenantId,
                Tenant = tenant,
                ActorId = fixture.ActorId,
                Actor = null!,
                OrganizerActorId = fixture.ActorId,
                EventProvenanceTypeId = (int)EventProvenanceTypeEnum.OrganizerCreated,
                VisibilityTypeId = (int)VisibilityTypeEnum.Public,
                VisibilityType = null!,
                EventFormatId = (int)EventFormatEnum.Local,
                EventFormat = null!,
                EventStatus = null!
            };
            entity.ParticipationConfiguration = EventParticipationConfiguration.Create(entity.Id, otherTenantId,
                (int)ParticipationHandlingModeEnum.PlatformManaged, (int)AdvanceRegistrationObligationEnum.Required,
                (int)IdentityAccessModeEnum.AccountRequired, null, DateTime.UtcNow);
            await new EventRepository(context).Create(entity);
        }
        await Assert.ThrowsAsync<Explore.Application.Exceptions.ConcurrencyConflictException>(() =>
            ProviderService(fixture).ApplyConfigurationAsync(ProviderCommand(fixture,
                new()
                {
                    CredentialAuthority = "none",
                    AtprotoEnabled = true,
                    AtprotoPublicUrl = "http://events.example.test"
                })));
        await Assert.That((await fixture.Services.GetRequiredService<ISystemSettingRepository>()
            .GetByKey(GovernanceSettingKeys.Authentication.AtprotoLoginEnabled))!.Value).IsEqualTo("true");
        await Assert.That(await fixture.Services.GetRequiredService<ITenantSettingRepository>().GetAllForTenant(otherTenantId)).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LastProviderRemovalAndPublication_ShareOuterLeaseBeforeEitherSnapshot(bool publicationFirst)
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        await SelectUnusablePrimaryLoginAsync(fixture);
        var entity = await fixture.SeedEventAsync(accountRequired: true);
        await using var selected = await fixture.Services.GetRequiredService<IPolicyMutationExecutionScopeFactory>()
            .CreateAsync(PolicyMutationScope.Instance, CancellationToken.None);
        var writerServices = selected.Services;
        var writerContext = writerServices.GetRequiredService<ExploreDbContext>();
        var writerOwner = writerServices.GetRequiredService<IUnitOfWork>();
        var subject = writerServices.GetRequiredService<IHumanCommitScopePreparation>().Subject
            ?? throw new InvalidOperationException("The original authenticated owner is required.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var firstOwnsKeys = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenderArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string lastKey = VisitorAccessCapabilityResolver.AuthoritySettingKeys[^1];
        string firstKey = VisitorAccessCapabilityResolver.AuthoritySettingKeys[0];
        async Task HolderHook(string key, CancellationToken token)
        {
            if (key != lastKey) return;
            firstOwnsKeys.TrySetResult();
            await release.Task.WaitAsync(token);
        }
        Task ContenderHook(string key, CancellationToken token)
        {
            if (key == firstKey) contenderArrived.TrySetResult();
            return Task.CompletedTask;
        }
        var eventLock = new RelationalSettingMutationLock(fixture.Context, new EfCoreUnitOfWork(fixture.Context),
            publicationFirst ? HolderHook : ContenderHook);
        var writerLock = new RelationalSettingMutationLock(writerContext, writerOwner,
            publicationFirst ? ContenderHook : HolderHook);
        var publisher = ActivatorUtilities.CreateInstance<EventPublicationExecutor>(fixture.Services, eventLock);
        var writer = new VisitorAccessSettingsWriter(writerContext, writerLock, writerOwner,
            writerServices.GetRequiredService<IEventParticipationConfigurationRepository>(),
            writerServices.GetRequiredService<IConfiguration>(),
            writerServices.GetRequiredService<IInstanceAdministratorCommitAuthority>(),
            writerServices.GetRequiredService<ITenantAdministratorCommitAuthority>(),
            writerServices.GetRequiredService<IHumanActionCommitFinalizer>(), subject,
            writerServices.GetRequiredService<IHumanSettingsMutationPreparation>());
        async Task<BaseCommandResponse<Guid>> Publish()
        {
            // A writer-first contender waits at discovery custody before reaching its key hook.
            if (!publicationFirst)
                contenderArrived.TrySetResult();
            await using var discovery = new EventDiscoveryEnrollmentGate(fixture.Context);
            await using var lease = await discovery.AcquireAsync(timeout.Token);
            return await publisher.ExecuteAsync(entity.Id,
                new PublishEventRequestDto { ExpectedConcurrencyStamp = entity.ConcurrencyStamp },
                EventPublicationMode.PrivilegedApproval, timeout.Token);
        }
        Task<VisitorAccessSettingsWriteResult> Remove()
        {
            if (publicationFirst)
                contenderArrived.TrySetResult();
            return writer.ApplyAsync(
                [new(null, GovernanceSettingKeys.Authentication.AtprotoLoginEnabled, VisitorAccessSettingMutationKind.SetValue, "false")],
                subject, SettingsMutationOperation.InstanceSettings, fixture.UserId, timeout.Token);
        }
        Task<BaseCommandResponse<Guid>>? publishing = null;
        Task<VisitorAccessSettingsWriteResult>? removing = null;
        if (publicationFirst) publishing = Publish(); else removing = Remove();
        await firstOwnsKeys.Task.WaitAsync(timeout.Token);
        if (publicationFirst) removing = Remove(); else publishing = Publish();
        try
        {
            await contenderArrived.Task.WaitAsync(timeout.Token);
            await Assert.That(fixture.Context.Database.CurrentTransaction).IsNull();
            await Assert.That(writerContext.Database.CurrentTransaction).IsNull();
        }
        finally
        {
            release.TrySetResult();
        }
        var published = await publishing!.WaitAsync(timeout.Token);
        var removed = await removing!.WaitAsync(timeout.Token);
        await Assert.That(published.IsSuccess).IsTrue().Because(published.FailureCode ?? "publication");
        await Assert.That(removed.FailureCode).IsEqualTo(Conflict);
        await Assert.That(removed.DeferredNotifications).IsEmpty();
        var persisted = await fixture.Services.GetRequiredService<IEventRepository>().GetById(entity.Id);
        await Assert.That(persisted!.EventStatusId).IsEqualTo((int)EventStatusEnum.Published);
        await Assert.That((await fixture.Services.GetRequiredService<ISystemSettingRepository>()
            .GetByKey(GovernanceSettingKeys.Authentication.AtprotoLoginEnabled))!.Value).IsEqualTo("true");
    }

    [Test]
    [Arguments("scalar")]
    [Arguments("batch")]
    [Arguments("control-plane")]
    public async Task NativeSettingHandlers_RejectUnsafeVisitorModeWithoutPartialEffects(string surface)
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        var entity = await fixture.SeedEventAsync(accountRequired: true);
        if (surface == "batch")
        {
            var result = await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<UpdateSettingBatchCommand, BatchUpdateResponseDto>>().ExecuteAsync(new()
            {
                Category = SettingRegistry.Get(ModeKey)!.Category,
                Scope = SettingScope.Instance,
                Mode = BatchUpdateMode.Strict,
                Values = new Dictionary<string, string>
                {
                    [ModeKey] = "AnonymousOnly",
                    [GovernanceSettingKeys.PublicExperience.EventCatalogLabel] = "Uncommitted label"
                }
            }, CancellationToken.None);
            await Assert.That(result.Success).IsFalse();
            await Assert.That(result.Results.All(item => !item.Applied)).IsTrue();
            await Assert.That(await fixture.Services.GetRequiredService<ISystemSettingRepository>()
                .GetByKey(GovernanceSettingKeys.PublicExperience.EventCatalogLabel)).IsNull();
        }
        else
        {
            BaseCommandResponse<Guid> result = surface == "scalar"
                ? await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<UpdateSettingCommand, BaseCommandResponse<Guid>>>().ExecuteAsync(new()
                { Key = ModeKey, Value = "AnonymousOnly", Scope = SettingScope.Instance }, CancellationToken.None)
                : await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<SetInstanceTenantSettingCommand, BaseCommandResponse<Guid>>>()
                    .ExecuteAsync(new(fixture.TenantId, ModeKey, "AnonymousOnly"), CancellationToken.None);
            await Assert.That(result.FailureCode).IsEqualTo(Conflict);
        }
        var stored = await fixture.Services.GetRequiredService<IEventParticipationConfigurationRepository>()
            .GetByEventAndTenantAsync(entity.Id, fixture.TenantId, CancellationToken.None);
        await Assert.That(stored!.ConcurrencyStamp).IsEqualTo(entity.ParticipationConfiguration!.ConcurrencyStamp);
    }

    [Test]
    [Arguments("reset")]
    [Arguments("lock")]
    [Arguments("unlock")]
    public async Task InheritanceTransitions_AreEvaluatedAgainstAffectedEvents(string operation)
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        bool unlocking = operation == "unlock";
        await using (var seed = fixture.CreateIndependentContext())
        {
            seed.BindTenantLease();
            await using var human = new Explore.Persistence.Security.HumanSecuritySourceGate(seed);
            await using var humanLease = await human.AcquireAsync();
            await using var discovery = new EventDiscoveryEnrollmentGate(seed);
            await using var discoveryLease = await discovery.AcquireAsync();
            await using var transaction = await seed.Database.BeginTransactionAsync();
            seed.SystemSettings.Add(new SystemSetting
            {
                Id = Guid.CreateVersion7(),
                SettingKey = ModeKey,
                Value = unlocking ? "\"FullRegistrationAndAuth\"" : "\"AnonymousOnly\"",
                ValueType = SettingValueType.String,
                IsLocked = unlocking,
                CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
            });
            seed.Set<TenantSetting>().Add(new TenantSetting
            {
                Id = Guid.CreateVersion7(),
                TenantId = fixture.TenantId,
                Tenant = null!,
                SettingKey = ModeKey,
                Value = unlocking ? "\"AnonymousOnly\"" : "\"FullRegistrationAndAuth\"",
                CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
            });
            await seed.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await fixture.SeedEventAsync(accountRequired: true);
        BaseCommandResponse<Guid> result = operation switch
        {
            "reset" => await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<ResetSettingCommand, BaseCommandResponse<Guid>>>().ExecuteAsync(new()
            { Key = ModeKey, Scope = SettingScope.Tenant }, CancellationToken.None),
            "lock" => await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<LockSettingCommand, BaseCommandResponse<Guid>>>().ExecuteAsync(new()
            { Key = ModeKey, Scope = SettingScope.Instance }, CancellationToken.None),
            _ => await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<UnlockSettingCommand, BaseCommandResponse<Guid>>>().ExecuteAsync(new()
            { Key = ModeKey, Scope = SettingScope.Instance }, CancellationToken.None)
        };
        await Assert.That(result.FailureCode).IsEqualTo(Conflict);
        await Assert.That((await fixture.Services.GetRequiredService<IVisitorAccessCapabilityResolver>()
            .ResolveAsync(fixture.TenantId)).AllowsAccountRequiredParticipation).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ControlPlaneLockTransitions_PreserveUsableInheritedProviderPolicy(bool locking)
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        fixture.Context.Set<TenantSetting>().Add(new TenantSetting
        {
            Id = Guid.CreateVersion7(),
            TenantId = fixture.TenantId,
            Tenant = null!,
            SettingKey = ModeKey,
            Value = "\"FullRegistrationAndAuth\"",
            IsLocked = !locking,
            CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
        });
        await fixture.Context.SaveChangesAsync();
        await fixture.SeedEventAsync(accountRequired: true);
        var result = locking
            ? await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<LockInstanceTenantSettingCommand, BaseCommandResponse<Guid>>>()
                .ExecuteAsync(new(fixture.TenantId, ModeKey), CancellationToken.None)
            : await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<UnlockInstanceTenantSettingCommand, BaseCommandResponse<Guid>>>()
                .ExecuteAsync(new(fixture.TenantId, ModeKey), CancellationToken.None);
        await Assert.That(result.IsSuccess).IsTrue().Because(result.FailureCode ?? "tenant lock");
        var stored = await fixture.Services.GetRequiredService<ITenantSettingRepository>().GetByTenantAndKey(fixture.TenantId, ModeKey);
        await Assert.That(stored!.IsLocked).IsEqualTo(locking);
        await Assert.That(stored.Value).IsEqualTo("\"FullRegistrationAndAuth\"");
    }

    [Test]
    public async Task ProviderReplacement_IsValidatedAsCompleteBatchAndKeepsOperatorAuthenticationIndependent()
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        await RetainOperatorLoginAsync(fixture, AuthenticationProviderKind.Atproto);
        await ProviderService(fixture).ApplyConfigurationAsync(ProviderCommand(fixture, new()
        {
            CredentialAuthority = "none",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://original.example.test"
        }));
        await fixture.SeedEventAsync(accountRequired: true);
        await ProviderService(fixture).ApplyConfigurationAsync(ProviderCommand(fixture, new()
        {
            CredentialAuthority = "local",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://events.example.test"
        }));
        var capability = await fixture.Services.GetRequiredService<IVisitorAccessCapabilityResolver>().ResolveAsync(fixture.TenantId);
        await Assert.That(capability.AllowsAccountRequiredParticipation).IsTrue();
        await Assert.That(capability.SignupDestinations.Select(destination => destination.Provider))
            .IsEquivalentTo(new[] { AuthenticationProviderKind.Local, AuthenticationProviderKind.Atproto });
        var authentication = await fixture.Services.GetRequiredService<IAuthProviderConfigurationService>().ReadConfigurationAsync();
        await Assert.That(authentication.CredentialAuthority).IsEqualTo("local");
        await Assert.That(authentication.AtprotoEnabled).IsTrue();
        await Assert.That(authentication.AtprotoPublicUrl).IsEqualTo("https://events.example.test");
    }

    [Test]
    public async Task RepositoryBypassesRejectVisitorKeysBeforeAnyBatchWrite_AndUnrelatedWritesRemainAvailable()
    {
        await using var fixture = await ReadyAsync();
        var systems = fixture.Services.GetRequiredService<ISystemSettingRepository>();
        var tenants = fixture.Services.GetRequiredService<ITenantSettingRepository>();
        var setting = new SystemSetting { SettingKey = ModeKey, Value = "\"AnonymousOnly\"" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => systems.UpsertAsync(setting));
        await Assert.ThrowsAsync<InvalidOperationException>(() => systems.UpsertLockAsync(setting));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Services.GetRequiredService<IUnitOfWork>()
            .ExecuteSerializableAsync(token => systems.UpsertInCurrentTransactionAsync(setting, token)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tenants.SetValueAsync(fixture.TenantId, ModeKey, setting.Value));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tenants.RemoveOverrideAsync(fixture.TenantId, ModeKey));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tenants.LockAsync(fixture.TenantId, ModeKey, fixture.UserId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tenants.UnlockAsync(fixture.TenantId, ModeKey, fixture.UserId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tenants.UpsertManyForTenantAsync(fixture.TenantId,
            [new(GovernanceSettingKeys.PublicExperience.EventCatalogLabel, "\"No partial write\"", false),
             new(ModeKey, setting.Value, false)], fixture.UserId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tenants.CreateManyForTenantAsync(fixture.TenantId,
            [new(GovernanceSettingKeys.PublicExperience.EventCatalogLabel, "\"No partial write\"", false),
             new(ModeKey, setting.Value, false)], fixture.UserId, DateTime.UtcNow));
        await Assert.That(await tenants.GetByTenantAndKey(fixture.TenantId, GovernanceSettingKeys.PublicExperience.EventCatalogLabel)).IsNull();
        await GrantAdministratorAsync(fixture);
        var update = await fixture.Services.GetRequiredService<ICommandHandler<UpdateSettingCommand, BaseCommandResponse<Guid>>>()
            .ExecuteAsync(new()
            {
                Scope = SettingScope.Tenant,
                Key = GovernanceSettingKeys.PublicExperience.EventCatalogLabel,
                Value = "Community events"
            }, CancellationToken.None);
        await Assert.That(update.IsSuccess).IsTrue();
        await Assert.That((await tenants.GetByTenantAndKey(fixture.TenantId, GovernanceSettingKeys.PublicExperience.EventCatalogLabel))!.Value)
            .IsEqualTo("\"Community events\"");
    }

    [Test]
    public async Task MissingOuterOwnership_IsRejectedBeforeVisitorMutationEvenInsideSerializableTransaction()
    {
        await using var fixture = await ReadyAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fixture.Services.GetRequiredService<IUnitOfWork>()
            .ExecuteSerializableAsync(token => Writer(fixture).ApplyInternalAsync(
                [new(null, ModeKey, VisitorAccessSettingMutationKind.SetValue, "\"AnonymousOnly\"")], fixture.UserId, token)));
        await Assert.That(await fixture.Services.GetRequiredService<ISystemSettingRepository>().GetByKey(ModeKey)).IsNull();
    }

    [Test]
    public async Task ReadConfigurationReturnsLocalAuthorityAndDisabledAtproto()
    {
        await using var fixture = await EventVisitorCapabilitySqliteFixture.CreateAsync();
        await GrantAdministratorAsync(fixture);
        var service = ProviderService(fixture);
        await service.ApplyConfigurationAsync(ProviderCommand(fixture,
            new() { CredentialAuthority = "local" }));
        AuthProviderConfigurationDto result = await service.ReadConfigurationAsync();
        await Assert.That(result.CredentialAuthority).IsEqualTo("local");
        await Assert.That(result.AtprotoEnabled).IsFalse();
    }

    [Test]
    public async Task ApplyConfigurationPersistsCredentialAuthorityAsJsonString()
    {
        await using var fixture = await EventVisitorCapabilitySqliteFixture.CreateAsync();
        await GrantAdministratorAsync(fixture);
        await ProviderService(fixture).ApplyConfigurationAsync(ProviderCommand(fixture,
            new() { CredentialAuthority = "local" }));
        var setting = await fixture.Services.GetRequiredService<ISystemSettingRepository>()
            .GetByKey(GovernanceSettingKeys.Authentication.PrimaryProviderId);
        await Assert.That(setting!.Value).IsEqualTo("\"local\"");
        await Assert.That(setting.ValueType).IsEqualTo(SettingValueType.String);
    }

    [Test]
    public async Task ReadConfigurationHonorsDeploymentOverridesIndependently()
    {
        await using var fixture = await EventVisitorCapabilitySqliteFixture.CreateAsync();
        fixture.Context.SystemSettings.AddRange(
            new SystemSetting
            {
                Id = Guid.CreateVersion7(),
                SettingKey = GovernanceSettingKeys.Authentication.PrimaryProviderId,
                Value = "\"keycloak\"",
                ValueType = SettingValueType.String,
                CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
            },
            new SystemSetting
            {
                Id = Guid.CreateVersion7(),
                SettingKey = GovernanceSettingKeys.Authentication.AtprotoLoginEnabled,
                Value = "false",
                ValueType = SettingValueType.Boolean,
                CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
            });
        await fixture.Context.SaveChangesAsync();
        var deployment = fixture.Services.GetRequiredService<IConfiguration>();
        deployment["Authentication:CredentialAuthority"] = "none";
        deployment["Authentication:Atproto:Enabled"] = "true";
        AuthProviderConfigurationDto result = await ProviderService(fixture).ReadConfigurationAsync();
        await Assert.That(result.CredentialAuthority).IsEqualTo("none");
        await Assert.That(result.AtprotoEnabled).IsTrue();
        await Assert.That(result.LockCredentialAuthority).IsTrue();
        await Assert.That(result.LockAtprotoEnabled).IsTrue();
    }

    [Test]
    public async Task ApplyAtprotoOnlyPersistsEnabledAtprotoAxis()
    {
        await using var fixture = await EventVisitorCapabilitySqliteFixture.CreateAsync();
        await GrantAdministratorAsync(fixture);
        await RetainOperatorLoginAsync(fixture, AuthenticationProviderKind.Atproto);
        await ProviderService(fixture).ApplyConfigurationAsync(ProviderCommand(fixture, new()
        {
            CredentialAuthority = "none",
            AtprotoEnabled = true,
            AtprotoPublicUrl = "https://events.example.test"
        }));
        await Assert.That((await fixture.Services.GetRequiredService<ISystemSettingRepository>()
            .GetByKey(GovernanceSettingKeys.Authentication.AtprotoLoginEnabled))!.Value).IsEqualTo("true");
    }

    [Test]
    public async Task ProviderRoot_RejectsLastPathRemovalAndPreservesUnchangedCompleteGroupFields()
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        await SelectUnusablePrimaryLoginAsync(fixture);
        await RetainOperatorLoginAsync(fixture, AuthenticationProviderKind.Atproto);
        await fixture.SeedEventAsync(accountRequired: true);
        var service = ProviderService(fixture);
        AuthProviderConfigurationDto previous = await service.ReadConfigurationAsync();
        await Assert.That(previous.CredentialAuthority).IsEqualTo("keycloak");
        await Assert.That((await fixture.Services.GetRequiredService<IVisitorAccessCapabilityResolver>()
            .ResolveAsync(fixture.TenantId)).SignupDestinations.Single().Provider).IsEqualTo(AuthenticationProviderKind.Atproto);
        var groupRows = fixture.Context.SystemSettings.AsNoTracking()
            .Where(row => VisitorAccessCapabilityResolver.AuthoritySettingKeys.Contains(row.SettingKey))
            .OrderBy(row => row.SettingKey)
            .Select(row => new
            {
                row.Id,
                row.SettingKey,
                row.Value,
                row.SettingValueTypeId,
                row.IsLocked,
                row.AllowedValues,
                row.Description,
                row.Category,
                row.DisplayOrder,
                row.CreatedAt,
                row.CreatedBy,
                row.UpdatedAt,
                row.UpdatedBy
            });
        var beforeRows = await groupRows.ToListAsync();
        var configuration = new AuthProviderConfigurationWriteDto
        {
            CredentialAuthority = "local",
            LockCredentialAuthority = previous.LockCredentialAuthority,
            KeycloakAuthority = previous.KeycloakAuthority,
            KeycloakClientId = previous.KeycloakClientId,
            AtprotoEnabled = previous.AtprotoEnabled,
            AtprotoPublicUrl = previous.AtprotoPublicUrl,
            LockAtprotoEnabled = previous.LockAtprotoEnabled,
            KeycloakPublicOnboardingPolicy = previous.KeycloakPublicOnboardingPolicy,
            KeycloakPublicSignupUrl = previous.KeycloakPublicSignupUrl
        };
        await Assert.ThrowsAsync<Explore.Application.Exceptions.ConcurrencyConflictException>(() =>
            service.ApplyConfigurationAsync(ProviderCommand(fixture, configuration with
            {
                CredentialAuthority = "none",
                AtprotoPublicUrl = "http://uncommitted.example.test",
                KeycloakAuthority = "https://uncommitted.example.test"
            })));
        await Assert.That(await fixture.Services.GetRequiredService<ISystemSettingRepository>()
            .GetByKey(GovernanceSettingKeys.Authentication.KeycloakAuthority)).IsNull();
        await Assert.That((await groupRows.ToListAsync()).SequenceEqual(beforeRows)).IsTrue();
        await Assert.That((await fixture.Services.GetRequiredService<IVisitorAccessCapabilityResolver>()
            .ResolveAsync(fixture.TenantId)).AllowsAccountRequiredParticipation).IsTrue();
        await service.ApplyConfigurationAsync(ProviderCommand(fixture, configuration with
        { KeycloakAuthority = "https://configured.example.test" }));
        AuthProviderConfigurationDto after = await service.ReadConfigurationAsync();
        await Assert.That(after.AtprotoEnabled).IsTrue();
        await Assert.That(after.AtprotoPublicUrl).IsEqualTo(previous.AtprotoPublicUrl);
        await Assert.That(after.LockAtprotoEnabled).IsEqualTo(previous.LockAtprotoEnabled);
        await Assert.That(after.CredentialAuthority).IsEqualTo("local");
        await Assert.That(after.LockCredentialAuthority).IsEqualTo(previous.LockCredentialAuthority);
        await Assert.That(after.KeycloakClientId).IsEqualTo(previous.KeycloakClientId);
        await Assert.That(after.KeycloakPublicOnboardingPolicy).IsEqualTo(previous.KeycloakPublicOnboardingPolicy);
        await Assert.That(after.KeycloakPublicSignupUrl).IsEqualTo(previous.KeycloakPublicSignupUrl);
        await Assert.That(after.KeycloakAuthority).IsEqualTo("https://configured.example.test");
    }

    [Test]
    public async Task PlanAssignment_RejectsUnsafeModeAndRollsBackOtherPlanSettings()
    {
        await using var fixture = await ReadyAsync();
        await GrantAdministratorAsync(fixture);
        await fixture.SeedEventAsync(accountRequired: true);
        var repository = fixture.Services.GetRequiredService<ITenantPlanRepository>();
        var now = DateTime.UtcNow;
        var plan = new TenantPlan { Id = Guid.CreateVersion7(), Key = $"visitor-{Guid.CreateVersion7():N}", DisplayName = "Visitor plan", CreatedAt = now };
        var version = new TenantPlanVersion
        {
            Id = Guid.CreateVersion7(),
            TenantPlan = plan,
            TenantPlanId = plan.Id,
            VersionNumber = 1,
            TenantPlanStatusId = (int)TenantPlanStatusEnum.Published,
            PriceAmount = 9.95m,
            CurrencyCode = "EUR",
            BillingPeriod = "monthly",
            IsActiveForProvisioning = true,
            CreatedAt = now,
            Settings = [new() { Id = Guid.CreateVersion7(), SettingKey = ModeKey, JsonValue = "\"AnonymousOnly\"", CreatedAt = now },
                new() { Id = Guid.CreateVersion7(), SettingKey = GovernanceSettingKeys.PublicExperience.EventCatalogLabel,
                    JsonValue = "\"Uncommitted plan label\"", CreatedAt = now }]
        };
        var assignment = await repository.CreateAssignmentAsync(new TenantPlanAssignment
        {
            Id = Guid.CreateVersion7(),
            TenantId = fixture.TenantId,
            Tenant = null!,
            TenantPlan = plan,
            TenantPlanId = plan.Id,
            TenantPlanVersion = version,
            TenantPlanVersionId = version.Id,
            TenantPlanAssignmentStatusId = (int)TenantPlanAssignmentStatusEnum.Active,
            AssignedByUserId = fixture.UserId,
            AssignedAt = now,
            CreatedAt = now
        });
        var result = await fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.ICommandHandler<ApplyInstanceTenantPlanAssignmentCommand, BaseCommandResponse<Guid>>>()
            .ExecuteAsync(new(fixture.TenantId, assignment.Id, fixture.UserId), CancellationToken.None);
        await Assert.That(result.FailureCode).IsEqualTo(Conflict);
        await Assert.That(await fixture.Services.GetRequiredService<ITenantSettingRepository>()
            .GetByTenantAndKey(fixture.TenantId, GovernanceSettingKeys.PublicExperience.EventCatalogLabel)).IsNull();
        await Assert.That((await repository.GetAssignmentAsync(assignment.Id))!.UpdatedAt).IsNull();
    }

    [Test]
    public async Task ManifestBoundary_DoesNotBroadenProhibitedVisitorKeys_AndAllowsExistingCatalogWrites()
    {
        await using var fixture = await ReadyAsync();
        var boundary = fixture.Services.GetRequiredService<IConfigurationManifestInstanceSettingMutationBoundary>();
        var unitOfWork = fixture.Services.GetRequiredService<IUnitOfWork>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.ExecuteSerializableAsync(token =>
            boundary.ApplyInCurrentTransactionAsync(new(
                [new(ModeKey, "\"AnonymousOnly\""),
                 new(GovernanceSettingKeys.PublicExperience.EventCatalogLabel, "\"Not committed\"")], fixture.UserId, DateTime.UtcNow), token)));
        var systems = fixture.Services.GetRequiredService<ISystemSettingRepository>();
        await Assert.That(await systems.GetByKey(GovernanceSettingKeys.PublicExperience.EventCatalogLabel)).IsNull();
        await GrantAdministratorAsync(fixture);
        if (!await fixture.Context.PaidEventPolicyVersions.AnyAsync())
        {
            fixture.Context.PaidEventPolicyVersions.Add(PaidEventPolicyVersion.CreateDefaultInstance());
            await fixture.Context.SaveChangesAsync();
        }
        var human = fixture.Services.GetRequiredService<IHumanCommitScopePreparation>();
        await human.PrepareAsync(CancellationToken.None);
        await using var scope = fixture.CreateScope();
        var context = await fixture.Services.GetRequiredService<IGlobalExploreDbContextFactory>().CreateDbContextAsync();
        context.BindConfigurationInstanceImportOwner();
        var lease = scope.ServiceProvider.GetRequiredService<ExploreDbContextExecutionLease>();
        lease.Bind(context, null);
        lease.BindHuman(human.Subject!, HumanAdministratorCommitPurpose.ConfigurationImport, null, fixture.Lifetime);
        lease.BindOriginalCredential(scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>()
            .HttpContext ?? throw new InvalidOperationException("The original authenticated request is required."));
        var snapshot = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteSerializableAsync(token =>
            scope.ServiceProvider.GetRequiredService<ConfigurationManifestCurrentStateReader>()
                .ReadImportSnapshotAsync(ConfigurationManifestExportView.Portable, ConfigurationManifestExportScope.InstanceAndTenants, token));
        var manifest = JsonNode.Parse(snapshot.Utf8Json.Span)!;
        manifest["spec"]!["instance"]!["settings"]![GovernanceSettingKeys.PublicExperience.EventCatalogLabel] =
            "Manifest events";
        var sessions = scope.ServiceProvider.GetRequiredService<ConfigurationImportSessionApplicationService>();
        var created = await sessions.CreateInstanceAsync(JsonSerializer.SerializeToUtf8Bytes(manifest), CancellationToken.None);
        var request = new ConfigurationImportPreviewRequest
        {
            SelectedSectionKeys = ["instance.settings"],
            Mappings = new Dictionary<string, string>(),
            ApplyMode = ConfigurationImportApplyMode.ApplySelected,
            GrantedApprovalCodes = []
        };
        await Assert.That((await sessions.PreviewInstanceAsync(
            created.SessionId, created.AccessToken, request, CancellationToken.None)).IsApplyReady).IsTrue();
        ConfigurationImportOperationResult result =
            await scope.ServiceProvider.GetRequiredService<ConfigurationImportApplyService>()
                .ApplyInstanceAsync(created.SessionId, created.AccessToken, request, human.Subject!, null, null, CancellationToken.None);
        await Assert.That(result.Status).IsEqualTo(ConfigurationImportOperationStatus.Applied);
        await Assert.That((await systems.GetByKey(GovernanceSettingKeys.PublicExperience.EventCatalogLabel))!.Value)
            .IsEqualTo("\"Manifest events\"");
    }

    private static AuthProviderConfigurationService ProviderService(EventVisitorCapabilitySqliteFixture fixture)
    {
        IConfiguration configuration = fixture.Services.GetRequiredService<IConfiguration>();
        var unitOfWork = new EfCoreUnitOfWork(fixture.Context);
        var mutationLock = new RelationalSettingMutationLock(fixture.Context, unitOfWork);
        return new AuthProviderConfigurationService(SystemSettingRepository.CreateReadOnly(fixture.Context, mutationLock), configuration,
            fixture.Services.GetRequiredService<Explore.Application.Contracts.Operations.IPolicyMutationExecutionScopeFactory>(),
            new KeycloakConnectionResolver(fixture.Services.GetRequiredService<ISecretResolver>(), configuration));
    }

    private sealed record SeedTenant(Guid TenantId) : Explore.Application.Contracts.Infrastructure.ITenantContext;

    private static async Task RetainOperatorLoginAsync(
        EventVisitorCapabilitySqliteFixture fixture, AuthenticationProviderKind provider)
    {
        await using var seed = fixture.CreateIndependentContext();
        seed.BindTenantLease();
        seed.UserExternalLogins.Add(new UserExternalLogin
        {
            Id = Guid.CreateVersion7(),
            UserId = fixture.UserId,
            User = null!,
            AuthenticationProviderId = (int)provider,
            AuthenticationProvider = null!,
            ProviderKey = provider == AuthenticationProviderKind.Atproto
                ? "did:plc:abcdefghijklmnopqrstuvwx" : $"operator-{fixture.UserId:N}",
            CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
        });
        await seed.SaveChangesAsync();
    }

    private static async Task SelectUnusablePrimaryLoginAsync(EventVisitorCapabilitySqliteFixture fixture)
    {
        // The operator already authenticated through Local. These visitor deployment
        // facts leave secondary ATProto as the only usable login for new requests.
        var configuration = fixture.Services.GetRequiredService<IConfiguration>();
        configuration["Keycloak:Authority"] = string.Empty;
        configuration["Keycloak:ClientId"] = string.Empty;
        fixture.Context.SystemSettings.Add(new SystemSetting
        {
            Id = Guid.CreateVersion7(),
            SettingKey = GovernanceSettingKeys.Authentication.PrimaryProviderId,
            Value = "\"keycloak\"",
            ValueType = SettingValueType.String,
            CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
        });
        await fixture.Context.SaveChangesAsync();
    }

    private static UpdateAuthProviderConfigurationCommand ProviderCommand(
        EventVisitorCapabilitySqliteFixture fixture, AuthProviderConfigurationWriteDto configuration) => new()
        {
            UserId = fixture.UserId,
            Patch = new() { Configuration = OptionalUpdate<AuthProviderConfigurationWriteDto>.Set(configuration) }
        };

    private static IVisitorAccessSettingsWriter Writer(EventVisitorCapabilitySqliteFixture fixture) =>
        fixture.Services.GetRequiredService<IVisitorAccessSettingsWriter>();

    private static async Task<EventVisitorCapabilitySqliteFixture> ReadyAsync()
    {
        var fixture = await EventVisitorCapabilitySqliteFixture.CreateAsync();
        try
        {
            foreach (var (key, value, type) in new[]
            {
                (GovernanceSettingKeys.Authentication.AtprotoLoginEnabled, "true", SettingValueType.Boolean),
                (GovernanceSettingKeys.Authentication.AtprotoPublicUrl, "\"https://events.example.test\"", SettingValueType.String)
            })
            {
                fixture.Context.SystemSettings.Add(new SystemSetting
                {
                    Id = Guid.CreateVersion7(),
                    SettingKey = key,
                    Value = value,
                    ValueType = type,
                    CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime
                });
            }
            await fixture.Context.SaveChangesAsync();
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    private static async Task GrantAdministratorAsync(EventVisitorCapabilitySqliteFixture fixture)
    {
        var role = await fixture.Context.Roles.SingleAsync(role => role.MasterCode == "platform.admin");
        await fixture.Services.GetRequiredService<IPlatformUserRoleRepository>().Create(new PlatformUserRole
        {
            Id = Guid.CreateVersion7(),
            UserId = fixture.UserId,
            User = null!,
            RoleId = role.Id,
            Role = role,
            GrantedAt = DateTime.UtcNow
        });
        Guid tenantUserId = await fixture.Context.TenantUsers.Where(user => user.UserId == fixture.UserId)
            .Select(user => user.Id).SingleAsync();
        await fixture.Services.GetRequiredService<ITenantUserRoleGrantRepository>().Create(new TenantUserRoleGrant
        {
            Id = Guid.CreateVersion7(),
            TenantId = fixture.TenantId,
            Tenant = null!,
            TenantUserId = tenantUserId,
            TenantUser = null!,
            RoleId = (int)RoleEnum.TenantAdmin,
            Role = null!,
            RoleScopeId = (int)RoleScopeEnum.Tenant,
            GrantedAt = DateTime.UtcNow
        });
    }
}
