using System.Text.Json.Nodes;
using Event.Api.IntegrationTests.Fixtures;
using Explore.Application.Contracts.Operations;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.Models.Common;
using Explore.Application.Notifications;
using Explore.Domain.Constants;
using Explore.Domain.Modules;
using Explore.Domain.Settings.Documents;
using Explore.Persistence;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Persistence.Repositories;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Api.IntegrationTests.Authentication;

public sealed partial class HumanSettingsMutationPreparationTests
{
    private static async Task SeedGovernanceSourceAsync(LocalIdentityLifecycleHttpFixture fixture, string key, string value)
    {
        await using var global = await fixture.CreateGlobalContextAsync();
        await SeedSpecializedSettingAsync(global, key, value);
        await global.SaveChangesAsync();
    }

    [Test]
    [Arguments("commit")]
    [Arguments("projection-corrupt")]
    [Arguments("expiry")]
    public async Task GovernanceModulePatchOwnsItsOriginalCapabilityProjection(string outcome)
    {
        var observation = new TypedObservation();
        await using var fixture = await LocalIdentityLifecycleHttpFixture.CreateAsync(
            configureServices: services => ConfigureTypedObservation(services, observation));
        await SeedPlatformAdministratorAsync(fixture);
        Guid moduleId;
        Guid capabilityId;
        await SeedGovernanceSourceAsync(fixture, GovernanceSettingKeys.Modules.TechEnabled, "false");
        await using (var seed = await fixture.CreateTenantContextAsync())
        {
            var module = await seed.Set<ModuleDefinition>().SingleOrDefaultAsync(row => row.ModuleKey == "Mod_Tech");
            if (module is null)
            {
                module = new() { Id = Guid.CreateVersion7(), ModuleKey = "Mod_Tech", Name = "Technology", IsActive = true };
                seed.Add(module);
            }
            moduleId = module.Id;
            var capability = await seed.Set<TenantCapability>().SingleOrDefaultAsync(row =>
                row.TenantId == PlatformDefaults.DefaultTenantId && row.ModuleId == moduleId);
            if (capability is null)
            {
                capability = new()
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = PlatformDefaults.DefaultTenantId,
                    Tenant = null!,
                    ModuleId = moduleId,
                    Module = null!,
                    CreatedAt = fixture.Clock.GetUtcNow().UtcDateTime,
                    EnabledAt = fixture.Clock.GetUtcNow().AddDays(-1).UtcDateTime
                };
                seed.Add(capability);
            }
            capability.IsEnabled = false;
            capability.ConfigurationJson = "{\"retained\":true}";
            capabilityId = capability.Id;
            await seed.SaveChangesAsync();
        }
        await using var request = await Request.CreateAsync(fixture);
        await using var selected = await request.Services.GetRequiredService<IPolicyMutationExecutionScopeFactory>()
            .CreateAsync(PolicyMutationScope.MixedSettingsInstance, CancellationToken.None);
        var owner = selected.Services.GetRequiredService<ExploreDbContext>();
        var notices = new List<SettingChangedNotification>();
        observation.BeforeComplete = async (_, original) =>
        {
            var token = TestContext.Current!.Execution.CancellationToken;
            var image = JsonNode.Parse(await MixedSettingsDataImage.ReadTypedSqliteAsync(owner, original, token))!;
            var current = image[nameof(TenantCapability)]!.AsArray().Single(row =>
                Guid.Parse(row![nameof(TenantCapability.Id)]!.GetValue<string>()) == capabilityId)!.AsObject();
            await Assert.That(Guid.Parse(current[nameof(TenantCapability.TenantId)]!.GetValue<string>()))
                .IsEqualTo(PlatformDefaults.DefaultTenantId);
            await Assert.That(current[nameof(TenantCapability.IsEnabled)]!.GetValue<bool>()).IsTrue();
            if (outcome == "projection-corrupt")
            {
                var altered = current.DeepClone().AsObject();
                altered[nameof(TenantCapability.ConfigurationJson)] = new JsonObject { ["retained"] = false };
                await TypedSettingsSqliteWriter.WriteAsync(owner, owner.Database.CurrentTransaction!.GetDbTransaction(),
                    typeof(TenantCapability), capabilityId, current, altered, token);
            }
        };
        observation.AfterTerminalRead = () =>
        {
            if (outcome == "expiry") ExpireMixedCredential(fixture, selected.Services);
        };
        var operation = ExecuteGovernanceAsync(new UpdateModuleSettingsCommand
        {
            UserId = fixture.Binding.LocalSubjectId,
            Patch = new() { EnableTechModule = OptionalUpdate<bool>.Set(true) }
        }, selected.Services, new TypedNotifications(owner, notices));
        if (outcome == "commit") await Assert.That((await operation).IsSuccess).IsTrue();
        else await Assert.ThrowsAsync<UnauthorizedAccessException>(() => operation);
        await using var independent = await fixture.CreateTenantContextAsync();
        var stored = await independent.Set<TenantCapability>().AsNoTracking().SingleAsync(row => row.Id == capabilityId);
        await Assert.That(stored.IsEnabled).IsEqualTo(outcome == "commit");
        await Assert.That(stored.ModuleId).IsEqualTo(moduleId);
        await Assert.That(stored.ConfigurationJson).IsEqualTo("{\"retained\":true}");
        await Assert.That(await independent.SystemSettings.Where(row => row.SettingKey == GovernanceSettingKeys.Modules.TechEnabled)
            .Select(row => row.Value).SingleAsync()).IsEqualTo(outcome == "commit" ? "true" : "false");
        await Assert.That(notices.Count).IsEqualTo(outcome == "commit" ? 1 : 0);
    }

    [Test]
    [Arguments(false, "commit")]
    [Arguments(true, "commit")]
    [Arguments(false, "projection-corrupt")]
    [Arguments(true, "expiry")]
    public async Task GovernanceBrandingPatchOwnsTheOriginalDefaultTenantDocument(bool absent, string outcome)
    {
        var observation = new TypedObservation();
        await using var fixture = await LocalIdentityLifecycleHttpFixture.CreateAsync(
            configureServices: services => ConfigureTypedObservation(services, observation));
        await SeedPlatformAdministratorAsync(fixture);
        await SeedGovernanceSourceAsync(fixture, GovernanceSettingKeys.Branding.DisplayName, "\"Before\"");
        await using (var seed = await fixture.CreateTenantContextAsync())
        {
            await seed.Set<TenantSettingsDocument>().Where(row => row.TenantId == PlatformDefaults.DefaultTenantId
                && row.DocumentKey == SettingsDocumentKeys.Tenant.Branding).ExecuteDeleteAsync();
            if (!absent)
            {
                var document = TenantBrandingSettingsDocumentDefaults.Create(PlatformDefaults.DefaultTenantId, "Before");
                document.UpdatePayload(document.SchemaVersion, document.DefaultsVersion,
                    "{\"displayName\":\"Before\",\"logoUrl\":\"https://brand.example.test/kept.svg\",\"faviconUrl\":null,\"customCssUrl\":null}");
                seed.Add(document);
                await seed.SaveChangesAsync();
            }
        }
        await using var request = await Request.CreateAsync(fixture);
        await using var selected = await request.Services.GetRequiredService<IPolicyMutationExecutionScopeFactory>()
            .CreateAsync(PolicyMutationScope.MixedSettingsInstance, CancellationToken.None);
        var owner = selected.Services.GetRequiredService<ExploreDbContext>();
        var notices = new List<SettingChangedNotification>();
        observation.BeforeComplete = async (_, original) =>
        {
            var token = TestContext.Current!.Execution.CancellationToken;
            var image = JsonNode.Parse(await MixedSettingsDataImage.ReadTypedSqliteAsync(owner, original, token))!;
            var document = image[nameof(TenantSettingsDocument)]!.AsArray().Single(row =>
                row![nameof(TenantSettingsDocument.DocumentKey)]!.GetValue<string>() == SettingsDocumentKeys.Tenant.Branding)!.AsObject();
            await Assert.That(Guid.Parse(document[nameof(TenantSettingsDocument.TenantId)]!.GetValue<string>()))
                .IsEqualTo(PlatformDefaults.DefaultTenantId);
            await Assert.That(document[nameof(TenantSettingsDocument.PayloadJson)]!["displayName"]!.GetValue<string>()).IsEqualTo("After");
            await Assert.That(notices.Count).IsEqualTo(0);
            if (outcome == "projection-corrupt")
            {
                var altered = document.DeepClone().AsObject();
                altered[nameof(TenantSettingsDocument.PayloadJson)] = new JsonObject { ["displayName"] = "Substituted" };
                var id = Guid.Parse(document[nameof(TenantSettingsDocument.Id)]!.GetValue<string>());
                await TypedSettingsSqliteWriter.WriteAsync(owner, owner.Database.CurrentTransaction!.GetDbTransaction(),
                    typeof(TenantSettingsDocument), id, document, altered, token);
            }
        };
        observation.AfterTerminalRead = () =>
        {
            if (outcome == "expiry") ExpireMixedCredential(fixture, selected.Services);
        };
        var operation = ExecuteGovernanceAsync(new UpdateBrandingSettingsCommand
        {
            UserId = fixture.Binding.LocalSubjectId,
            Patch = new() { DefaultBrandDisplayName = OptionalUpdate<string?>.Set(" After ") }
        }, selected.Services, new TypedNotifications(owner, notices));
        if (outcome == "commit") await Assert.That((await operation).IsSuccess).IsTrue();
        else await Assert.ThrowsAsync<UnauthorizedAccessException>(() => operation);
        await using var independent = await fixture.CreateTenantContextAsync();
        var stored = await independent.Set<TenantSettingsDocument>().AsNoTracking().SingleOrDefaultAsync(row =>
            row.TenantId == PlatformDefaults.DefaultTenantId && row.DocumentKey == SettingsDocumentKeys.Tenant.Branding);
        await Assert.That(stored is not null).IsEqualTo(!absent || outcome == "commit");
        if (stored is not null)
        {
            using var payload = System.Text.Json.JsonDocument.Parse(stored.PayloadJson);
            await Assert.That(payload.RootElement.GetProperty("displayName").GetString()).IsEqualTo(outcome == "commit" ? "After" : "Before");
            if (!absent)
                await Assert.That(payload.RootElement.GetProperty("logoUrl").GetString()).IsEqualTo("https://brand.example.test/kept.svg");
        }
        await Assert.That(await independent.SystemSettings.Where(row => row.SettingKey == GovernanceSettingKeys.Branding.DisplayName)
            .Select(row => row.Value).SingleAsync()).IsEqualTo(outcome == "commit" ? "\"After\"" : "\"Before\"");
        await Assert.That(notices.Count).IsEqualTo(outcome == "commit" ? 1 : 0);
    }

    [Test]
    [Arguments("commit")]
    [Arguments("unchanged")]
    [Arguments("revision-corrupt")]
    [Arguments("expiry")]
    public async Task GovernanceSmtpDelegationAndOrdinarySettingsSettleOnOneOriginalOwner(string outcome)
    {
        var observation = new TypedObservation();
        await using var fixture = await LocalIdentityLifecycleHttpFixture.CreateAsync(
            configureServices: services => ConfigureTypedObservation(services, observation));
        await SeedPlatformAdministratorAsync(fixture);
        await using (var seed = await fixture.CreateGlobalContextAsync())
        {
            await SeedSpecializedSettingAsync(seed, GovernanceSettingKeys.TenantDelegation.LockSmtp, outcome == "unchanged" ? "true" : "false");
            await SeedSpecializedSettingAsync(seed, GovernanceSettingKeys.TenantDelegation.LockStorage, outcome == "unchanged" ? "true" : "false");
            await SeedSpecializedSettingAsync(seed, GovernanceSettingKeys.Email.DeliveryEnabled, "false");
            await seed.SaveChangesAsync();
        }
        long previous;
        await using (var before = await fixture.CreateGlobalContextAsync())
            previous = await before.EmailDispatchProcessorStates.Where(row => row.ProcessorCode == EmailDispatchOutboxRepository.SmtpProcessorCode)
                .Select(row => (long?)row.DeliveryPolicyRevision).SingleOrDefaultAsync() ?? 0;
        await using var request = await Request.CreateAsync(fixture);
        await using var selected = await request.Services.GetRequiredService<IPolicyMutationExecutionScopeFactory>()
            .CreateAsync(PolicyMutationScope.MixedSettingsInstance, CancellationToken.None);
        var owner = selected.Services.GetRequiredService<ExploreDbContext>();
        var notices = new List<SettingChangedNotification>();
        observation.BeforeComplete = async (_, _) =>
        {
            await Assert.That(notices.Count).IsEqualTo(0);
            await Assert.That(await owner.EmailDispatchProcessorStates.AsNoTracking()
                .Where(row => row.ProcessorCode == EmailDispatchOutboxRepository.SmtpProcessorCode)
                .Select(row => (long?)row.DeliveryPolicyRevision).SingleOrDefaultAsync() ?? 0)
                .IsEqualTo(outcome == "unchanged" ? previous : previous + 1);
            if (outcome == "revision-corrupt")
                await owner.EmailDispatchProcessorStates.Where(row => row.ProcessorCode == EmailDispatchOutboxRepository.SmtpProcessorCode)
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.DeliveryPolicyRevision, previous + 2));
        };
        observation.AfterTerminalRead = () =>
        {
            if (outcome == "expiry") ExpireMixedCredential(fixture, selected.Services);
        };
        var operation = ExecuteGovernanceAsync(new UpdateTenantDelegationSettingsCommand
        {
            UserId = fixture.Binding.LocalSubjectId,
            Patch = new() { LockTenantSmtp = OptionalUpdate<bool>.Set(true), LockTenantStorage = OptionalUpdate<bool>.Set(true) }
        }, selected.Services, new TypedNotifications(owner, notices));
        bool success = outcome is "commit" or "unchanged";
        if (success) await Assert.That((await operation).IsSuccess).IsTrue();
        else await Assert.ThrowsAsync<UnauthorizedAccessException>(() => operation);
        await using var independent = await fixture.CreateGlobalContextAsync();
        foreach (string key in new[] { GovernanceSettingKeys.TenantDelegation.LockSmtp, GovernanceSettingKeys.TenantDelegation.LockStorage })
            await Assert.That(await independent.SystemSettings.Where(row => row.SettingKey == key).Select(row => row.Value).SingleAsync())
                .IsEqualTo(success ? "true" : "false");
        await Assert.That(await independent.EmailDispatchProcessorStates
            .Where(row => row.ProcessorCode == EmailDispatchOutboxRepository.SmtpProcessorCode)
            .Select(row => (long?)row.DeliveryPolicyRevision).SingleOrDefaultAsync() ?? 0).IsEqualTo(outcome == "commit" ? previous + 1 : previous);
        await Assert.That(notices.Count).IsEqualTo(outcome == "commit" ? 2 : outcome == "unchanged" ? 1 : 0);
    }
}
