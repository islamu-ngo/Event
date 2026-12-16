using System.Data;
using System.Collections.Immutable;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Settings;
using Explore.Application.Settings;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Services;

/// <summary>
/// Closed setup-only writer. Public settings repositories remain human-only. The immutable
/// capsule is consumed on the existing Serializable owner without a new login or transaction.
/// </summary>
public sealed partial class TrustedSetupSettingsWriter(
    ExploreDbContext context, ITrustedSetupSettingsAuthority authority,
    ISettingMutationLock mutationLock, IUnitOfWork unitOfWork,
    PostgresNativeQueueEnrollment? nativeEnrollment = null) : ITrustedSetupSettingsWriter
{
    private sealed class PendingSetting(SystemSetting row, TrustedSetupSettingEffect effect, EntityState state, Action requireOwner)
    {
        private readonly Guid id = row.Id;
        private (Guid Id, long Revision)? projection;
        private bool projected;
        internal SystemSetting Row => row;
        internal TrustedSetupSettingEffect Effect => effect;
        internal EntityState State => state;

        internal void RequireOwner()
        {
            requireOwner();
            RequireImage(row);
        }

        private void RequireImage(SystemSetting? actual)
        {
            if (actual is null || actual.Id != id || actual.SettingKey != effect.Key || actual.Value != effect.Value
                || actual.IsLocked != effect.IsLocked || actual.ValueType != effect.ValueType
                || actual.AllowedValues != effect.AllowedValues || actual.Description != effect.Description
                || actual.Category != effect.Category || actual.DisplayOrder != effect.DisplayOrder)
                throw new UnauthorizedAccessException("The authorized setup setting changed.");
        }

        internal void Observe(ManagedTenantProvisioningPolicySetting original)
        {
            if (projection.HasValue || original.SettingKey != effect.Key)
                throw new UnauthorizedAccessException("Setup must retain its original policy row.");
            projection = (original.Id, original.Revision);
        }

        internal void Record(ManagedTenantProvisioningPolicySetting original, SystemSetting? source, long? revision)
        {
            if (state == EntityState.Unchanged || projected || projection != (original.Id, original.Revision)
                || original.Revision != revision || original.SettingKey != effect.Key
                || source is null || source.SettingKey != effect.Key || source.IsLocked != effect.IsLocked
                || source.Value != effect.Value)
                throw new UnauthorizedAccessException("Setup must project exactly its original setting once.");
            projected = true;
        }

        internal async Task VerifyAsync(ExploreDbContext owner, CancellationToken token)
        {
            RequireImage(await owner.SystemSettings.AsNoTracking().SingleOrDefaultAsync(
                item => item.Id == id && item.SettingKey == effect.Key, token));
            if (!ManagedTenantProvisioningPolicyInventory.Keys.Contains(effect.Key, StringComparer.Ordinal)) return;
            if (projection is not { } expected || projected != (state != EntityState.Unchanged))
                throw new UnauthorizedAccessException("Setup lost its policy receipt.");
            var actual = await owner.Set<ManagedTenantProvisioningPolicySetting>().AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == expected.Id && item.SettingKey == effect.Key, token);
            var value = ManagedTenantProvisioningPolicyInventory.ValueKeys.Contains(effect.Key, StringComparer.Ordinal)
                ? effect.Value : null;
            long expectedRevision = projected ? checked(expected.Revision + 1) : expected.Revision;
            if (actual is null || actual.Revision != expectedRevision || !actual.IsPresent
                || actual.IsLocked != effect.IsLocked || actual.Value != value)
                throw new UnauthorizedAccessException("The setup projection changed before commit.");
        }
    }

    private Dictionary<string, PendingSetting>? pending;

    private PendingSetting Pending(string key) =>
        pending is { } batch && batch.TryGetValue(key, out var current)
            ? current : throw new UnauthorizedAccessException("Missing setup write.");

    internal void RequireProjectionOwner(ExploreDbContext original, string key)
    {
        if (!ReferenceEquals(context, original) || context.IsTenantFilterBypassed || context.IsConfigurationInstanceImportOwner)
            throw new UnauthorizedAccessException("Only the active setup setting can update its policy projection.");
        Pending(key).RequireOwner();
    }

    internal void ObserveProjection(ManagedTenantProvisioningPolicySetting original) =>
        Pending(original.SettingKey).Observe(original);

    internal void RecordProjection(ManagedTenantProvisioningPolicySetting original, SystemSetting? source, long? revision) =>
        Pending(original.SettingKey).Record(original, source, revision);

    internal void RequirePendingEffect(ExploreDbContext original)
    {
        if (pending is not { Count: > 0 } batch || original.ChangeTracker.Entries()
            .Any(entry => entry.State is not (EntityState.Unchanged or EntityState.Detached)
                && (entry.Entity is not SystemSetting row || entry.State == EntityState.Deleted
                    || !ReferenceEquals(Pending(row.SettingKey).Row, row))))
            throw new UnauthorizedAccessException("Setup cannot save unrelated pending effects.");
        foreach (var current in batch.Values)
        {
            if (original.Entry(current.Row).State != current.State)
                throw new UnauthorizedAccessException("Setup must save exactly the admitted setting changes.");
            RequireProjectionOwner(original, current.Effect.Key);
        }
    }

    internal static ImmutableArray<string> Keys { get; } =
    [
        GovernanceSettingKeys.Deployment.Mode,
        GovernanceSettingKeys.Branding.DisplayName,
        GovernanceSettingKeys.Branding.SupportEmail,
        GovernanceSettingKeys.Domains.PublicBaseUrl,
        GovernanceSettingKeys.Domains.AdminHost,
        GovernanceSettingKeys.Localization.DefaultLanguage,
        GovernanceSettingKeys.PublicExperience.Mode,
        GovernanceSettingKeys.PublicExperience.EventCatalogLabel,
        GovernanceSettingKeys.PublicExperience.HomeBlocks,
        GovernanceSettingKeys.PublicExperience.Ctas,
        GovernanceSettingKeys.Routing.DefaultPublicHomePage,
        InstanceOperatorIdentitySettingKeys.OperatorIdentity
    ];

    /// <summary>Observes presence only; setup source admission remains exclusive to ExecuteAsync.</summary>
    public async Task<bool> HasOperatorIdentityAsync(IUnitOfWork originalOwner, CancellationToken cancellationToken)
    {
        var requireOwner = CaptureOwner(originalOwner);
        requireOwner();
        await RequireStorageCurrentAsync(cancellationToken);
        requireOwner();
        bool exists = await context.SystemSettings.AsNoTracking().AnyAsync(
            setting => setting.SettingKey == InstanceOperatorIdentitySettingKeys.OperatorIdentity, cancellationToken);
        requireOwner();
        await RequireStorageCurrentAsync(cancellationToken);
        requireOwner();
        return exists;
    }

    private Action CaptureOwner(IUnitOfWork originalOwner)
    {
        if (!ReferenceEquals(originalOwner, unitOfWork) || unitOfWork is not EfCoreUnitOfWork original)
            throw new UnauthorizedAccessException("Setup must retain its original enrollment unit of work.");
        original.RequireTrustedSetupSettingsOwner(context);
        var contextId = context.ContextId;
        var tenant = context.TenantFilterTenantId;
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("Setup effects require the original transaction.");
        var connection = RelationalConnectionIdentity.Capture(context);
        var backend = connection.BackendProcessId;
        return () =>
        {
            original.RequireTrustedSetupSettingsOwner(context);
            context.ValidateTenantLease();
            if (context.ContextId != contextId || context.TenantFilterTenantId != tenant
                || !ReferenceEquals(context.Database.CurrentTransaction?.GetDbTransaction(), transaction)
                || !connection.Matches(context)
                || connection.State != ConnectionState.Open
                || connection.BackendProcessId != backend
                || !connection.Owns(transaction)
                || transaction.IsolationLevel != IsolationLevel.Serializable)
                throw new UnauthorizedAccessException("Setup effects cannot move between owners or transactions.");
        };
    }

    private async Task RequireStorageCurrentAsync(CancellationToken cancellationToken)
    {
        if (!context.Database.IsNpgsql()) return;
        var enrollment = nativeEnrollment
            ?? throw new UnauthorizedAccessException("Setup requires its actual PostgreSQL enrollment.");
        if (context.SetupOwner is { } selected)
        {
            await selected.RequireCurrentAsync(context, cancellationToken);
            await PostgresSetupLiveStoragePermissions.RequireConfiguredSetupCurrentAsync(context, enrollment, cancellationToken);
            return;
        }
        await PostgresSetupLiveStoragePermissions.RequireTrustedSettingsCurrentAsync(context, enrollment, cancellationToken);
    }

    public async Task<T> ExecuteAsync<T>(TrustedSetupSettingsApply<T> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        apply.ClaimOnce();
        context.SetupOwner?.RequireSource(apply.Source);
        var RequireOwner = CaptureOwner(apply.OriginalOwner);
        RequireOwner();
        await RequireStorageCurrentAsync(cancellationToken);
        RequireOwner();
        if (apply.Effects.IsDefaultOrEmpty
            || apply.Effects.Select(effect => effect.Key).Distinct(StringComparer.Ordinal).Count() != apply.Effects.Length
            || apply.Effects.Any(effect => !Keys.Contains(effect.Key, StringComparer.Ordinal)))
            throw new UnauthorizedAccessException("Setup only admits its fixed compiled effects.");
        var lease = await authority.CaptureAsync(apply.Source, cancellationToken);
        apply.RequireActive();
        if (context.ChangeTracker.HasChanges())
            throw new UnauthorizedAccessException("Setup cannot flush unrelated pending changes.");
        List<PendingSetting> receipts = [];
        // PostgreSQL revalidates the storage contracts on every statement. Acquire the
        // complete ordered set of locks before staging the exact admitted rows together.
        if (context.SetupOwner is not null)
        {
            await mutationLock.ExecuteManyAsync(apply.Effects.Select(effect => effect.Key),
                token => SaveEffectsAsync(apply.Effects, token), cancellationToken);
        }
        else
        {
            foreach (var effect in apply.Effects)
                await mutationLock.ExecuteAsync(effect.Key, token => SaveEffectsAsync([effect], token), cancellationToken);
        }

        async Task<bool> SaveEffectsAsync(IReadOnlyList<TrustedSetupSettingEffect> effects, CancellationToken token)
        {
            await RequireCompletionSource(token);
            var batch = new Dictionary<string, PendingSetting>(StringComparer.Ordinal);
            foreach (var effect in effects)
            {
                var existing = await context.SystemSettings
                    .SingleOrDefaultAsync(setting => setting.SettingKey == effect.Key, token);
                // The operator document is create-only in setup. An existing administrator
                // document must not be overwritten by a raced bootstrap plan.
                if (effect.Key == InstanceOperatorIdentitySettingKeys.OperatorIdentity && existing is not null)
                    throw new UnauthorizedAccessException("Setup cannot replace an existing operator identity.");
                if (existing is null)
                {
                    existing = new SystemSetting
                    {
                        Id = effect.Id,
                        SettingKey = effect.Key,
                        Value = effect.Value,
                        CreatedAt = effect.CreatedAt
                    };
                    context.SystemSettings.Add(existing);
                }
                existing.Value = effect.Value;
                existing.ValueType = effect.ValueType;
                existing.IsLocked = effect.IsLocked;
                existing.AllowedValues = effect.AllowedValues;
                existing.Description = effect.Description;
                existing.Category = effect.Category;
                existing.DisplayOrder = effect.DisplayOrder;
                existing.UpdatedAt = effect.UpdatedAt;
                if (context.TenantFilterTenantId is { } tenant)
                {
                    if (!(context.Database.IsSqlite() || context.Database.IsNpgsql() && context.SetupOwner is not null)
                        || tenant == Guid.Empty || apply.Source.EnrollmentTenantId != tenant
                        || apply.Source.Local is not null
                        || apply.Source.ConfiguredAccount is null || apply.Source.Account != apply.Source.ConfiguredAccount)
                        throw new UnauthorizedAccessException("Tenant setup requires its verified configured account.");
                    var state = context.Entry(existing).State;
                    var setting = new PendingSetting(existing, effect, state, () =>
                    {
                        RequireOwner();
                        apply.RequireActive();
                        lease.RequireCurrentTime();
                    });
                    batch.Add(effect.Key, setting);
                }
            }
            if (batch.Count == 0)
                await context.SaveChangesAsync(token);
            else
            {
                if (Interlocked.CompareExchange(ref pending, batch, null) is not null)
                    throw new UnauthorizedAccessException("Setup cannot overlap another setting write.");
                try
                {
                    foreach (var (key, setting) in batch)
                    {
                        // An identical setting still needs a receipt, without advancing its revision.
                        if (context.Entry(setting.Row).State == EntityState.Unchanged
                            && ManagedTenantProvisioningPolicyInventory.Keys.Contains(key, StringComparer.Ordinal))
                            await ManagedTenantProvisioningPolicyProjection.RequireOriginalSourceAsync(
                                context, key, setting.Row, token, this);
                    }
                    await context.SaveTrustedSetupSettingAsync(this, token);
                    receipts.AddRange(batch.Values);
                }
                finally { pending = null; }
            }
            RequireOwner();
            await RequireStorageCurrentAsync(token);
            RequireOwner();
            apply.RequireActive();
            return true;
        }
        async Task RequireCompletionSource(CancellationToken token)
        {
            RequireOwner();
            apply.RequireActive();
            await lease.RequireCurrentAsync(token);
            await RequireStorageCurrentAsync(token);
            RequireOwner();
            apply.RequireActive();
        }
        var completion = new CompletionEffects<T>(context, apply, RequireCompletionSource, nativeEnrollment);
        T result;
        try
        {
            await RequireCompletionSource(cancellationToken);
            result = await apply.CompleteAsync(completion, cancellationToken);
            await completion.RequireCompletedAsync(cancellationToken);
            await RequireStorageCurrentAsync(cancellationToken);
            RequireOwner();
        }
        finally
        {
            completion.Close();
        }
        apply.RequireActive();
        async Task RequireTerminal(CancellationToken token)
        {
            RequireOwner();
            await RequireStorageCurrentAsync(token);
            RequireOwner();
            await apply.RequireTerminalAsync(token);
            await lease.RequireCurrentAsync(token);
            await completion.RequireCompletedAsync(token);
            foreach (var receipt in receipts)
                await receipt.VerifyAsync(context, token);
            await RequireStorageCurrentAsync(token);
            RequireOwner();
        }
        await RequireTerminal(cancellationToken);
        lease.RequireCurrentTime();
        context.RegisterTrustedSetupSettingsAdmission(RequireTerminal, () =>
        {
            RequireOwner();
            lease.RequireCurrentTime();
        });
        return result;
    }

}
