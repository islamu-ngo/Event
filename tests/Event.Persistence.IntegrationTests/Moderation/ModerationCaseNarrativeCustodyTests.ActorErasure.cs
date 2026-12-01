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
    public async Task SequentialHumanErasurePreservesAccountingAndIndependentGrantActors()
    {
        await using var database = await SourceDatabase.CreateAsync();
        var (first, _, _) = await PrepareErasureNarrativesAsync(database, 2);
        var clock = new NarrativeClock(database);
        Guid callerOnlyId, issuerOnlyId, bothId, unrelatedId, revokedId, revocationId, unrelatedPolicyId;
        Guid reviewerRoleId, assessorRoleId;
        long policyRevision, submissionTicks, readTicks;
        await using (var seed = first.Context())
        {
            seed.ModerationTrustDomainId = database.Instance.TrustDomainId;
            var acknowledgement = await seed.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                .FirstAsync(row => row.TenantId == first.Scope.Id && row.CallerUserId == database.AdministratorId);
            var receipt = await seed.ModerationCaseTargetReceipts.IgnoreQueryFilters()
                .SingleAsync(row => row.Id == acknowledgement.ReceiptId);
            var administratorRoleId = await seed.PlatformUserRoles
                .Where(row => row.UserId == database.AdministratorId).Select(row => row.Id).SingleAsync();
            reviewerRoleId = await seed.PlatformUserRoles
                .Where(row => row.UserId == database.ReviewerId).Select(row => row.Id).SingleAsync();
            assessorRoleId = await seed.PlatformUserRoles
                .Where(row => row.UserId == database.UrgencyAssessorId).Select(row => row.Id).SingleAsync();
            ModerationCaseReadGrant Grant(Guid caller, Guid issuer, Guid role) =>
                ModerationCaseReadGrant.Grant(Guid.CreateVersion7(), first.Scope.Id, first.Scope.TrustDomainId,
                    acknowledgement.CaseId, acknowledgement.CaseRevision, receipt.SourceId,
                    caller, issuer, role, true, clock.GetUtcNow(), clock.GetUtcNow().AddMinutes(5));
            var callerOnly = Grant(database.AdministratorId, database.ReviewerId, reviewerRoleId);
            var issuerOnly = Grant(database.ReviewerId, database.AdministratorId, administratorRoleId);
            var both = Grant(database.AdministratorId, database.AdministratorId, administratorRoleId);
            var unrelated = Grant(database.ReviewerId, database.UrgencyAssessorId, assessorRoleId);
            var revoked = Grant(database.ReviewerId, database.UrgencyAssessorId, assessorRoleId);
            revoked.Revoke(1, clock.GetUtcNow());
            var revocation = ModerationCaseReadGrantRevocationReceipt.Record(Guid.CreateVersion7(),
                revoked, 1, database.AdministratorId, administratorRoleId, true);
            callerOnlyId = callerOnly.Id;
            issuerOnlyId = issuerOnly.Id;
            bothId = both.Id;
            unrelatedId = unrelated.Id;
            revokedId = revoked.Id;
            revocationId = revocation.Id;
            var policy = await seed.ModerationCaseTargetPolicies.IgnoreQueryFilters()
                .SingleAsync(row => row.TenantId == first.Scope.Id && row.TargetKind == ModerationCaseTargetKind.Service);
            policyRevision = policy.Revision;
            submissionTicks = policy.SubmissionLifetimeTicks;
            readTicks = policy.ReadLifetimeTicks;
            var unrelatedPolicy = ModerationCaseTargetPolicy.Adopt(Guid.CreateVersion7(), first.Scope.Id,
                first.Scope.TrustDomainId, ModerationCaseTargetKind.EventVersion,
                TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5), database.ReviewerId);
            unrelatedPolicyId = unrelatedPolicy.Id;
            seed.AddRange(callerOnly, issuerOnly, both, unrelated, revoked, revocation, unrelatedPolicy);
            await seed.SaveChangesAsync();
        }

        await using var authority = await NarrativeErasureAuthority.CreateAsync(clock);
        await using (var context = first.Context(global: true))
        await using (var humanGate = new HumanSecuritySourceGate(context))
        await using (var human = await humanGate.AcquireAsync())
        await using (var discoveryGate = new EventDiscoveryEnrollmentGate(context))
        await using (var discovery = await discoveryGate.AcquireAsync())
        await using (var runtime = GlobalLocationPrivacyErasureTests.CreateRuntime(
            context, authority.Repository(context), clock))
            await Assert.That((await runtime.Service.EraseUserAsync(
                database.AdministratorId, Guid.CreateVersion7(), default)).Status).IsEqualTo("completed");

        await using (var verify = first.Context())
        {
            var grants = await verify.ModerationCaseReadGrants.IgnoreQueryFilters().ToDictionaryAsync(row => row.Id);
            var callerOnly = grants[callerOnlyId];
            await Assert.That(callerOnly.CallerUserId).IsNull();
            await Assert.That(callerOnly.CallerErased).IsTrue();
            await Assert.That(callerOnly.IssuerUserId).IsEqualTo(database.ReviewerId);
            await Assert.That(callerOnly.IssuerRoleGrantId).IsEqualTo(reviewerRoleId);
            await Assert.That(callerOnly.IssuerErased).IsFalse();
            await Assert.That(callerOnly.IsCurrentAt(clock.GetUtcNow())).IsFalse();
            var issuerOnly = grants[issuerOnlyId];
            await Assert.That(issuerOnly.CallerUserId).IsEqualTo(database.ReviewerId);
            await Assert.That(issuerOnly.CallerErased).IsFalse();
            await Assert.That(issuerOnly.IssuerUserId).IsNull();
            await Assert.That(issuerOnly.IssuerRoleGrantId).IsNull();
            await Assert.That(issuerOnly.IssuerPlatformGrant).IsFalse();
            await Assert.That(issuerOnly.IssuerErased).IsTrue();
            await Assert.That(issuerOnly.IsCurrentAt(clock.GetUtcNow())).IsFalse();
            await Assert.That(grants[bothId].CallerUserId).IsNull();
            await Assert.That(grants[bothId].IssuerUserId).IsNull();
            await Assert.That(grants[unrelatedId].CallerUserId).IsEqualTo(database.ReviewerId);
            await Assert.That(grants[unrelatedId].IssuerUserId).IsEqualTo(database.UrgencyAssessorId);
            await Assert.That(grants[unrelatedId].IssuerRoleGrantId).IsEqualTo(assessorRoleId);
            await Assert.That(grants[unrelatedId].IsCurrentAt(clock.GetUtcNow())).IsTrue();
            await Assert.That(grants[revokedId].Revision).IsEqualTo(2);
            await Assert.That(grants[revokedId].RevokedAt).IsEqualTo(clock.GetUtcNow());
            var revocation = await verify.ModerationCaseReadGrantRevocationReceipts.IgnoreQueryFilters()
                .SingleAsync(row => row.Id == revocationId);
            await Assert.That(revocation.AdministratorErased).IsTrue();
            await Assert.That(revocation.AdministratorUserId).IsNull();
            await Assert.That(revocation.AdministratorRoleGrantId).IsNull();
            await Assert.That(revocation.AdministratorPlatformGrant).IsFalse();
            await Assert.That(revocation.GrantId).IsEqualTo(revokedId);
            await Assert.That(revocation.ExpectedRevision).IsEqualTo(1);
            await Assert.That(revocation.RevokedAt).IsEqualTo(clock.GetUtcNow());
            var policy = await verify.ModerationCaseTargetPolicies.IgnoreQueryFilters()
                .SingleAsync(row => row.TenantId == first.Scope.Id && row.TargetKind == ModerationCaseTargetKind.Service);
            await Assert.That(policy.ChangedByUserId).IsNull();
            await Assert.That(policy.ChangedByErased).IsTrue();
            await Assert.That(policy.Revision).IsEqualTo(policyRevision);
            await Assert.That(policy.SubmissionLifetimeTicks).IsEqualTo(submissionTicks);
            await Assert.That(policy.ReadLifetimeTicks).IsEqualTo(readTicks);
            await Assert.That(policy.Enabled).IsTrue();
            var unrelatedPolicy = await verify.ModerationCaseTargetPolicies.IgnoreQueryFilters()
                .SingleAsync(row => row.Id == unrelatedPolicyId);
            await Assert.That(unrelatedPolicy.ChangedByUserId).IsEqualTo(database.ReviewerId);
            await Assert.That(unrelatedPolicy.ChangedByErased).IsFalse();
            await Assert.That(await verify.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                .CountAsync(row => row.CallerUserId == database.ReviewerId)).IsEqualTo(2);
        }

        await using (var context = first.Context(global: true))
        await using (var humanGate = new HumanSecuritySourceGate(context))
        await using (var human = await humanGate.AcquireAsync())
        await using (var discoveryGate = new EventDiscoveryEnrollmentGate(context))
        await using (var discovery = await discoveryGate.AcquireAsync())
        await using (var runtime = GlobalLocationPrivacyErasureTests.CreateRuntime(
            context, authority.Repository(context), clock))
            await Assert.That((await runtime.Service.EraseUserAsync(
                database.ReviewerId, Guid.CreateVersion7(), default)).Status).IsEqualTo("completed");

        await using var final = first.Context();
        var history = await final.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters().ToArrayAsync();
        await Assert.That(history.Length).IsEqualTo(5);
        await Assert.That(history.All(row => row.CallerUserId is null)).IsTrue();
        await Assert.That(history.Count(row =>
            row.CallerDisposition == ModerationCaseIntakeDisposition.ErasedChargeAnchor)).IsEqualTo(4);
        await Assert.That(history.Count(row =>
            row.CallerDisposition == ModerationCaseIntakeDisposition.ErasedDuplicate)).IsEqualTo(1);
        foreach (var tenant in history.GroupBy(row => row.TenantId))
            await Assert.That(tenant.Count(row =>
                row.CallerDisposition == ModerationCaseIntakeDisposition.ErasedChargeAnchor)).IsEqualTo(2);
        var survivingIssuer = await final.ModerationCaseReadGrants.IgnoreQueryFilters()
            .SingleAsync(row => row.Id == unrelatedId);
        await Assert.That(survivingIssuer.CallerUserId).IsNull();
        await Assert.That(survivingIssuer.IssuerUserId).IsEqualTo(database.UrgencyAssessorId);
        await Assert.That(survivingIssuer.IssuerRoleGrantId).IsEqualTo(assessorRoleId);
        await Assert.That(survivingIssuer.IsCurrentAt(clock.GetUtcNow())).IsFalse();
    }

    [Test]
    [Arguments("missing-acknowledgement")]
    [Arguments("foreign-caller")]
    public async Task BrokenOriginalIntakePairRollsBackSubjectSettlement(string defect)
    {
        await using var database = await SourceDatabase.CreateAsync();
        var (first, _, _) = await PrepareErasureNarrativesAsync(database, 1);
        await using (var corrupt = first.Context())
        {
            var original = corrupt.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
                .Where(row => row.TenantId == first.Scope.Id && row.CallerUserId == database.AdministratorId);
            int affected = defect == "missing-acknowledgement"
                ? await original.ExecuteDeleteAsync()
                : await original.ExecuteUpdateAsync(update => update.SetProperty(row => row.CallerUserId, (Guid?)database.ReviewerId));
            await Assert.That(affected).IsEqualTo(1);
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
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                runtime.Service.EraseUserAsync(database.AdministratorId, intentId, default));

        await using var verify = first.Context();
        await Assert.That(await verify.ModerationCaseNarratives.IgnoreQueryFilters().CountAsync()).IsEqualTo(4);
        await Assert.That(await verify.ModerationCaseTargetReceipts.IgnoreQueryFilters()
            .CountAsync(row => row.CallerUserId == database.AdministratorId)).IsEqualTo(2);
        await Assert.That(await verify.ModerationCaseTargetReceipts.IgnoreQueryFilters()
            .AnyAsync(row => row.CallerErased)).IsFalse();
        await Assert.That(await verify.ModerationCaseIntakeAcknowledgements.IgnoreQueryFilters()
            .AnyAsync(row => row.CallerDisposition != ModerationCaseIntakeDisposition.Live)).IsFalse();
        await Assert.That(await verify.Users.AnyAsync(row => row.Id == database.AdministratorId && !row.IsDeleted)).IsTrue();
        var saga = await verify.PrivacyErasureSagas.SingleAsync(row => row.IntentId == intentId);
        await Assert.That(saga.Status).IsEqualTo(PrivacyErasureSagaStatus.Fenced);
        await Assert.That(saga.LocalSettledAtUtc).IsNull();
        await Assert.That(await verify.PrivacyErasurePolicyCoverage.AnyAsync()).IsFalse();
        await Assert.That(await verify.PrivacyErasureReplayCheckpoints.AnyAsync()).IsFalse();
    }
}
