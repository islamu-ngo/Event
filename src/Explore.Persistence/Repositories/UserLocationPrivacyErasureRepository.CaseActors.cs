using Explore.Domain;
using Explore.Persistence.QueryFilters;
using Microsoft.EntityFrameworkCore;

namespace Explore.Persistence.Repositories;

public sealed partial class UserLocationPrivacyErasureRepository
{
    // The caller owns the exact retained saga, Human row fence and Serializable
    // transaction, and has selected this original tenant's native RLS partition.
    private async Task EraseCaseActorsInTenantAsync(Guid humanId, Guid tenantId, CancellationToken token)
    {
        string reason = TenantFilterBypassReasons.UserPrivacyErasure;
        var receipts = await dbContext.ModerationCaseTargetReceipts.IgnoreAllFilters(reason)
            .Where(row => row.TenantId == tenantId && row.CallerUserId == humanId).ToListAsync(token);
        var acknowledgements = await dbContext.ModerationCaseIntakeAcknowledgements.IgnoreAllFilters(reason)
            .Where(row => row.TenantId == tenantId && row.CallerUserId == humanId).ToListAsync(token);
        var receiptsById = receipts.ToDictionary(row => row.Id);
        var acknowledgementsByReceipt = acknowledgements.ToDictionary(row => row.ReceiptId);

        // Validate both directions before unlinking. Neither a missing acceptance
        // nor a receipt owned by another Human may manufacture anonymous capacity.
        foreach (var receipt in receipts)
        {
            receipt.ValidatePersistedState();
            if (receipt.CallerErased
                || receipt.ConsumedCaseId is not null && !acknowledgementsByReceipt.ContainsKey(receipt.Id))
                throw new InvalidOperationException("Actor erasure requires complete original intake history.");
        }
        foreach (var acknowledgement in acknowledgements)
        {
            acknowledgement.ValidatePersistedState();
            if (acknowledgement.CallerDisposition != ModerationCaseIntakeDisposition.Live
                || !receiptsById.TryGetValue(acknowledgement.ReceiptId, out var receipt)
                || receipt.TenantId != acknowledgement.TenantId
                || receipt.CallerUserId != acknowledgement.CallerUserId
                || receipt.SourceOriginTrustDomainId != acknowledgement.TrustDomainId
                || receipt.ConsumedCaseId != acknowledgement.CaseId
                || receipt.ConsumedOperationId != acknowledgement.OperationId
                || receipt.Revision != acknowledgement.ReceiptRevision
                || receipt.ConsumedAt != acknowledgement.AcceptedAt)
                throw new InvalidOperationException("Actor erasure requires the original receipt and acceptance pair.");
        }

        // Live budget history groups one Human's occurrence across the complete
        // instance ancestry in this tenant. Preserve its earliest charge time,
        // independent of later policy/source renewals, before removing that Human.
        var anchors = acknowledgements.GroupBy(row =>
        {
            var receipt = receiptsById[row.ReceiptId];
            return (receipt.SourceOriginTrustDomainId, receipt.SourceOriginSolutionId,
                receipt.SourceOriginInstanceId, receipt.OccurrenceId);
        }).Select(group => group.OrderBy(row => row.AcceptedAt).ThenBy(row => row.Id).First().Id).ToHashSet();
        foreach (var acknowledgement in acknowledgements)
            acknowledgement.EraseCaller(anchors.Contains(acknowledgement.Id)
                ? ModerationCaseIntakeDisposition.ErasedChargeAnchor
                : ModerationCaseIntakeDisposition.ErasedDuplicate);
        foreach (var receipt in receipts)
            receipt.EraseCaller();

        var grants = await dbContext.ModerationCaseReadGrants.IgnoreAllFilters(reason)
            .Where(row => row.TenantId == tenantId
                && (row.CallerUserId == humanId || row.IssuerUserId == humanId)).ToListAsync(token);
        foreach (var grant in grants)
        {
            if (grant.CallerUserId == humanId) grant.EraseCaller();
            if (grant.IssuerUserId == humanId) grant.EraseIssuer();
        }
        var revocations = await dbContext.ModerationCaseReadGrantRevocationReceipts.IgnoreAllFilters(reason)
            .Where(row => row.TenantId == tenantId && row.AdministratorUserId == humanId).ToListAsync(token);
        foreach (var revocation in revocations)
            revocation.EraseAdministrator();
        var policies = await dbContext.ModerationCaseTargetPolicies.IgnoreAllFilters(reason)
            .Where(row => row.TenantId == tenantId && row.ChangedByUserId == humanId).ToListAsync(token);
        foreach (var policy in policies)
            policy.EraseChangedBy();
        if (receipts.Count != 0 || acknowledgements.Count != 0 || grants.Count != 0
            || revocations.Count != 0 || policies.Count != 0)
            await dbContext.SaveChangesAsync(token);
    }
}
