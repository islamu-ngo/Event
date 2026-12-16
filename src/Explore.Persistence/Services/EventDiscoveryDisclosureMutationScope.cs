using Explore.Domain;
using Explore.Domain.Enums;
using System.Data;
using System.Data.Common;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.Settings;
using Explore.Domain.Federation;
using Explore.Domain.Interfaces;
using Explore.Domain.Modules;
using Explore.Persistence.Database;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Persistence.QueryFilters;
using Explore.Persistence.Repositories;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Services;

/// <summary>
/// Accumulates source dependencies for the current native transaction. Source saves
/// never take an epoch lock; the transaction owner flushes after its final source write.
/// </summary>
internal sealed class EventDiscoveryDisclosureMutationScope(ExploreDbContext context)
{
    private ExploreDbContext Context => context;
    internal const int MaximumAffectedTenants = 1024;
    private const string Reason = TenantFilterBypassReasons.DiscoveryDisclosureMutation;
    private static readonly string[] OwnershipFields =
        ["TenantId", "ActorId", "OrganizerActorId", "SubmittedByUserId", "AtprotoRecordId"];
    private readonly HashSet<Guid> _tenants = [];
    private readonly HashSet<Guid> _tenantParents = [];
    private readonly HashSet<Guid> _deletedTenants = [];
    private readonly Dictionary<Guid, (long? Expected, long Advancement)> _identityRevisions = [];
    private readonly HashSet<Guid> _actors = [];
    private readonly HashSet<Guid> _users = [];
    private readonly HashSet<Guid> _records = [];
    private readonly HashSet<Guid> _newActors = [];
    private readonly HashSet<Guid> _newRecords = [];
    private readonly Dictionary<Guid, AnchorCreation> _createdUsers = [];
    private readonly Dictionary<Guid, AnchorCreation> _createdPersonalActors = [];
    private readonly Dictionary<object, PropertyValues> _storedSources = new(ReferenceEqualityComparer.Instance);
    private Guid? _transactionId;
    private bool _terminal;
    private bool _flushed;
    private bool _finalizationFailed;
    private bool _tenantEnrollmentFenced;
    private ManagedSettingsDiscoveryDisclosure? _managedSettings;
    private PrivateHomeErasureObservation? _privateHomeErasure;
    private long _privacyObservationVersion;
    private (TenantUser Member, LocalCredentialOperationReceipt Receipt, PostgresNativeQueueEnrollment Enrollment)? _bootstrap;

    internal async Task SaveLocalBootstrapMembershipAsync(TenantUser member, LocalCredentialOperationReceipt receipt,
        PostgresNativeQueueEnrollment enrollment, CancellationToken cancellationToken)
    {
        EnsureTransaction();
        if (_bootstrap is not null || member.TenantId != Explore.Domain.Constants.PlatformDefaults.DefaultTenantId
            || member.UserId != receipt.LocalSubjectId || member.ActorId != receipt.PersonalActorId
            || context.Entry(member).State != EntityState.Added)
            throw new UnauthorizedAccessException("Local bootstrap requires the original default membership.");

        _bootstrap = (member, receipt, enrollment);
        try { await context.SaveChangesAsync(cancellationToken); }
        finally { _bootstrap = null; }
    }

    internal void RequireOriginalPrivacyErasureTransaction(Guid subjectId)
    {
        context.RequireBoundTenantLease();
        if (subjectId == Guid.Empty || context.TenantFilterTenantId is not null || context.IsTenantFilterBypassed
            || context.Database.CurrentTransaction is not { } transaction
            || transaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("privacy_erasure_disclosure_owner_invalid");
        HumanSecuritySourceGate.RequireCurrent(context);
        EventDiscoveryEnrollmentGate.RequireCurrent(context);
        if (transaction.TransactionId != _transactionId || !_users.Contains(subjectId)
            || _terminal || _finalizationFailed || _managedSettings is not null)
            throw new InvalidOperationException("privacy_erasure_disclosure_owner_invalid");
    }

    internal Task<PrivateHomeErasureObservation> CreatePrivateHomeErasureObservationAsync(
        Guid subjectId, IReadOnlyCollection<Guid> exactHomeIds, CancellationToken cancellationToken) =>
        PrivateHomeErasureObservation.CreateAsync(this, subjectId, exactHomeIds, cancellationToken);

    internal IDisposable BeginPrivateHomeErasureObservation(PrivateHomeErasureObservation observation)
    {
        observation.RequireCurrent();
        if (_privateHomeErasure is not null || !observation.TryUse(this))
            throw new InvalidOperationException("privacy_erasure_disclosure_observation_conflict");
        _privateHomeErasure = observation;
        return new PrivateHomeErasureLease(this, observation);
    }

    internal sealed class PrivateHomeErasureObservation
    {
        private readonly EventDiscoveryDisclosureMutationScope _scope;
        private readonly ExploreDbContext _context;
        private readonly DbContextId _contextId;
        private readonly IDbContextTransaction _transaction;
        private readonly RelationalConnectionIdentity _connection;
        private readonly long _version;
        private readonly Dictionary<Guid, (Guid Tenant, Guid Subject, int Kind)> _owners = [];
        private bool _sealed;
        private bool _used;
        private bool _invalid;

        private PrivateHomeErasureObservation(EventDiscoveryDisclosureMutationScope scope, Guid subjectId)
        {
            _scope = scope;
            _context = scope.Context;
            _contextId = _context.ContextId;
            _transaction = _context.Database.CurrentTransaction!;
            _connection = RelationalConnectionIdentity.Capture(_context);
            _version = scope._privacyObservationVersion;
            SubjectId = subjectId;
        }

        internal Guid SubjectId { get; }
        internal static async Task<PrivateHomeErasureObservation> CreateAsync(EventDiscoveryDisclosureMutationScope scope,
            Guid subjectId, IReadOnlyCollection<Guid> exactHomeIds, CancellationToken cancellationToken)
        {
            scope.RequireOriginalPrivacyErasureTransaction(subjectId);
            if (scope._privateHomeErasure is not null)
                throw new InvalidOperationException("privacy_erasure_disclosure_observation_conflict");
            Guid[] keys = exactHomeIds.Distinct().ToArray();
            if (keys.Length != exactHomeIds.Count || keys.Contains(Guid.Empty))
                throw new InvalidOperationException("privacy_erasure_disclosure_owner_invalid");
            var observation = new PrivateHomeErasureObservation(scope, subjectId);
            var owners = await scope.Context.Locations.AsNoTracking()
                .IgnoreTenantFilter(TenantFilterBypassReasons.UserPrivacyErasure)
                .Where(home => keys.Contains(home.Id) && home.OwnerUserId == subjectId
                    && home.LocationKindId == (int)LocationKindEnum.PrivateHome)
                .Select(home => new { home.Id, home.TenantId, home.OwnerUserId, home.LocationKindId })
                .ToArrayAsync(cancellationToken);
            observation.RequireCurrent();
            if (owners.Length != keys.Length || owners.Any(owner => owner.TenantId == Guid.Empty))
                throw new InvalidOperationException("discovery_disclosure_owner_unavailable");
            foreach (var owner in owners)
                observation._owners.Add(owner.Id, (owner.TenantId, owner.OwnerUserId!.Value, owner.LocationKindId));
            observation._sealed = true;
            return observation;
        }
        internal bool Contains(Guid id) => _owners.ContainsKey(id);
        internal bool Matches(Guid id, Guid tenant, Guid subject, int kind) =>
            _owners.TryGetValue(id, out var owner) && owner == (tenant, subject, kind);
        internal bool TryUse(EventDiscoveryDisclosureMutationScope scope)
        {
            if (!_sealed || _used || !ReferenceEquals(scope, _scope)) return false;
            _used = true;
            return true;
        }
        internal void Invalidate() => _invalid = true;
        internal void RequireCurrent()
        {
            _scope.RequireOriginalPrivacyErasureTransaction(SubjectId);
            if (_invalid || _version != _scope._privacyObservationVersion
                || _contextId != _context.ContextId || !ReferenceEquals(_transaction, _context.Database.CurrentTransaction)
                || !_connection.Matches(_context) || _connection.State != ConnectionState.Open
                || !_connection.Owns(_transaction.GetDbTransaction()))
                throw new InvalidOperationException("privacy_erasure_disclosure_observation_expired");
        }
    }

    private sealed class PrivateHomeErasureLease(EventDiscoveryDisclosureMutationScope scope,
        PrivateHomeErasureObservation observation) : IDisposable
    {
        public void Dispose()
        {
            if (ReferenceEquals(scope._privateHomeErasure, observation)) scope._privateHomeErasure = null;
            observation.Invalidate();
        }
    }

    private static readonly HashSet<Type> TenantSources =
    [
        typeof(Event), typeof(EventSession), typeof(EventDay), typeof(EventLocation),
        typeof(Location), typeof(LocationRoom), typeof(EventAgendaItem), typeof(EventSessionAgendaItem),
        typeof(EventSessionGroup), typeof(EventSessionGroupSession), typeof(EventSessionSpeaker),
        typeof(EventSessionLanguage), typeof(EventSeries), typeof(EventPublicAction),
        typeof(EventCategories), typeof(EventTags), typeof(Category), typeof(Tag),
        typeof(CustomPropertyDefinition), typeof(CustomPropertyValue),
        typeof(EventCustomPropertyDefinition), typeof(EventCustomPropertyValue), typeof(EventCustomPropertyProjection),
        typeof(EventSessionCustomPropertyDefinition), typeof(EventSessionCustomPropertyValue),
        typeof(EventSessionCustomPropertyProjection), typeof(EventParticipationConfiguration),
        typeof(EventTicketCatalogVersion), typeof(EventTicketType), typeof(TicketTypeEntitlement),
        typeof(EventCapacityPool), typeof(TenantUser), typeof(OrganizationTenant), typeof(GroupTenant),
        typeof(StorageObject),
        typeof(ParticipationRequirementAttachment), typeof(RegistrationRequirement), typeof(RegistrationFormVersion),
        typeof(TenantCapability), typeof(AtprotoRecordTenantPresentation), typeof(AtprotoOutboundRecordOwnership)
    ];

    internal static bool IsDisclosureSetting(string key) =>
        key.StartsWith("public_experience.", StringComparison.Ordinal)
        || key.StartsWith("location_privacy.", StringComparison.Ordinal)
        || key.StartsWith("address_governance.", StringComparison.Ordinal)
        || key.StartsWith("federation.", StringComparison.Ordinal)
        || key.StartsWith("auth.", StringComparison.Ordinal)
        || key == "deployment.mode"
        || key == "custom_properties.projection_discovery_enabled";

    internal static bool RequiresWholeAudience(EntityEntry entry) =>
        entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
        && (entry.Entity switch
        {
            SystemSetting setting => IsDisclosureSetting(setting.SettingKey),
            ModuleDefinition or EventStatus or EventSessionStatus or EventType or EventFormat or VisibilityType
                or AudienceAge or AudienceGender or ActorType or EventRegistrationPolicy
                or Madhab or Language or EventProvenanceType or ParticipationHandlingMode
                or AdvanceRegistrationObligation or IdentityAccessMode
                or EventPublicActionKind or EventPublicActionHealthState or EventSessionKind or RegistrationMode
                => entry.State != EntityState.Added,
            _ => false
        });

    internal static bool RequiresEnrollmentGate(EntityEntry entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            return false;
        // Rank-only writes still share source coordination, without enrolling an epoch change.
        return TenantSources.Contains(entry.Metadata.ClrType) || RequiresWholeAudience(entry)
            || (entry.Entity switch
            {
                Tenant or ManagedControlPlaneRegistration or InstanceBootstrapState
                    or TenantPlan or TenantPlanVersion or TenantPlanVersionSetting or TenantPlanVersionQuota
                    or Actor or ActorPii or AtprotoIdentity or AtprotoRecord or AtprotoEventProjection or OrganizationPii
                    or LocationPii or EventIslamicAspect or EventTechAspect or EventSessionIslamicAspect
                    or EventCustomPropertyOption or EventSessionCustomPropertyOption or CustomPropertyOption => true,
                Organization or Group => entry.State != EntityState.Added,
                User => entry.State == EntityState.Deleted
                    || entry.State == EntityState.Modified && entry.Property(nameof(User.IsDeleted)).IsModified,
                EventDiscoveryIdentity => entry.State == EntityState.Deleted
                    || entry.State == EntityState.Modified && entry.Property(nameof(EventDiscoveryIdentity.IsDeleted)).IsModified,
                TenantSetting setting => IsDisclosureSetting(setting.SettingKey),
                _ => false
            });
    }

    internal void Enlist(IEnumerable<Guid> tenantIds)
    {
        EnsureTransaction();
        RequireGenericAccumulation();
        if (_terminal)
            throw new InvalidOperationException("Source writes cannot follow the terminal discovery fence.");
        foreach (Guid tenantId in tenantIds)
        {
            if (tenantId == Guid.Empty)
                throw new InvalidOperationException("Disclosure mutations require an exact tenant.");
            if (_deletedTenants.Contains(tenantId))
                throw new InvalidOperationException("Discovery writes cannot follow physical tenant deletion.");
            _tenants.Add(tenantId);
            if (_tenants.Union(_identityRevisions.Keys).Union(context.DiscoveryEnrollmentCreationIds).Count() > MaximumAffectedTenants)
                throw new InvalidOperationException("discovery_disclosure_fanout_exceeded");
        }
    }

    internal void EnlistIdentityRevision(Guid tenantId, long? expected = null, bool advance = false)
    {
        Enlist([]);
        if (tenantId == Guid.Empty)
            throw new InvalidOperationException("Discovery identity requires an exact tenant.");
        if (_deletedTenants.Contains(tenantId))
            throw new InvalidOperationException("Discovery writes cannot follow physical tenant deletion.");
        _identityRevisions.TryGetValue(tenantId, out var pending);
        if (expected is { } revision && pending.Expected is { } previous
            && revision != checked(previous + pending.Advancement))
            throw new InvalidOperationException("discovery_revision_conflict");
        _identityRevisions[tenantId] = (
            pending.Expected ?? expected,
            checked(pending.Advancement + (advance ? 1 : 0)));
        if (_tenants.Union(_identityRevisions.Keys).Union(context.DiscoveryEnrollmentCreationIds).Count() > MaximumAffectedTenants)
            throw new InvalidOperationException("discovery_disclosure_fanout_exceeded");
    }

    internal async Task EnlistQueryAsync(IQueryable<Guid> tenantIds, CancellationToken cancellationToken)
    {
        Enlist([]);
        Guid[] ids = await tenantIds.Distinct().Take(MaximumAffectedTenants + 1).ToArrayAsync(cancellationToken);
        Enlist(ids);
    }

    internal void RecordTenantDeletion(Guid tenantId)
    {
        EnsureTransaction();
        RequireGenericAccumulation();
        // The repository records only a successful physical delete, within the
        // owning transaction. Its late flush must never recreate this Tenant FK.
        _deletedTenants.Add(tenantId);
        _tenants.Remove(tenantId);
        _identityRevisions.Remove(tenantId);
        context.ForgetDiscoveryEnrollmentCreation(tenantId);
    }

    internal async Task EnlistAllTenantsAsync(CancellationToken cancellationToken)
    {
        await FenceTenantEnrollmentAsync(cancellationToken);
        EventDiscoverySourceProviderOperations.RequireCurrentGlobalRead(context);
        if ((RelationalProviderClassifier.Classify(context.Database) == RelationalProvider.PostgreSql))
            Enlist(await PostgresDiscoveryDisclosureContract.DependenciesAsync(context, "all", [], cancellationToken));
        else
            await EnlistQueryAsync(
                context.Tenants.IgnoreAllFilters(Reason).Select(tenant => tenant.Id), cancellationToken);
        Enlist(context.ChangeTracker.Entries<Tenant>().Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity.Id));
    }

    private Task FenceTenantEnrollmentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Enlist([]);
        // Membership/root producers bring the original pre-BEGIN custody. Never
        // retrofit a late privileged parent write or a replacement observation.
        EventDiscoveryEnrollmentGate.RequireCurrent(context);
        _tenantEnrollmentFenced = true;
        return Task.CompletedTask;
    }

    internal async Task EnlistActorsAsync(IReadOnlyCollection<Guid> actorIds, CancellationToken cancellationToken)
    {
        EnsureTransaction();
        Guid[] ids = actorIds.Distinct().OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
            return;
        RequireGenericAccumulation();
        if (_terminal)
            throw new InvalidOperationException("Source writes cannot follow the terminal discovery fence.");
        ids = ids.Where(id => !_actors.Contains(id) && !_newActors.Contains(id)).ToArray();
        if (ids.Length == 0)
            return;
        foreach (Guid id in ids)
            await RelationalEntityRowFence.AcquireGlobalAsync<Actor>(context, id, cancellationToken);
        EventDiscoverySourceProviderOperations.RequireCurrentGlobalRead(context);
        if ((RelationalProviderClassifier.Classify(context.Database) == RelationalProvider.PostgreSql))
            Enlist(await PostgresDiscoveryDisclosureContract.DependenciesAsync(context, "actor", ids, cancellationToken));
        else
            await EnlistQueryAsync(
                context.Events.IgnoreAllFilters(Reason)
                    .Where(value => ids.Contains(value.ActorId)
                        || value.OrganizerActorId != null && ids.Contains(value.OrganizerActorId.Value))
                    .Select(value => value.TenantId)
                    .Union(context.EventSessionSpeakers.IgnoreAllFilters(Reason)
                        .Where(value => ids.Contains(value.ActorId)).Select(value => value.TenantId))
                    .Union(context.EventSeries.IgnoreAllFilters(Reason)
                        .Where(value => ids.Contains(value.ActorId)).Select(value => value.TenantId)),
                cancellationToken);
        _actors.UnionWith(ids);
    }

    internal async Task EnlistUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        EnsureTransaction();
        RequireGenericAccumulation();
        if (_terminal)
            throw new InvalidOperationException("Source writes cannot follow the terminal discovery fence.");
        if (_users.Contains(userId))
            return;
        await RelationalEntityRowFence.AcquireGlobalAsync<User>(context, userId, cancellationToken);
        Guid[] actors = await context.Actors.IgnoreAllFilters(Reason)
            .Where(actor => actor.UserId == userId).Select(actor => actor.Id).ToArrayAsync(cancellationToken);
        await EnlistActorsAsync(actors, cancellationToken);
        EventDiscoverySourceProviderOperations.RequireCurrentGlobalRead(context);
        if ((RelationalProviderClassifier.Classify(context.Database) == RelationalProvider.PostgreSql))
            Enlist(await PostgresDiscoveryDisclosureContract.DependenciesAsync(context, "user", [userId], cancellationToken));
        else
            await EnlistQueryAsync(
                context.TenantUsers.IgnoreAllFilters(Reason).Where(value => value.UserId == userId)
                    .Select(value => value.TenantId)
                    .Union(context.Events.IgnoreAllFilters(Reason).Where(value => value.SubmittedByUserId == userId)
                        .Select(value => value.TenantId))
                    .Union(context.StorageObjects.IgnoreAllFilters(Reason)
                        .Where(value => value.Actor != null && value.Actor.UserId == userId)
                        .Select(value => value.TenantId)), cancellationToken);
        _users.Add(userId);
    }

    internal async Task EnlistRecordsAsync(IReadOnlyCollection<Guid> recordIds, CancellationToken cancellationToken)
    {
        EnsureTransaction();
        Guid[] ids = recordIds.Distinct().OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
            return;
        RequireGenericAccumulation();
        if (_terminal)
            throw new InvalidOperationException("Source writes cannot follow the terminal discovery fence.");
        ids = ids.Where(id => !_records.Contains(id) && !_newRecords.Contains(id)).ToArray();
        if (ids.Length == 0)
            return;
        foreach (Guid id in ids)
            await RelationalEntityRowFence.AcquireGlobalAsync<AtprotoRecord>(context, id, cancellationToken);
        EventDiscoverySourceProviderOperations.RequireCurrentGlobalRead(context);
        if ((RelationalProviderClassifier.Classify(context.Database) == RelationalProvider.PostgreSql))
            Enlist(await PostgresDiscoveryDisclosureContract.DependenciesAsync(context, "record", ids, cancellationToken));
        else
            await EnlistQueryAsync(
                context.Events.IgnoreAllFilters(Reason)
                    .Where(value => value.AtprotoRecordId != null && ids.Contains(value.AtprotoRecordId.Value))
                    .Select(value => value.TenantId)
                    .Union(context.AtprotoRecordTenantPresentations.IgnoreAllFilters(Reason)
                        .Where(value => ids.Contains(value.AtprotoRecordId)).Select(value => value.TenantId))
                    .Union(context.AtprotoOutboundRecordOwnerships.IgnoreAllFilters(Reason)
                        .Where(value => ids.Contains(value.AtprotoRecordId)).Select(value => value.TenantId)),
                cancellationToken);
        _records.UnionWith(ids);
    }

    internal async Task CaptureAsync(CancellationToken cancellationToken)
    {
        EnsureTransaction();
        _storedSources.Clear();
        EntityEntry[] pending = context.ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray();
        // A concrete original source may persist only its own already-compiled
        // row references. Its private completion ledger supplies disclosure after
        // independently proving persisted images; speculative Capture is not a receipt.
        if (_managedSettings is not null)
            pending = pending.Where(entry => !_managedSettings.OwnsPending(entry.Entity)).ToArray();
        pending = context.OriginalManagedWorkerCreationPending(pending);
        if (pending.Any(entry => entry.Entity is ITenantEntity owned && _deletedTenants.Contains(owned.TenantId)
                || entry.Entity is Tenant tenant && _deletedTenants.Contains(tenant.Id)))
            throw new InvalidOperationException("Discovery writes cannot follow physical tenant deletion.");
        if (_terminal && pending.Any(entry =>
                entry.Entity is not EventDiscoverySnapshot and not EventDiscoverySnapshotItem))
            throw new InvalidOperationException("Source, audit and outbox writes cannot follow the terminal discovery fence.");
        if (_terminal)
            return;
        foreach (EntityEntry entry in pending)
        {
            if (entry.State == EntityState.Modified && entry.Entity is Event or EventSeries)
            {
                if (_terminal)
                    throw new InvalidOperationException("Source writes cannot follow the terminal discovery fence.");
                PropertyEntry[] writes = entry.Properties.Where(property => property.IsModified).ToArray();
                if (writes.Any(property => !CounterOrAudit(property))
                    && writes.All(property => CounterOrAudit(property)
                        || Same(property, property.CurrentValue, property.OriginalValue)))
                {
                    PropertyValues? stored = await ReadClassificationPlanAsync(entry, cancellationToken);
                    if (stored is not null)
                        _storedSources[entry.Entity] = stored;
                }
            }
        }
        EntityEntry[] entries = pending;
        Guid[] newUsers = entries.Where(entry => entry.State == EntityState.Added && entry.Entity is User)
            .Select(entry => ((User)entry.Entity).Id).ToArray();
        Guid[] newActors = entries.Where(entry => entry.State == EntityState.Added && entry.Entity is Actor)
            .Select(entry => ((Actor)entry.Entity).Id).ToArray();
        Guid[] newTenants = entries.Where(entry => entry.State == EntityState.Added && entry.Entity is Tenant)
            .Select(entry => ((Tenant)entry.Entity).Id).ToArray();
        _newActors.UnionWith(newActors);
        _newRecords.UnionWith(entries.Where(entry => entry.State == EntityState.Added && entry.Entity is AtprotoRecord)
            .Select(entry => ((AtprotoRecord)entry.Entity).Id));
        if (entries.Any(entry => entry.Entity is Tenant && entry.State == EntityState.Added))
            await FenceTenantEnrollmentAsync(cancellationToken);
        // Global anchors precede dependent source writes. Capture both original and
        // current relationship keys before deletes/EF AcceptAllChanges erase them.
        Guid[] users = entries.Where(entry => entry.Entity is User
                && (entry.State == EntityState.Deleted
                    || entry.State == EntityState.Modified && entry.Property(nameof(User.IsDeleted)).IsModified))
            .SelectMany(entry => Keys(entry, nameof(User.Id)))
            .Distinct().OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        Guid[] actors = entries.Where(entry => entry.Entity is Actor or ActorPii or AtprotoIdentity)
            .SelectMany(entry => Keys(entry, entry.Entity is Actor ? nameof(Actor.Id) : nameof(ActorPii.ActorId)))
            .Distinct().ToArray();
        Guid[] records = entries.Where(entry => entry.Entity is AtprotoRecord or AtprotoEventProjection)
            .SelectMany(entry => Keys(entry, entry.Entity is AtprotoRecord
                ? nameof(AtprotoRecord.Id) : nameof(AtprotoEventProjection.AtprotoRecordId)))
            .Distinct().ToArray();

        EntityEntry[] owners = entries.Where(entry => TenantSources.Contains(entry.Metadata.ClrType)
            || entry.Entity is Actor or AtprotoIdentity).ToArray();
        EntityEntry[] classifications = entries.Where(entry => _storedSources.ContainsKey(entry.Entity)).ToArray();
        Guid[] enrollmentUsers = ChangedKeys(owners.Where(entry => entry.Entity is Actor or TenantUser), "UserId")
            .Concat(ChangedKeys(owners.Where(entry => entry.Entity is Event), nameof(Event.SubmittedByUserId)))
            .Concat(classifications.Where(entry => entry.Entity is Event)
                .SelectMany(entry => Keys(entry, nameof(Event.SubmittedByUserId))))
            .Concat(users).Distinct().ToArray();
        // New anchors have no committed audience; their original INSERT and FK constraints own creation.
        await FenceKeysAsync<User>(enrollmentUsers.Except(newUsers).Except(RequireCreated(_createdUsers)), cancellationToken);

        Guid[] organizations = ChangedKeys(owners, "OrganizationId")
            .Concat(entries.Where(entry => entry.Entity is Organization or OrganizationPii)
                .SelectMany(entry => Keys(entry, entry.Entity is Organization ? "Id" : "OrganizationId")))
            .Distinct().ToArray();
        Guid[] groups = ChangedKeys(owners, "GroupId")
            .Concat(entries.Where(entry => entry.Entity is Group).SelectMany(entry => Keys(entry, "Id")))
            .Distinct().ToArray();
        await FenceKeysAsync<Organization>(organizations, cancellationToken);
        await FenceKeysAsync<Group>(groups, cancellationToken);
        Guid[] relatedActors = users.Length + organizations.Length + groups.Length == 0 ? []
            : await context.Actors.IgnoreAllFilters(Reason)
                .Where(actor => actor.UserId != null && users.Contains(actor.UserId.Value)
                    || actor.OrganizationId != null && organizations.Contains(actor.OrganizationId.Value)
                    || actor.GroupId != null && groups.Contains(actor.GroupId.Value))
                .Select(actor => actor.Id).ToArrayAsync(cancellationToken);
        await FenceKeysAsync<Actor>(actors.Concat(relatedActors)
            .Concat(ChangedKeys(owners, "ActorId"))
            .Concat(ChangedKeys(owners, nameof(Event.OrganizerActorId)))
            .Concat(classifications.SelectMany(entry => Keys(entry, nameof(Event.ActorId))))
            .Concat(classifications.Where(entry => entry.Entity is Event)
                .SelectMany(entry => Keys(entry, nameof(Event.OrganizerActorId))))
            .Except(newActors).Except(RequireCreated(_createdPersonalActors)), cancellationToken);
        await FenceKeysAsync<AtprotoRecord>(records.Concat(ChangedKeys(owners, "AtprotoRecordId"))
            .Concat(classifications.Where(entry => entry.Entity is Event)
                .SelectMany(entry => Keys(entry, nameof(Event.AtprotoRecordId)))), cancellationToken);

        foreach (EntityEntry entry in entries)
        {
            if (RequiresWholeAudience(entry))
            {
                await EnlistAllTenantsAsync(cancellationToken);
                continue;
            }
            switch (entry.Entity)
            {
                case Tenant tenant when entry.State != EntityState.Added:
                    Enlist([tenant.Id]);
                    break;
                case EventDiscoveryIdentity identity when entry.State == EntityState.Deleted
                    || entry.State == EntityState.Modified && entry.Property(nameof(EventDiscoveryIdentity.IsDeleted)).IsModified:
                    Enlist([identity.TenantId]);
                    break;
                case TenantSetting setting when IsDisclosureSetting(setting.SettingKey):
                    Enlist(Keys(entry, nameof(TenantSetting.TenantId)));
                    break;
            }
        }

        // An enrollment must touch its source anchor, not only take an FK shared
        // lock. Otherwise a PostgreSQL snapshot could omit a dependency inserted
        // after the snapshot but committed before the source mutator's fence.
        foreach (Guid user in users)
            await EnlistUserAsync(user, cancellationToken);
        await EnlistActorsAsync(actors.Concat(relatedActors).Distinct().ToArray(), cancellationToken);
        await EnlistRecordsAsync(records, cancellationToken);

        var ownerChecks = new List<Func<Task>>();
        foreach (EntityEntry entry in entries)
        {
            Guid[] keys;
            switch (entry.Entity)
            {
                case Organization or OrganizationPii when entry.State != EntityState.Added:
                    keys = Keys(entry, entry.Entity is Organization ? nameof(Organization.Id) : nameof(OrganizationPii.OrganizationId));
                    await EnlistActorsAsync(await context.Actors.IgnoreAllFilters(Reason)
                        .Where(value => value.OrganizationId != null && keys.Contains(value.OrganizationId.Value))
                        .Select(value => value.Id).ToArrayAsync(cancellationToken), cancellationToken);
                    break;
                case Group when entry.State != EntityState.Added:
                    keys = Keys(entry, nameof(Group.Id));
                    await EnlistActorsAsync(await context.Actors.IgnoreAllFilters(Reason)
                        .Where(value => value.GroupId != null && keys.Contains(value.GroupId.Value))
                        .Select(value => value.Id).ToArrayAsync(cancellationToken), cancellationToken);
                    break;
                case LocationPii:
                    keys = Keys(entry, nameof(LocationPii.LocationId));
                    if (_privateHomeErasure is { } observation)
                    {
                        if (entry.State != EntityState.Deleted)
                            throw new InvalidOperationException("privacy_erasure_disclosure_owner_invalid");
                        await EnlistPrivateHomeErasureOwnersAsync(keys, observation, ownerChecks, cancellationToken);
                    }
                    else
                        await EnlistOwnersAsync<Location>(keys, ownerChecks, cancellationToken);
                    break;
                case EventIslamicAspect or EventTechAspect:
                    keys = Keys(entry, "Id");
                    await EnlistOwnersAsync<Event>(keys, ownerChecks, cancellationToken);
                    break;
                case EventSessionIslamicAspect:
                    keys = Keys(entry, nameof(EventSessionIslamicAspect.EventSessionId));
                    await EnlistOwnersAsync<EventSession>(keys, ownerChecks, cancellationToken);
                    break;
                case EventCustomPropertyOption:
                    keys = Keys(entry, nameof(EventCustomPropertyOption.EventCustomPropertyDefinitionId));
                    await EnlistOwnersAsync<EventCustomPropertyDefinition>(keys, ownerChecks, cancellationToken);
                    break;
                case EventSessionCustomPropertyOption:
                    keys = Keys(entry, nameof(EventSessionCustomPropertyOption.EventSessionCustomPropertyDefinitionId));
                    await EnlistOwnersAsync<EventSessionCustomPropertyDefinition>(keys, ownerChecks, cancellationToken);
                    break;
                case CustomPropertyOption:
                    keys = Keys(entry, nameof(CustomPropertyOption.CustomPropertyDefinitionId));
                    await EnlistOwnersAsync<CustomPropertyDefinition>(keys, ownerChecks, cancellationToken);
                    break;
            }
        }

        // Discover indirect owners and fanout before sorting the complete parent
        // set. User/Actor/record anchors precede Tenant, and Tenant precedes both
        // source-row classification and implicit source INSERT foreign-key locks.
        // Independent inserters must not both take shared Tenant FK locks and
        // then try to convert them to write locks at terminal finalization.
        // New parents have no committed audience to fence. Their INSERT and foreign
        // keys establish ownership; completed creation receipts still govern finalization.
        await FenceTenantParentsAsync(_tenants
            .Concat(entries.Where(entry => entry.Entity is ITenantEntity
                    && TenantSources.Contains(entry.Metadata.ClrType))
                .SelectMany(entry => Keys(entry, nameof(ITenantEntity.TenantId))))
            .Except(newTenants), cancellationToken);

        foreach (var checkOwner in ownerChecks)
            await checkOwner();
        foreach (EntityEntry entry in entries)
        {
            if (entry.Entity is not ITenantEntity || !TenantSources.Contains(entry.Metadata.ClrType))
                continue;
            // Parent fencing is independent from epoch enrollment: a rank-only
            // classification still must not advance disclosure.
            if (entry.State == EntityState.Modified && entry.Entity is Event or EventSeries
                && await IsRankOnlyAsync(entry, cancellationToken))
                continue;
            Enlist(Keys(entry, nameof(ITenantEntity.TenantId)));
        }
    }

    private async Task FenceTenantParentsAsync(IEnumerable<Guid> tenantIds, CancellationToken cancellationToken)
    {
        foreach (Guid tenantId in tenantIds.Distinct()
                     .OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray())
        {
            if (_tenantParents.Contains(tenantId))
                continue;
            if (context.AdvancesExistingTenantRevision)
            {
                // This writer can only advance an existing revision. It never creates a
                // revision row or acquires a second tenant's foreign-key lock at flush.
                if (context.TenantFilterTenantId != tenantId || context.IsTenantFilterBypassed)
                    throw new UnauthorizedAccessException("scoped_disclosure_tenant_mismatch");
                HumanSecuritySourceGate.RequireCurrent(context);
                EventDiscoveryEnrollmentGate.RequireCurrent(context);
                _tenantParents.Add(tenantId);
                continue;
            }
            if ((RelationalProviderClassifier.Classify(context.Database) == RelationalProvider.PostgreSql)
                && !context.IsTenantRetirementOwner && (context.IsFirstExternalAccount || context.TenantFilterTenantId != tenantId))
            {
                if (context.IsConfigurationInstanceImportOwner)
                    await PostgresConfigurationImportTenantIdentityContract.FenceTenantsAsync(
                        context, [tenantId], cancellationToken);
                else
                    await PostgresDiscoveryDisclosureContract.FenceTenantsAsync(context, [tenantId], cancellationToken);
            }
            else
            {
                await RelationalEntityRowFence.AcquireGlobalAsync<Tenant>(context, tenantId, cancellationToken);
            }
            _tenantParents.Add(tenantId);
        }
    }

    private async Task EnlistPrivateHomeErasureOwnersAsync(Guid[] keys, PrivateHomeErasureObservation observation,
        List<Func<Task>> ownerChecks, CancellationToken cancellationToken)
    {
        observation.RequireCurrent();
        if (keys.Length == 0 || keys.Any(key => !observation.Contains(key)))
            throw new InvalidOperationException("discovery_disclosure_owner_unavailable");
        var owners = await EventDiscoverySourceProviderOperations.ReadNonRetainingPlanAsync(
            context, ReadOwnersAsync, cancellationToken);
        observation.RequireCurrent();
        Enlist(owners.Values);
        ownerChecks.Add(async () => { _ = await ReadOwnersAsync(context); });

        async Task<Dictionary<Guid, Guid>> ReadOwnersAsync(ExploreDbContext reader)
        {
            observation.RequireCurrent();
            var rows = await reader.Locations.AsNoTracking()
                .IgnoreTenantFilter(TenantFilterBypassReasons.UserPrivacyErasure)
                .Where(home => keys.Contains(home.Id) && home.OwnerUserId == observation.SubjectId
                    && home.LocationKindId == (int)LocationKindEnum.PrivateHome)
                .Select(home => new { home.Id, home.TenantId, home.OwnerUserId, home.LocationKindId })
                .ToArrayAsync(cancellationToken);
            observation.RequireCurrent();
            if (rows.Length != keys.Length || rows.Any(home =>
                !observation.Matches(home.Id, home.TenantId, home.OwnerUserId!.Value, home.LocationKindId)))
                throw new InvalidOperationException("discovery_disclosure_owner_unavailable");
            return rows.ToDictionary(home => home.Id, home => home.TenantId);
        }
    }

    private async Task EnlistOwnersAsync<TEntity>(
        Guid[] keys, List<Func<Task>> ownerChecks, CancellationToken cancellationToken)
        where TEntity : class, ITenantEntity
    {
        Enlist([]);
        var owners = await EventDiscoverySourceProviderOperations.ReadNonRetainingPlanAsync(
            context, ReadOwnersAsync, cancellationToken);
        if (keys.Length == 0 || keys.Any(key => !owners.ContainsKey(key)))
            throw new InvalidOperationException("discovery_disclosure_owner_unavailable");
        Enlist(owners.Values);
        ownerChecks.Add(async () =>
        {
            var held = await ReadOwnersAsync(context);
            if (keys.Any(key => !held.TryGetValue(key, out Guid tenantId) || tenantId != owners[key]))
                throw new DbUpdateConcurrencyException("Discovery source ownership changed before its tenant fence.");
        });

        async Task<Dictionary<Guid, Guid>> ReadOwnersAsync(ExploreDbContext reader)
        {
            var result = await reader.Set<TEntity>().AsNoTracking()
                .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(value => keys.Contains(EF.Property<Guid>(value, "Id")))
                .Select(value => new { Id = EF.Property<Guid>(value, "Id"), value.TenantId })
                .ToDictionaryAsync(value => value.Id, value => value.TenantId, cancellationToken);
            // New children can share a save with their new parent. Existing parents
            // must be visible to the current tenant/RLS authority, not inferred absent.
            foreach (var added in context.ChangeTracker.Entries<TEntity>()
                         .Where(value => value.State == EntityState.Added))
            {
                Guid id = (Guid)added.Property("Id").CurrentValue!;
                if (keys.Contains(id))
                    result[id] = added.Entity.TenantId;
            }
            return result;
        }
    }

    internal async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (!context.Database.IsRelational() || context.Database.CurrentTransaction is null)
            return;
        EnsureTransaction();
        if (_finalizationFailed)
            throw new InvalidOperationException("A failed disclosure finalization requires transaction rollback.");
        try
        {
            if (_flushed)
                return;
            Guid[] created = context.RequireDiscoveryEnrollmentCreations();
            if (_managedSettings is not null && created.Length != 0)
                throw new InvalidOperationException("Original managed Settings cannot mix discovery mutation owners.");
            foreach (Guid tenantId in created)
            {
                if (_identityRevisions.TryGetValue(tenantId, out var identity)
                    && identity.Expected is { } expected && expected != 0)
                    throw new InvalidOperationException("discovery_revision_conflict");
                // The first successful Tenant save already emitted disclosure 1.
                // Later initial source effects join it; genuine identity effects
                // remain in their original finalizer and are never discarded.
                _tenants.Remove(tenantId);
            }
            if (_managedSettings is not null)
            {
                await _managedSettings.FlushAsync(cancellationToken);
                _flushed = true;
                _terminal = true;
                return;
            }
            // Reservation bootstrap uses native SQL and has no Tenant FK. Even a
            // late bootstrap without a tracked snapshot must not resurrect it.
            foreach (Guid tenantId in _deletedTenants)
                if (await EventDiscoveryDisclosureRepository.InTenantAsync(context, tenantId,
                        () => context.Set<EventDiscoverySnapshotReservation>().IgnoreAllFilters(Reason)
                            .AnyAsync(row => row.TenantId == tenantId, cancellationToken), cancellationToken))
                    throw new InvalidOperationException("Discovery writes cannot follow physical tenant deletion.");
            if (_tenants.Count == 0 && _identityRevisions.Count == 0 && _deletedTenants.Count == 0)
            {
                if (created.Length != 0)
                {
                    _flushed = true;
                    _terminal = true;
                }
                return;
            }
            if ((RelationalProviderClassifier.Classify(context.Database) == RelationalProvider.PostgreSql) && context.IsConfigurationInstanceImportOwner)
            {
                Guid[] ordered = _tenants.Union(_identityRevisions.Keys)
                    .OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
                await PostgresConfigurationImportTenantIdentityContract.FinalizeAsync(
                    context, ordered, _tenants, _identityRevisions, cancellationToken);
            }
            else
                await new EventDiscoveryDisclosureRepository(context)
                    .FinalizeAsync(_tenants.ToArray(), _identityRevisions, cancellationToken);
            _flushed = true;
            _terminal = true;
        }
        catch
        {
            _finalizationFailed = true;
            throw;
        }
    }

    internal void Seal()
    {
        EnsureTransaction();
        _terminal = true;
    }

    internal AnchorCreation[] PrepareAnchorCreations()
    {
        EnsureTransaction();
        var connection = RelationalConnectionIdentity.Capture(context);
        var transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        var creations = context.ChangeTracker.Entries<User>().Where(entry => entry.State == EntityState.Added)
            .Select(entry => new AnchorCreation(entry.Entity, entry.Entity.Id, connection, transaction));
        if (!context.IsFirstExternalAccount) return creations.ToArray();
        // The personal actor of a new external account is inserted before its membership
        // or DID. Its own uncommitted INSERT holds the row until this transaction ends.
        return creations.Concat(context.ChangeTracker.Entries<Actor>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.ActorTypeId == (int)ActorTypeEnum.User
                && entry.Entity.UserId is { } userId
                && _createdUsers.ContainsKey(userId))
            .Select(entry => new AnchorCreation(entry.Entity, entry.Entity.Id, connection, transaction))).ToArray();
    }

    internal void CompleteAnchorCreations(AnchorCreation[] pending)
    {
        foreach (var creation in pending)
        {
            RequireCreation(creation);
            var receipts = creation.Entity is User ? _createdUsers : _createdPersonalActors;
            receipts[creation.Id] = creation;
        }
    }

    internal void InvalidateAnchorCreations()
    {
        _createdUsers.Clear();
        _createdPersonalActors.Clear();
    }

    private Guid[] RequireCreated(Dictionary<Guid, AnchorCreation> receipts)
    {
        foreach (var creation in receipts.Values)
            RequireCreation(creation);
        return receipts.Keys.ToArray();
    }

    private void RequireCreation(AnchorCreation creation)
    {
        context.RequireBoundTenantLease();
        Guid id = creation.Entity switch
        {
            User user => user.Id,
            Actor actor when context.IsFirstExternalAccount && actor.ActorTypeId == (int)ActorTypeEnum.User
                && actor.UserId == creation.SubjectId
                && actor.UserId is { } subject && _createdUsers.ContainsKey(subject) => actor.Id,
            _ => Guid.Empty
        };
        if (id == Guid.Empty || id != creation.Id
            || creation.Connection.State != ConnectionState.Open
            || !creation.Connection.Matches(context) || !creation.Connection.Owns(creation.Transaction)
            || !ReferenceEquals(context.Database.CurrentTransaction?.GetDbTransaction(), creation.Transaction)
            || context.Entry(creation.Entity).State == EntityState.Detached)
            throw new InvalidOperationException("discovery_anchor_creation_owner_changed");
    }

    internal sealed class AnchorCreation(IAuditableEntity entity, Guid id,
        RelationalConnectionIdentity connection, DbTransaction transaction)
    {
        internal IAuditableEntity Entity { get; } = entity;
        internal Guid? SubjectId { get; } = (entity as Actor)?.UserId;
        internal Guid Id { get; } = id;
        internal RelationalConnectionIdentity Connection { get; } = connection;
        internal DbTransaction Transaction { get; } = transaction;
    }

    internal void Reset()
    {
        _privateHomeErasure?.Invalidate();
        _privateHomeErasure = null;
        _privacyObservationVersion++;
        context.ResetDiscoveryEnrollmentCreations();
        _transactionId = null;
        _tenants.Clear();
        _tenantParents.Clear();
        _deletedTenants.Clear();
        _identityRevisions.Clear();
        _actors.Clear();
        _users.Clear();
        _records.Clear();
        _newActors.Clear();
        _newRecords.Clear();
        InvalidateAnchorCreations();
        _storedSources.Clear();
        _terminal = false;
        _flushed = false;
        _finalizationFailed = false;
        _tenantEnrollmentFenced = false;
        _managedSettings = null;
    }

    internal void EnlistSettingsSource(OrdinarySettingsMutationStore store, IOrdinarySettingsSource source)
    {
        RequireSettingsAccumulation();
        (_managedSettings ??= new(context)).Attach(store, source);
    }

    internal void EnlistSettingsSource(AtprotoFederationSettingsMutationStore store, IAtprotoFederationSettingsSource source)
    {
        RequireSettingsAccumulation();
        (_managedSettings ??= new(context)).Attach(store, source);
    }

    internal void EnlistSettingsSource(MixedSettingsBatchStore store, MixedSettingsBatchMutation mutation)
    {
        RequireSettingsAccumulation();
        (_managedSettings ??= new(context)).Attach(store, mutation);
    }

    internal Task RequireSettingsCompleteAsync(OrdinarySettingsMutationStore store, IOrdinarySettingsSource source, CancellationToken token) =>
        (_managedSettings ?? throw new UnauthorizedAccessException("The original ordinary discovery owner is missing."))
            .RequireCompleteAsync(store, source, token);

    internal Task RequireSettingsCompleteAsync(AtprotoFederationSettingsMutationStore store, IAtprotoFederationSettingsSource source, CancellationToken token) =>
        (_managedSettings ?? throw new UnauthorizedAccessException("The original federation discovery owner is missing."))
            .RequireCompleteAsync(store, source, token);

    internal Task RequireSettingsCompleteAsync(MixedSettingsBatchStore store, MixedSettingsBatchMutation mutation, CancellationToken token) =>
        (_managedSettings ?? throw new UnauthorizedAccessException("The original mixed discovery owner is missing."))
            .RequireCompleteAsync(store, mutation, token);

    private void RequireSettingsAccumulation()
    {
        EnsureTransaction();
        if (_terminal || _finalizationFailed
            || _tenants.Count != 0 || _identityRevisions.Count != 0 || _deletedTenants.Count != 0
            || context.DiscoveryEnrollmentCreationIds.Any()
            || _tenantParents.Count != 0 || _tenantEnrollmentFenced || _actors.Count != 0
            || _users.Count != 0 || _records.Count != 0 || _newActors.Count != 0 || _newRecords.Count != 0
            || _createdUsers.Count != 0 || _createdPersonalActors.Count != 0)
            throw new InvalidOperationException("Original managed Settings cannot mix discovery mutation owners.");
    }

    private void RequireGenericAccumulation()
    {
        if (_managedSettings is not null)
            throw new InvalidOperationException("Original managed Settings cannot mix discovery mutation owners.");
    }

    internal void RequireEnrollmentCreation()
    {
        EnsureTransaction();
        RequireGenericAccumulation();
        if (_terminal || _finalizationFailed)
            throw new InvalidOperationException("Source writes cannot follow the terminal discovery fence.");
    }

    internal void InvalidateEnrollmentCreation() => _finalizationFailed = true;

    internal void RequireEnrollmentCapacity()
    {
        if (_tenants.Union(_identityRevisions.Keys).Union(context.DiscoveryEnrollmentCreationIds).Count() > MaximumAffectedTenants)
            throw new InvalidOperationException("discovery_disclosure_fanout_exceeded");
    }

    private void EnsureTransaction()
    {
        Guid id = context.Database.CurrentTransaction?.TransactionId
            ?? throw new InvalidOperationException("Disclosure source mutation requires a native transaction.");
        if (_transactionId == id)
            return;
        Reset();
        _transactionId = id;
    }

    private Guid[] Keys(EntityEntry entry, string property)
    {
        PropertyEntry value = entry.Property(property);
        object? stored = _storedSources.TryGetValue(entry.Entity, out PropertyValues? values)
            ? values[property] : null;
        return new[] { value.CurrentValue, entry.State == EntityState.Added ? null : value.OriginalValue, stored }
            .OfType<Guid>().Where(id => id != Guid.Empty).Distinct().ToArray();
    }

    private async Task<bool> IsRankOnlyAsync(EntityEntry entry, CancellationToken cancellationToken)
    {
        PropertyEntry[] writes = entry.Properties.Where(property => property.IsModified).ToArray();
        if (writes.Any(property => !CounterOrAudit(property)
                && !Same(property, property.CurrentValue, property.OriginalValue)))
            return false;
        if (writes.All(CounterOrAudit))
            return true;

        // GenericRepository.Update can attach a detached event and mark every
        // column modified. Compare its public fields against a held current row;
        // missing original values must not hide a title or ownership change.
        EventDiscoverySourceProviderOperations.RequireCurrentClassificationRead(context);
        Guid tenantId = ((ITenantEntity)entry.Entity).TenantId;
        Guid id = (Guid)entry.Property(nameof(Event.Id)).CurrentValue!;
        if (entry.Entity is Event)
            await RelationalEntityRowFence.AcquireAsync<Event>(context, tenantId, value => value.Id, id, cancellationToken);
        else
            await RelationalEntityRowFence.AcquireAsync<EventSeries>(context, tenantId, value => value.Id, id, cancellationToken);
        PropertyValues? stored = await entry.GetDatabaseValuesAsync(cancellationToken);
        if (stored is null)
            return false;
        if (!_storedSources.TryGetValue(entry.Entity, out PropertyValues? planned)
            || OwnershipFields
                .Where(name => entry.Metadata.FindProperty(name) is not null)
                .Any(name => !Equals(planned[name], stored[name])))
            throw new DbUpdateConcurrencyException("Discovery source ownership changed before its classification fence.");
        _storedSources[entry.Entity] = stored;
        if (stored[nameof(ITenantEntity.TenantId)] is Guid previousTenant && previousTenant != tenantId)
            Enlist([previousTenant]);
        return writes.All(property => CounterOrAudit(property)
            || Same(property, property.CurrentValue, stored[property.Metadata.Name]));
    }

    private Task<PropertyValues?> ReadClassificationPlanAsync(
        EntityEntry entry, CancellationToken cancellationToken) =>
        EventDiscoverySourceProviderOperations.ReadClassificationPlanAsync(context, entry, cancellationToken);

    private static bool CounterOrAudit(PropertyEntry property) => property.Metadata.Name is
        nameof(Event.TotalViews) or nameof(Event.UpdatedAt) or nameof(Event.UpdatedBy) or nameof(Event.ConcurrencyStamp);

    private static bool Same(PropertyEntry property, object? first, object? second) =>
        property.Metadata.GetValueComparer()?.Equals(first, second) ?? Equals(first, second);

    private IEnumerable<Guid> ChangedKeys(IEnumerable<EntityEntry> entries, string property) =>
        entries.Where(entry => entry.Metadata.FindProperty(property) is not null
                && (entry.State is EntityState.Added or EntityState.Deleted
                    || entry.Property(property).IsModified
                        && (_storedSources.TryGetValue(entry.Entity, out PropertyValues? stored)
                            ? !Equals(stored[property], entry.Property(property).CurrentValue)
                            : !Equals(entry.Property(property).OriginalValue, entry.Property(property).CurrentValue)
                                || entry.Properties.All(value => Equals(value.OriginalValue, value.CurrentValue)))))
            .SelectMany(entry => Keys(entry, property));

    private async Task FenceKeysAsync<TEntity>(IEnumerable<Guid> keys, CancellationToken cancellationToken)
        where TEntity : class
    {
        Guid[] ordered = keys.Distinct().OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        if (ordered.Length > 0 && _terminal)
            throw new InvalidOperationException("Source writes cannot follow the terminal discovery fence.");
        foreach (Guid id in ordered)
        {
            if (typeof(TEntity) == typeof(Actor) && _bootstrap is { } bootstrap
                && id == bootstrap.Receipt.PersonalActorId && bootstrap.Member.ActorId == id
                && bootstrap.Member.UserId == bootstrap.Receipt.LocalSubjectId
                && context.Entry(bootstrap.Member).State == EntityState.Added)
                await PostgresHumanPrincipalSourceContract.LockBootstrapActorAsync(
                    context, bootstrap.Enrollment, bootstrap.Receipt, cancellationToken);
            else
                await RelationalEntityRowFence.AcquireGlobalAsync<TEntity>(context, id, cancellationToken);
        }
    }
}
