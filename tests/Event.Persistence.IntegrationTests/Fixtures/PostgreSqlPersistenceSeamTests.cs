using Explore.Application.Settings;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Persistence.Database;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Event.Persistence.IntegrationTests.Fixtures;

[ClassDataSource<PostgreSqlContainerFixture>(Shared = SharedType.PerClass)]
[NotInParallel]
public sealed class PostgreSqlPersistenceSeamTests(PostgreSqlContainerFixture fixture)
{
    [Test]
    [Arguments("unforced")]
    [Arguments("permissive")]
    [Arguments("set-role")]
    [Arguments("table-update")]
    [Arguments("inherited-column")]
    [Arguments("inherited-policy")]
    [Arguments("invisible-evidence")]
    [Arguments("token-policy")]
    public async Task ConfiguredEnrollmentRejectsDriftBeforeUsingTheLogin(string change)
    {
        await using var owner = fixture.CreateMigratorContext();
        var names = owner.GetService<ISqlGenerationHelper>();
        string Table<T>()
        {
            var entity = owner.Model.FindEntityType(typeof(T))!;
            return names.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        }
        string table = Table<TenantUser>();
        var enrollment = fixture.NativeQueueEnrollment;
        string role = names.DelimitIdentifier(enrollment.ConfiguredSetupLogin!);
        string executor = names.DelimitIdentifier(PostgresDiscoveryDisclosureContract.RuntimeRole);
        await owner.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await owner.Database.BeginTransactionAsync();
            await PostgresSetupLiveStoragePermissions.ApplyTrustedSettingsAsync(owner, enrollment);
            string sql = change switch
            {
                "unforced" => $"ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY",
                "permissive" => $"CREATE POLICY unexpected_access ON {table} FOR SELECT TO {role} USING (true)",
                "set-role" => $"GRANT {executor} TO {role} WITH SET TRUE",
                "table-update" => $"GRANT UPDATE ON {table} TO {role}",
                "inherited-column" => $"GRANT SELECT (description) ON {Table<Actor>()} TO {executor}",
                "inherited-policy" => $"CREATE POLICY unexpected_access ON {Table<TenantUserRoleGrant>()} FOR SELECT TO {executor} USING (true)",
                "invisible-evidence" => $"ALTER TABLE {Table<ModerationRecognitionPending>()} ENABLE ROW LEVEL SECURITY",
                "token-policy" => $"ALTER TABLE {Table<UserAuthenticationToken>()} NO FORCE ROW LEVEL SECURITY",
                _ => throw new ArgumentOutOfRangeException(nameof(change))
            };
            await owner.Database.ExecuteSqlRawAsync(sql);
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                PostgresSetupLiveStoragePermissions.ApplyTrustedSettingsAsync(owner, enrollment));
            await Assert.That(failure.Message).IsEqualTo("configured_setup_storage_not_ready");
            await transaction.RollbackAsync();
        });
    }

    [Test]
    public async Task ConfiguredLoginCannotReadSettingsOutsideTheTransactionOrRewriteTheSelector()
    {
        await fixture.ResetAsync();
        await using var owner = fixture.CreateMigratorContext();
        const string allowed = GovernanceSettingKeys.Branding.DisplayName;
        const string unrelated = GovernanceSettingKeys.Email.DeliveryEnabled;
        const string identity = InstanceOperatorIdentitySettingKeys.OperatorIdentity;
        foreach (var key in new[] { allowed, unrelated, identity })
        {
            if (!await owner.SystemSettings.AnyAsync(row => row.SettingKey == key))
                owner.SystemSettings.Add(new SystemSetting
                {
                    Id = Guid.CreateVersion7(),
                    SettingKey = key,
                    Value = key == identity ? "{}" : key == unrelated ? "false" : "\"Test instance\"",
                    ValueType = key == identity ? SettingValueType.Json
                        : key == unrelated ? SettingValueType.Boolean : SettingValueType.String,
                    CreatedAt = DateTime.UnixEpoch
                });
        }
        await owner.SaveChangesAsync();
        var names = owner.GetService<ISqlGenerationHelper>();
        string Table<T>()
        {
            var entity = owner.Model.FindEntityType(typeof(T))!;
            return names.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        }
        var options = fixture.GetNativeQueueOptions(PrimaryDatabaseRole.ConfiguredSetup);
        await using var connection = new NpgsqlConnection(
            PrimaryDatabaseConfiguration.BuildConnectionString(options).ConnectionString);
        await connection.OpenAsync();
        await using var ready = PostgresSetupLiveStoragePermissions.CreateConfiguredSetupReadiness(
            connection, owner, fixture.NativeQueueEnrollment);
        await Assert.That(await ready.ExecuteScalarAsync()).IsEqualTo(true);
        await using var read = new NpgsqlCommand($"SELECT count(*) FROM {Table<SystemSetting>()}", connection);
        await Assert.That((long)(await read.ExecuteScalarAsync())!).IsEqualTo(0L);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await using var bind = new NpgsqlCommand(
            "SELECT pg_catalog.set_config('app.current_tenant_id',@tenant,true)", connection, transaction);
        bind.Parameters.AddWithValue("tenant", Guid.CreateVersion7().ToString("D"));
        await bind.ExecuteNonQueryAsync();
        await using var visible = new NpgsqlCommand(
            $"SELECT setting_key FROM {Table<SystemSetting>()} WHERE setting_key=ANY(@keys)", connection, transaction);
        visible.Parameters.AddWithValue("keys", new[] { allowed, identity, unrelated });
        var observed = new List<string>();
        await using (var rows = await visible.ExecuteReaderAsync())
            while (await rows.ReadAsync()) observed.Add(rows.GetString(0));
        await Assert.That(observed).IsEquivalentTo(new[] { allowed, identity });
        await using var update = new NpgsqlCommand(
            $"UPDATE {Table<SystemSetting>()} SET value=value WHERE setting_key=ANY(@keys)", connection, transaction);
        update.Parameters.AddWithValue("keys", new[] { identity, unrelated });
        await Assert.That(await update.ExecuteNonQueryAsync()).IsEqualTo(0);
        await using var write = new NpgsqlCommand(
            $"UPDATE {Table<InstanceBootstrapState>()} SET selector_fingerprint=NULL", connection, transaction);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync());
        await Assert.That(denied.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege);
        await transaction.RollbackAsync();
    }

    [Test]
    public async Task ResetPreservesDistinctLoginsAndProductionSettingsReadiness()
    {
        var globalOptions = fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Global);
        var runtimeOptions = fixture.GetNativeQueueOptions(PrimaryDatabaseRole.Runtime);
        var globalFactory = new GlobalExploreDbContextFactory(globalOptions, poolSize: 1);
        var runtimeConnectionString = new NpgsqlConnectionStringBuilder(
            PrimaryDatabaseConfiguration.BuildConnectionString(runtimeOptions).ConnectionString)
        {
            Pooling = false,
        };

        await fixture.ResetAsync();

        await using var runtime = new NpgsqlConnection(runtimeConnectionString.ConnectionString);
        await runtime.OpenAsync();
        await using var runtimeLogin = new NpgsqlCommand("SELECT session_user::text", runtime);
        await Assert.That(await runtimeLogin.ExecuteScalarAsync() as string).IsEqualTo(runtimeOptions.Username);

        await using var global = await globalFactory.CreateDbContextAsync();
        await global.Database.OpenConnectionAsync();
        var globalLogin = await global.Database.SqlQueryRaw<string>("SELECT session_user::text AS \"Value\"").SingleAsync();
        await Assert.That(globalLogin).IsEqualTo(globalOptions.Username);
        await Assert.That(globalLogin).IsNotEqualTo(runtimeOptions.Username);

        // The real readiness gate checks grants, RLS policies and the installed completion contract.
        await PostgresSetupLiveStoragePermissions.RequireTrustedSettingsCurrentAsync(global, fixture.NativeQueueEnrollment);
    }
}
