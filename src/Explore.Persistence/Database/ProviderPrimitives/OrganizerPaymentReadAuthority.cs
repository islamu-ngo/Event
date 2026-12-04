using Explore.Application.Contracts.Persistence;
using Explore.Domain.Enums;
using Explore.Persistence.QueryFilters;
using Explore.Persistence.Repositories;
using Explore.Persistence.Schema;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Explore.Persistence.Database.ProviderPrimitives;

public sealed class OrganizerPaymentReadAuthority(IGlobalExploreDbContextFactory factory) : IOrganizerWebhookRouter, IOrganizerReadinessQueue
{
    public async Task<OrganizerWebhookRoute> RouteAsync(string provider, string account, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(account)) return OrganizerWebhookRoute.Absent;
        await using var db = await factory.CreateDbContextAsync(token);
        if (db.Database.IsNpgsql())
        {
            var row = await db.Database.SqlQueryRaw<RouteRow>($"SELECT tenant,matches FROM {PostgresOrganizerPaymentReadContract.Name(db, "organizer_webhook_route")}(@p,@a)",
                new NpgsqlParameter("p", provider), new NpgsqlParameter("a", account)).SingleAsync(token);
            return row.Matches switch { 0 => OrganizerWebhookRoute.Absent, 1 when row.Tenant.HasValue => OrganizerWebhookRoute.Unique(row.Tenant.Value), _ => OrganizerWebhookRoute.Ambiguous };
        }
        var matches = await db.OrganizerPaymentProviderConnections.IgnoreAllFilters(TenantFilterBypassReasons.OrganizerPaymentExternalAccountOwnershipCheck)
            .Where(c => c.ProviderCode == provider && c.ExternalAccountId == account).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => c.TenantId).Take(2).ToArrayAsync(token);
        return matches.Length switch { 0 => OrganizerWebhookRoute.Absent, 1 => OrganizerWebhookRoute.Unique(matches[0]), _ => OrganizerWebhookRoute.Ambiguous };
    }

    public async Task<IReadOnlyList<OrganizerReadinessKey>> ListDueAsync(DateTime cutoff, int limit, CancellationToken token)
    {
        if (limit is < 1 or > 100) return [];
        await using var db = await factory.CreateDbContextAsync(token);
        if (db.Database.IsNpgsql())
            return await db.Database.SqlQueryRaw<OrganizerReadinessKey>($"SELECT \"TenantId\" AS tenant_id, \"Id\" AS id FROM {PostgresOrganizerPaymentReadContract.Name(db, "organizer_due_keys")}(@d,@n)",
                new NpgsqlParameter("d", cutoff), new NpgsqlParameter("n", limit)).ToArrayAsync(token);
        return await db.OrganizerPaymentProviderConnections.IgnoreTenantFilter(TenantFilterBypassReasons.OrganizerPaymentReadinessWorkerCrossTenantQueue)
            .Where(c => !c.IsDeleted && (c.StatusId == (int)OrganizerPaymentProviderConnectionStatusEnum.PendingOnboarding || c.StatusId == (int)OrganizerPaymentProviderConnectionStatusEnum.Restricted)
                && (c.LastReadinessObservedAt == null || c.LastReadinessObservedAt < cutoff)).OrderBy(c => c.LastReadinessObservedAt == null ? 0 : 1)
            .ThenBy(c => c.LastReadinessObservedAt).ThenBy(c => c.CreatedAt).ThenBy(c => c.Id).Take(limit).Select(c => new OrganizerReadinessKey(c.TenantId, c.Id)).ToArrayAsync(token);
    }
    private sealed record RouteRow(Guid? Tenant, long Matches);
}
