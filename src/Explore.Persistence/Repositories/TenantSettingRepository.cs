namespace Explore.Persistence.Repositories;

using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Settings;
using Explore.Domain;
using Explore.Domain.Settings;
using Explore.Domain.Settings.Definitions;
using Explore.Persistence.QueryFilters;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Explore.Persistence.Database.ProviderPrimitives;
using Microsoft.EntityFrameworkCore;

public class TenantSettingRepository : ITenantSettingRepository
{
    private readonly ExploreDbContext _dbContext;
    private readonly ISettingMutationLock _mutationLock;
    private readonly HumanSettingsDataBoundary? _humanBoundary;
    private readonly PostgresNativeQueueEnrollment? _enrollment;

    private TenantSettingRepository(ExploreDbContext dbContext, ISettingMutationLock mutationLock)
    {
        _dbContext = dbContext;
        _mutationLock = mutationLock;
    }

    /// <summary>Creates an observation-only repository; every mutation requires a separate admitted owner.</summary>
    public static TenantSettingRepository CreateReadOnly(
        ExploreDbContext context, ISettingMutationLock mutationLock) => new(context, mutationLock);

    public TenantSettingRepository(ExploreDbContext dbContext, ISettingMutationLock mutationLock,
        HumanSettingsDataBoundary humanBoundary, PostgresNativeQueueEnrollment? enrollment = null)
    {
        _dbContext = dbContext;
        _mutationLock = mutationLock;
        _humanBoundary = humanBoundary;
        _enrollment = enrollment;
    }

    public async Task<TenantSetting?> GetByTenantAndKey(
        Guid tenantId,
        string key,
        CancellationToken cancellationToken = default)
    {
        if (_humanBoundary is { OrdinarySource: { } ordinary } boundary)
            return await boundary.ReadOrdinaryTenantAsync(_dbContext, ordinary, tenantId, key, cancellationToken);
        if (_dbContext.IsConfigurationInstanceImportOwner
            && ConfigurationImportRepositoryNativeOperations.For(_dbContext) is { } native)
            return (await native.ReadTenantSettingsAsync(tenantId, [key], cancellationToken)).SingleOrDefault();
        return await _dbContext.TenantSettingOverrides
            .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.SettingKey == key, cancellationToken);
    }

    public async Task SetValueAsync(
        Guid tenantId,
        string key,
        string value,
        CancellationToken cancellationToken = default,
        Guid? actorId = null)
    {
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetValue, value, null, actorId, cancellationToken);
        Explore.Domain.Ai.AiCredentialReference.RejectRetiredSettingMutation(key);
        EventResourceSettingMutationGuard.RejectGenericMutation(key);
        EventResourceProviderBindingDocument.RejectGenericMutation(key);
        VisitorAccessSettingMutationGuard.RejectGenericMutation(key);
        EmailDeliverySettingKeys.RejectGenericMutation(key);
        InstanceOperatorIdentitySettingKeys.RejectGenericMutation(key);
        if (PublicationPolicySettingKeys.All.Contains(key, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Guarded publication-policy settings require coordinated mutation.");
        }

        if (_humanBoundary is { OrdinarySource: { } ordinary } boundary)
        {
            await boundary.RequireOriginalOrdinaryWriter(_dbContext, ordinary, actorId)
                .WriteTenantAsync(ordinary, tenantId, key, HumanSettingsMutationKind.SetValue,
                    value, null, cancellationToken);
            await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetValue, value, null, actorId, cancellationToken);
            return;
        }

        await ExecuteEmailPolicyMutationAsync(tenantId, [key], async token =>
        {
            DateTime now = DateTime.UtcNow;
            int updated = await _dbContext.TenantSettingOverrides
                .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
                .Where(setting => setting.TenantId == tenantId && setting.SettingKey == key)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(setting => setting.Value, value)
                        .SetProperty(setting => setting.UpdatedAt, now)
                        .SetProperty(setting => setting.UpdatedBy, actorId), token);

            if (updated > 0)
                return true;

            _dbContext.TenantSettingOverrides.Add(new TenantSetting
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                Tenant = null!,
                SettingKey = key,
                Value = value,
                IsLocked = false,
                CreatedAt = now,
                CreatedBy = actorId
            });
            await _dbContext.SaveChangesAsync(token);
            return true;
        }, cancellationToken, actorId);
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetValue, value, null, actorId, cancellationToken);
    }

    public async Task<List<TenantSetting>> GetAllForTenant(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.TenantSettingOverrides
            .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<SystemSetting> Instance, IReadOnlyList<TenantSetting> Overrides)> ReadLocationPrivacyAsync(
        Guid tenantId, CancellationToken cancellationToken)
    {
        const string category = "LocationPrivacy";
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Location privacy requires a selected tenant.", nameof(tenantId));
        var settingKeys = LocationPrivacySettingDefinitions.All.Select(definition => definition.Key).ToArray();

        if (_dbContext.Database.IsNpgsql() && !_dbContext.IsConfigurationInstanceImportOwner)
        {
            // Both levels come from the same revision-checked image. Keep the entire
            // instance category so the evaluator still rejects unknown policy keys.
            var settings = await PostgresOrdinarySettingsContract.ReadHierarchyAsync(
                _dbContext, _enrollment ?? throw new UnauthorizedAccessException("Location privacy requires settings enrollment."),
                tenantId, settingKeys, cancellationToken);
            return (settings.System.Where(setting => setting.Category == category).ToArray(),
                settings.Tenant.Where(setting => setting.TenantId == tenantId
                    && settingKeys.Contains(setting.SettingKey, StringComparer.Ordinal)).ToArray());
        }

        var instance = await _dbContext.SystemSettings.AsNoTracking()
            .Where(setting => setting.Category == category).ToListAsync(cancellationToken);
        var overrides = await GetByTenantAndKeys(tenantId, settingKeys, cancellationToken);
        return (instance, overrides);
    }

    public async Task<List<TenantSetting>> GetByTenantAndKeys(
        Guid tenantId,
        IReadOnlyCollection<string> keys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            return [];
        }

        if (_dbContext.IsConfigurationInstanceImportOwner
            && ConfigurationImportRepositoryNativeOperations.For(_dbContext) is { } native)
            return await native.ReadTenantSettingsAsync(tenantId, keys, cancellationToken);

        return await _dbContext.TenantSettingOverrides
            .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
            .AsNoTracking()
            .Where(setting => setting.TenantId == tenantId && keys.Contains(setting.SettingKey))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TenantSetting>> GetByTenantAndKeysForConfigurationExportAsync(
        Guid tenantId,
        IReadOnlyCollection<string> keys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
            return [];
        if (!_dbContext.Database.IsNpgsql() || _dbContext.IsConfigurationInstanceImportOwner)
            return await GetByTenantAndKeys(tenantId, keys, cancellationToken);

        // PostgreSQL exports read through the enrolled ordinary-settings contract, which
        // only exposes the context's bound tenant; a different requested tenant fails closed.
        if (_dbContext.TenantFilterTenantId != tenantId)
            throw new UnauthorizedAccessException("configuration_export_tenant_scope_mismatch");
        var image = await PostgresOrdinarySettingsContract.ReadHierarchyAsync(
            _dbContext, _enrollment
                ?? throw new UnauthorizedAccessException("Tenant configuration reads require ordinary settings enrollment."),
            tenantId, keys, cancellationToken);
        return image.Tenant;
    }

    public Task<List<TenantSetting>> GetByKeyAcrossTenants(
        string key,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _dbContext.TenantSettingOverrides
            .IgnoreTenantFilter(TenantFilterBypassReasons.AtprotoJetstreamGovernanceResolution)
            .AsNoTracking()
            .Where(setting => setting.SettingKey == key)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> RemoveOverrideAsync(
        Guid tenantId,
        string key,
        CancellationToken cancellationToken = default)
    {
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.Remove, null, null, null, cancellationToken);
        EventResourceSettingMutationGuard.RejectGenericMutation(key);
        EventResourceProviderBindingDocument.RejectGenericMutation(key);
        VisitorAccessSettingMutationGuard.RejectGenericMutation(key);
        EmailDeliverySettingKeys.RejectGenericMutation(key);
        InstanceOperatorIdentitySettingKeys.RejectGenericMutation(key);
        if (PublicationPolicySettingKeys.All.Contains(key, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Guarded publication-policy settings require coordinated mutation.");
        }

        if (_humanBoundary is { OrdinarySource: { } ordinary } boundary)
        {
            bool ordinaryChanged = await boundary.RequireOriginalOrdinaryWriter(_dbContext, ordinary, auditActorId: null)
                .WriteTenantAsync(ordinary, tenantId, key, HumanSettingsMutationKind.Remove,
                    null, null, cancellationToken);
            await RequireAsync(tenantId, key, HumanSettingsMutationKind.Remove, null, null, null, cancellationToken);
            return ordinaryChanged;
        }

        bool changed = await ExecuteEmailPolicyMutationAsync(tenantId, [key], async token =>
        {
            int removed = await _dbContext.TenantSettingOverrides
                .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
                .Where(setting => setting.TenantId == tenantId && setting.SettingKey == key)
                .ExecuteDeleteAsync(token);
            return removed > 0;
        }, cancellationToken);
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.Remove, null, null, null, cancellationToken);
        return changed;
    }

    public async Task<bool> LockAsync(
        Guid tenantId,
        string key,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetLock, null, true, actorId, cancellationToken);
        Explore.Domain.Ai.AiCredentialReference.RejectRetiredSettingMutation(key);
        EventResourceSettingMutationGuard.RejectGenericMutation(key);
        EventResourceProviderBindingDocument.RejectGenericMutation(key);
        VisitorAccessSettingMutationGuard.RejectGenericMutation(key);
        EmailDeliverySettingKeys.RejectGenericMutation(key);
        InstanceOperatorIdentitySettingKeys.RejectGenericMutation(key);
        if (PublicationPolicySettingKeys.All.Contains(key, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Guarded publication-policy settings require coordinated mutation.");
        }

        if (_humanBoundary is { OrdinarySource: { } ordinary } boundary)
        {
            bool ordinaryChanged = await boundary.RequireOriginalOrdinaryWriter(_dbContext, ordinary, actorId)
                .WriteTenantAsync(ordinary, tenantId, key, HumanSettingsMutationKind.SetLock,
                    null, true, cancellationToken);
            await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetLock, null, true, actorId, cancellationToken);
            return ordinaryChanged;
        }

        bool changed = await ExecuteEmailPolicyMutationAsync(tenantId, [key], async token =>
        {
            DateTime now = DateTime.UtcNow;
            int updated = await _dbContext.TenantSettingOverrides
                .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
                .Where(setting => setting.TenantId == tenantId
                    && setting.SettingKey == key
                    && !setting.IsLocked)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(setting => setting.IsLocked, true)
                        .SetProperty(setting => setting.UpdatedAt, now)
                        .SetProperty(setting => setting.UpdatedBy, actorId), token);
            return updated > 0;
        }, cancellationToken, actorId);
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetLock, null, true, actorId, cancellationToken);
        return changed;
    }

    public async Task<bool> UnlockAsync(
        Guid tenantId,
        string key,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetLock, null, false, actorId, cancellationToken);
        Explore.Domain.Ai.AiCredentialReference.RejectRetiredSettingMutation(key);
        EventResourceSettingMutationGuard.RejectGenericMutation(key);
        EventResourceProviderBindingDocument.RejectGenericMutation(key);
        VisitorAccessSettingMutationGuard.RejectGenericMutation(key);
        EmailDeliverySettingKeys.RejectGenericMutation(key);
        InstanceOperatorIdentitySettingKeys.RejectGenericMutation(key);
        if (PublicationPolicySettingKeys.All.Contains(key, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Guarded publication-policy settings require coordinated mutation.");
        }

        if (_humanBoundary is { OrdinarySource: { } ordinary } boundary)
        {
            bool ordinaryChanged = await boundary.RequireOriginalOrdinaryWriter(_dbContext, ordinary, actorId)
                .WriteTenantAsync(ordinary, tenantId, key, HumanSettingsMutationKind.SetLock,
                    null, false, cancellationToken);
            await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetLock, null, false, actorId, cancellationToken);
            return ordinaryChanged;
        }

        bool changed = await ExecuteEmailPolicyMutationAsync(tenantId, [key], async token =>
        {
            DateTime now = DateTime.UtcNow;
            int updated = await _dbContext.TenantSettingOverrides
                .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
                .Where(setting => setting.TenantId == tenantId
                    && setting.SettingKey == key
                    && setting.IsLocked)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(setting => setting.IsLocked, false)
                        .SetProperty(setting => setting.UpdatedAt, now)
                        .SetProperty(setting => setting.UpdatedBy, actorId), token);
            return updated > 0;
        }, cancellationToken, actorId);
        await RequireAsync(tenantId, key, HumanSettingsMutationKind.SetLock, null, false, actorId, cancellationToken);
        return changed;
    }

    public async Task<List<TenantSetting>> GetLockedForTenant(Guid tenantId)
    {
        return await _dbContext.TenantSettingOverrides
            .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.IsLocked)
            .ToListAsync();
    }

    public async Task UpsertManyForTenantAsync(
        Guid tenantId,
        IReadOnlyCollection<TenantSettingOverrideUpsert> overrides,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        overrides = overrides.ToArray();
        await RequireOverridesAsync(tenantId, overrides, actorId, cancellationToken);
        foreach (var setting in overrides)
            Explore.Domain.Ai.AiCredentialReference.RejectRetiredSettingMutation(setting.SettingKey);
        if (_dbContext.IsConfigurationInstanceImportOwner
            && ConfigurationImportRepositoryNativeOperations.For(_dbContext) is { } native)
        {
            await native.UpsertTenantSettingsAsync(tenantId, overrides, actorId, cancellationToken);
            return;
        }

        foreach (var setting in overrides)
        {
            EventResourceSettingMutationGuard.RejectGenericMutation(setting.SettingKey);
            EventResourceProviderBindingDocument.RejectGenericMutation(setting.SettingKey);
        }
        foreach (var setting in overrides)
        {
            VisitorAccessSettingMutationGuard.RejectGenericMutation(setting.SettingKey);
            EmailDeliverySettingKeys.RejectGenericMutation(setting.SettingKey);
            InstanceOperatorIdentitySettingKeys.RejectGenericMutation(setting.SettingKey);
        }
        if (overrides.Any(overrideValue => PublicationPolicySettingKeys.All.Contains(
                overrideValue.SettingKey,
                StringComparer.Ordinal)))
        {
            throw new InvalidOperationException("Guarded publication-policy settings require coordinated mutation.");
        }

        string[] keys = overrides.Select(overrideValue => overrideValue.SettingKey).Distinct().ToArray();
        await ExecuteEmailPolicyMutationAsync(tenantId, keys, async token =>
        {
            DetachTrackedSmtpSettings(tenantId, keys);
            DateTime now = DateTime.UtcNow;
            List<TenantSetting> existing = await _dbContext.TenantSettingOverrides
                .IgnoreTenantFilter(TenantFilterBypassReasons.TenantScopedRepositoryExactTenantPredicate)
                .Where(setting => setting.TenantId == tenantId && keys.Contains(setting.SettingKey))
                .ToListAsync(token);

            Dictionary<string, TenantSetting> existingByKey = existing.ToDictionary(setting => setting.SettingKey);
            foreach (TenantSettingOverrideUpsert overrideValue in overrides)
            {
                if (existingByKey.TryGetValue(overrideValue.SettingKey, out TenantSetting? setting))
                {
                    setting.Value = overrideValue.Value;
                    setting.IsLocked = overrideValue.IsLocked;
                    setting.UpdatedAt = now;
                    setting.UpdatedBy = actorId;
                    continue;
                }

                _dbContext.TenantSettingOverrides.Add(new TenantSetting
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenantId,
                    Tenant = null!,
                    SettingKey = overrideValue.SettingKey,
                    Value = overrideValue.Value,
                    IsLocked = overrideValue.IsLocked,
                    CreatedAt = now,
                    CreatedBy = actorId
                });
            }

            await _dbContext.SaveChangesAsync(token);
            return true;
        }, cancellationToken, actorId);
        await RequireOverridesAsync(tenantId, overrides, actorId, cancellationToken);
    }

    public async Task CreateManyForTenantAsync(
        Guid tenantId,
        IReadOnlyCollection<TenantSettingOverrideUpsert> overrides,
        Guid? actorId,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(overrides);
        overrides = overrides.ToArray();
        await RequireOverridesAsync(tenantId, overrides, actorId, cancellationToken);
        foreach (var setting in overrides)
            Explore.Domain.Ai.AiCredentialReference.RejectRetiredSettingMutation(setting.SettingKey);
        foreach (var setting in overrides)
        {
            VisitorAccessSettingMutationGuard.RejectGenericMutation(setting.SettingKey);
            EmailDeliverySettingKeys.RejectGenericMutation(setting.SettingKey);
            InstanceOperatorIdentitySettingKeys.RejectGenericMutation(setting.SettingKey);
        }
        foreach (var setting in overrides)
        {
            EventResourceSettingMutationGuard.RejectGenericMutation(setting.SettingKey);
            EventResourceProviderBindingDocument.RejectGenericMutation(setting.SettingKey);
        }

        if (occurredAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Setting creation timestamp must use UTC kind.", nameof(occurredAtUtc));
        }

        if (overrides.Any(overrideValue => PublicationPolicySettingKeys.All.Contains(
                overrideValue.SettingKey,
                StringComparer.Ordinal)))
        {
            throw new InvalidOperationException("Guarded publication-policy settings require coordinated mutation.");
        }

        if (overrides.Select(value => value.SettingKey).Distinct(StringComparer.Ordinal).Count()
            != overrides.Count)
        {
            throw new ArgumentException("Tenant setting keys must be unique.", nameof(overrides));
        }

        await ExecuteEmailPolicyMutationAsync(tenantId, overrides.Select(value => value.SettingKey), async token =>
        {
            foreach (TenantSettingOverrideUpsert overrideValue in overrides)
            {
                _dbContext.TenantSettingOverrides.Add(new TenantSetting
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenantId,
                    Tenant = null!,
                    SettingKey = overrideValue.SettingKey,
                    Value = overrideValue.Value,
                    IsLocked = overrideValue.IsLocked,
                    CreatedAt = occurredAtUtc,
                    CreatedBy = actorId
                });
            }

            await _dbContext.SaveChangesAsync(token);
            return true;
        }, cancellationToken, actorId);
        await RequireOverridesAsync(tenantId, overrides, actorId, cancellationToken);
    }

    private Task RequireAsync(Guid tenantId, string key, HumanSettingsMutationKind kind,
        string? value, bool? isLocked, Guid? actorId, CancellationToken token) =>
        (_humanBoundary ?? throw new InvalidOperationException("This settings observation cannot mutate data."))
            .RequireAsync(_dbContext, SettingScope.Tenant, tenantId, null, key, kind,
            value, isLocked, actorId, token);

    private async Task RequireOverridesAsync(Guid tenantId,
        IReadOnlyCollection<TenantSettingOverrideUpsert> overrides, Guid? actorId, CancellationToken token)
    {
        // These APIs replace both fields. A scalar value proof must never unlock a row.
        // The original producer must admit both effects; an import mode is not that proof.
        if (overrides.Count == 0)
            throw new UnauthorizedAccessException("An empty data mutation has no admitted settings effect.");
        foreach (var setting in overrides)
        {
            await RequireAsync(tenantId, setting.SettingKey, HumanSettingsMutationKind.SetValue,
                setting.Value, null, actorId, token);
            await RequireAsync(tenantId, setting.SettingKey, HumanSettingsMutationKind.SetLock,
                null, setting.IsLocked, actorId, token);
        }
    }

    private void DetachTrackedSmtpSettings(Guid tenantId, IEnumerable<string> keys)
    {
        var smtpKeys = keys
            .Where(key => RelationalSettingMutationLock.RequiresEmailDeliveryFence([key]))
            .Select(RelationalSettingMutationLock.NormalizeSettingKey)
            .ToHashSet(StringComparer.Ordinal);
        if (smtpKeys.Count == 0)
            return;

        var entries = _dbContext.ChangeTracker.Entries<TenantSetting>()
            .Where(entry => entry.Entity.TenantId == tenantId
                && smtpKeys.Contains(RelationalSettingMutationLock.NormalizeSettingKey(entry.Entity.SettingKey)))
            .ToArray();
        foreach (var entry in entries)
            entry.State = EntityState.Detached;
    }

    private Task<bool> ExecuteEmailPolicyMutationAsync(Guid tenantId, IEnumerable<string> keys,
        Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken, Guid? actorId = null)
    {
        string[] mutationKeys = keys.ToArray();
        bool disclosure = mutationKeys.Any(Services.EventDiscoveryDisclosureMutationScope.IsDisclosureSetting);
        string[] smtpKeys = mutationKeys
            .Where(key => RelationalSettingMutationLock.RequiresEmailDeliveryFence([key]))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return smtpKeys.Length == 0
            ? _dbContext.ExecuteDisclosureMutationAsync(async token =>
            {
                if (disclosure)
                    _dbContext.DisclosureMutations.Enlist([tenantId]);
                return await operation(token);
            }, cancellationToken)
            : _mutationLock.ExecuteManyAsync(smtpKeys, async token =>
            {
                if (disclosure)
                    _dbContext.DisclosureMutations.Enlist([tenantId]);
                var before = await EmailDeliveryPolicyReader.ReadAsync(_dbContext, tenantId, token);
                bool changed = await operation(token);
                if (changed)
                    await EmailDeliveryPolicyRevisionTracker.RecordTenantAsync(_dbContext, tenantId, before, actorId, token);
                return changed;
            }, cancellationToken);
    }
}
