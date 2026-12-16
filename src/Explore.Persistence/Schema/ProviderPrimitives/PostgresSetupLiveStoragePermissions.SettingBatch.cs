using System.Data;
using Explore.Domain;
using Explore.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Schema;

public static partial class PostgresSetupLiveStoragePermissions
{
    // Each statement rechecks the storage contracts. Use the same column inventory as
    // the grants and preserve the separate create-only and existing-row operations.
    internal static async Task<int> SaveConfiguredSettingsAsync(
        ExploreDbContext context, TrustedSetupSettingsWriter setup, CancellationToken token)
    {
        if (context.SetupOwner is null || !context.Database.IsNpgsql()
            || context.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new UnauthorizedAccessException("Configured setup requires its PostgreSQL transaction.");

        setup.RequirePendingEffect(context);
        var entries = context.ChangeTracker.Entries<SystemSetting>().ToArray();
        int inserted = await WriteSettingsAsync(context, entries, EntityState.Added, SettingProperties, token);
        setup.RequirePendingEffect(context);
        int updated = await WriteSettingsAsync(context, entries, EntityState.Modified,
            [nameof(SystemSetting.Id), nameof(SystemSetting.SettingKey), .. SettingUpdates], token);
        return inserted + updated;
    }

    internal static async Task<int> InsertSettingDefaultsAsync(ExploreDbContext context,
        IReadOnlyList<SystemSetting> defaults, CancellationToken token)
    {
        var changes = context.ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray();
        if (context.Database.CurrentTransaction is null || !context.Database.IsNpgsql()
            || context.TenantFilterBypassReason != QueryFilters.TenantFilterBypassReasons.DatabaseSeeding
            || context.SetupOwner is not null || defaults.Count == 0 || changes.Length != defaults.Count
            || changes.Any(entry => entry.State != EntityState.Added || entry.Entity is not SystemSetting setting
                || !defaults.Contains(setting, ReferenceEqualityComparer.Instance)))
            throw new InvalidOperationException("setting_seed_batch_changed");
        // Per-row guards still run for every default. The full inventory in one command
        // exceeded the provider deadline. Keep each group inside the original savepoint.
        const int defaultsPerCommand = 6;
        int written = 0;
        foreach (var group in defaults.OrderBy(row => row.Id).Chunk(defaultsPerCommand))
        {
            written += await WriteSettingsAsync(context, group.Select(row => context.Entry(row)).ToArray(),
                EntityState.Added, SettingProperties, token);
        }
        return written;
    }

    private static async Task<int> WriteSettingsAsync(ExploreDbContext context, EntityEntry<SystemSetting>[] entries,
        EntityState state, string[] properties, CancellationToken token)
    {
        var (table, columns) = SettingsSource(context);
        var names = context.GetService<ISqlGenerationHelper>();
        string Column(string property) => names.DelimitIdentifier(columns[property]);
        var rows = entries.Where(entry => entry.State == state).ToArray();
        if (rows.Length == 0) return 0;
        await using var command = context.Database.GetDbConnection().CreateCommand();
        List<object> parameters = [];
        string Bind(PropertyEntry property)
        {
            string name = $"p{parameters.Count}";
            parameters.Add(property.Metadata.GetRelationalTypeMapping().CreateParameter(
                command, name, property.CurrentValue, property.Metadata.IsNullable));
            return "@" + name;
        }

        string fields = string.Join(", ", properties.Select(Column));
        string values = string.Join(", ", rows.Select(row =>
            "(" + string.Join(", ", properties.Select(property => Bind(row.Property(property)))) + ")"));
        string sql;
        if (state == EntityState.Added)
            sql = $"INSERT INTO {table} ({fields}) VALUES {values}";
        else
        {
            string assignments = string.Join(", ", SettingUpdates.Select(Column).Select(field => $"{field} = source.{field}"));
            string id = Column(nameof(SystemSetting.Id));
            string key = Column(nameof(SystemSetting.SettingKey));
            sql = $"""
                UPDATE {table} AS target SET {assignments}
                FROM (VALUES {values}) AS source ({fields})
                WHERE target.{id} = source.{id} AND target.{key} = source.{key}
                """;
        }
        int affected = await context.Database.ExecuteSqlRawAsync(sql, parameters, token);
        if (affected != rows.Length)
            throw new DbUpdateConcurrencyException("The settings batch did not write every admitted row.");
        return affected;
    }
}
