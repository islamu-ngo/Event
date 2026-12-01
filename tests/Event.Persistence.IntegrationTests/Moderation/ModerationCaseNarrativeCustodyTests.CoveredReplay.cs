using Event.Persistence.IntegrationTests.Privacy;
using Explore.Domain;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using ISLAMU.Moderation.Domain;
using Microsoft.EntityFrameworkCore;
using SourceDatabase = Event.Persistence.IntegrationTests.Moderation.ModerationQualificationWriterTests.SourceDatabase;

namespace Event.Persistence.IntegrationTests.Moderation;

public sealed partial class ModerationCaseNarrativeCustodyTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CoveredReplayChecksOriginalActorsBeforeTrustingCompletedCoverage(bool brokenLaterPair)
    {
        await using var database = await SourceDatabase.CreateAsync();
        var (first, second, _) = await PrepareErasureNarrativesAsync(database, 2);
        ModerationCaseTargetReceipt[] originals;
        Guid[] acceptanceIds, policyIds;
        await using (var before = first.Context())
        {
            originals = await before.ModerationCaseTargetReceipts.IgnoreQueryFilters().AsNoTracking()
                .Where(row => row.CallerUserId == database.AdministratorId).ToArrayAsync();
            acceptanceIds = await before.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                .Where(row => row.CallerUserId == database.AdministratorId).Select(row => row.Id).ToArrayAsync();
            policyIds = await before.ModerationCaseTargetPolicies.IgnoreQueryFilters()
                .Where(row => row.ChangedByUserId == database.AdministratorId).Select(row => row.Id).ToArrayAsync();
        }
        var clock = new NarrativeClock(database);
        await using var authority = await NarrativeErasureAuthority.CreateAsync(clock);
        Guid intentId = Guid.CreateVersion7();
        await using (var context = first.Context(global: true))
        await using (var humanGate = new HumanSecuritySourceGate(context))
        await using (var human = await humanGate.AcquireAsync())
        await using (var discoveryGate = new EventDiscoveryEnrollmentGate(context))
        await using (var discovery = await discoveryGate.AcquireAsync())
        await using (var runtime = GlobalLocationPrivacyErasureTests.CreateRuntime(
            context, authority.Repository(context), clock))
            await Assert.That((await runtime.Service.EraseUserAsync(
                database.AdministratorId, intentId, default)).Status).IsEqualTo("completed");

        long checkpointSequence;
        int outboxCount, providerWorkCount;
        await using (var restore = first.Context(global: true))
        {
            var checkpoint = await restore.PrivacyErasureReplayCheckpoints.AsNoTracking().SingleAsync();
            checkpointSequence = checkpoint.AuthoritySequence;
            await Assert.That(await restore.PrivacyErasurePolicyCoverage.CountAsync()).IsEqualTo(1);
            var saga = await restore.PrivacyErasureSagas.AsNoTracking().SingleAsync(row => row.IntentId == intentId);
            await Assert.That(saga.Status).IsEqualTo(PrivacyErasureSagaStatus.Completed);
            providerWorkCount = saga.ProviderWorkCount;
            outboxCount = await restore.OutboxMessages.CountAsync();

            // Restore only original coordinates to model a pre-repair completed
            // snapshot. This bypass is an invariant breaker, never an application write path.
            foreach (var original in originals)
            {
                await restore.ModerationCaseTargetReceipts.IgnoreQueryFilters()
                    .Where(row => row.Id == original.Id).ExecuteUpdateAsync(update => update
                        .SetProperty(row => row.CallerUserId, original.CallerUserId)
                        .SetProperty(row => row.CallerErased, false)
                        .SetProperty(row => row.RelationshipSourceId, original.RelationshipSourceId)
                        .SetProperty(row => row.RelationshipRevision, original.RelationshipRevision)
                        .SetProperty(row => row.RelationshipConcurrencyStamp, original.RelationshipConcurrencyStamp)
                        .SetProperty(row => row.RelationshipFactsDigest, original.RelationshipFactsDigest));
            }
            await restore.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                .Where(row => acceptanceIds.Contains(row.Id)).ExecuteUpdateAsync(update => update
                    .SetProperty(row => row.CallerUserId, (Guid?)database.AdministratorId)
                    .SetProperty(row => row.CallerDisposition, ModerationCaseIntakeDisposition.Live));
            await restore.ModerationCaseTargetPolicies.IgnoreQueryFilters()
                .Where(row => policyIds.Contains(row.Id)).ExecuteUpdateAsync(update => update
                    .SetProperty(row => row.ChangedByUserId, (Guid?)database.AdministratorId)
                    .SetProperty(row => row.ChangedByErased, false));
            if (brokenLaterPair)
                await restore.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                    .Where(row => row.TenantId == second.Scope.Id && acceptanceIds.Contains(row.Id))
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.CallerUserId, (Guid?)database.ReviewerId));
        }

        await using (var context = first.Context(global: true))
        await using (var humanGate = new HumanSecuritySourceGate(context))
        await using (var human = await humanGate.AcquireAsync())
        await using (var discoveryGate = new EventDiscoveryEnrollmentGate(context))
        await using (var discovery = await discoveryGate.AcquireAsync())
        await using (var runtime = GlobalLocationPrivacyErasureTests.CreateRuntime(
            context, authority.Repository(context), clock))
        {
            if (brokenLaterPair)
                await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.Service.ReplayPendingAsync(default));
            else
            {
                await runtime.Service.ReplayPendingAsync(default);
                await runtime.Service.ReplayPendingAsync(default);
            }
        }
        if (!brokenLaterPair)
            await AssertNarrativeErasureAsync(database, 5, intentId);
        await using var verify = first.Context(global: true);
        await Assert.That(await verify.PrivacyErasureReplayCheckpoints.CountAsync()).IsEqualTo(1);
        await Assert.That((await verify.PrivacyErasureReplayCheckpoints.AsNoTracking().SingleAsync()).AuthoritySequence)
            .IsEqualTo(checkpointSequence);
        await Assert.That(await verify.PrivacyErasurePolicyCoverage.CountAsync()).IsEqualTo(1);
        await Assert.That(await verify.OutboxMessages.CountAsync()).IsEqualTo(outboxCount);
        var finalSaga = await verify.PrivacyErasureSagas.AsNoTracking().SingleAsync(row => row.IntentId == intentId);
        await Assert.That(finalSaga.Status).IsEqualTo(PrivacyErasureSagaStatus.Completed);
        await Assert.That(finalSaga.ProviderWorkCount).IsEqualTo(providerWorkCount);
        if (brokenLaterPair)
        {
            await Assert.That(await verify.ModerationCaseTargetReceipts.IgnoreQueryFilters()
                .CountAsync(row => row.CallerUserId == database.AdministratorId)).IsEqualTo(3);
            await Assert.That(await verify.ModerationCaseTargetReceipts.IgnoreQueryFilters()
                .AnyAsync(row => row.CallerErased)).IsFalse();
            await Assert.That(await verify.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                .CountAsync(row => row.CallerUserId == database.AdministratorId)).IsEqualTo(2);
            await Assert.That(await verify.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                .AnyAsync(row => row.CallerDisposition != ModerationCaseIntakeDisposition.Live)).IsFalse();
            await Assert.That(await verify.ModerationCaseTargetPolicies.IgnoreQueryFilters()
                .CountAsync(row => row.ChangedByUserId == database.AdministratorId)).IsEqualTo(2);
        }
    }
}
