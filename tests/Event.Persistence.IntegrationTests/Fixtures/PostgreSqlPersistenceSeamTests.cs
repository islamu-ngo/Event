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
    [Arguments(PrimaryDatabaseRole.Runtime)]
    [Arguments(PrimaryDatabaseRole.AtprotoSignIn)]
    [Arguments(PrimaryDatabaseRole.AtprotoEnrollment)]
    public async Task PersonalSignInKeepsSetupAndPrivateMaterialInaccessible(PrimaryDatabaseRole role)
    {
        await using var owner = fixture.CreateMigratorContext();
        var names = owner.GetService<ISqlGenerationHelper>();
        string Table<T>()
        {
            var entity = owner.Model.FindEntityType(typeof(T))!;
            return names.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        }

        var options = fixture.GetNativeQueueOptions(role);
        await using var connection = new NpgsqlConnection(
            PrimaryDatabaseConfiguration.BuildConnectionString(options).ConnectionString);
        await connection.OpenAsync();
        string pending = Table<ModerationRecognitionPending>();
        string tokens = Table<UserAuthenticationToken>();
        string identities = Table<AtprotoIdentity>();
        string bootstrap = Table<InstanceBootstrapState>();
        string[] denied =
        [
            $"SELECT session_ciphertext FROM {tokens} WHERE false",
            $"SELECT * FROM {pending} WHERE false",
            $"UPDATE {identities} SET signing_key = NULL WHERE false",
            $"UPDATE {identities} SET is_suspended = false WHERE false",
            $"UPDATE {bootstrap} SET selector_fingerprint = NULL WHERE false",
            $"UPDATE {tokens} SET user_id = NULL WHERE false",
            $"DELETE FROM {tokens} WHERE false"
        ];
        if (role == PrimaryDatabaseRole.AtprotoEnrollment)
            denied = [.. denied, $"SELECT signing_key FROM {identities} WHERE false",
                $"SELECT * FROM {Table<ModerationRecognitionCaptureItem>()} WHERE false",
                $"SELECT maintenance_service_principal_id FROM {Table<ModerationHostBinding>()} WHERE false",
                $"SELECT * FROM {Table<ModerationRecognitionActionRecovery>()} WHERE false",
                $"INSERT INTO {Table<UserIdentityEmailClaim>()} DEFAULT VALUES",
                $"UPDATE {tokens} SET session_ciphertext = NULL WHERE false",
                $"UPDATE {identities} SET handle = NULL WHERE false",
                $"SELECT * FROM {Table<PlatformUserRole>()} WHERE false",
                $"DELETE FROM {Table<TenantUser>()} WHERE false",
                $"INSERT INTO {Table<PlatformUserRole>()} DEFAULT VALUES"];
        if (role == PrimaryDatabaseRole.Runtime)
            denied = [.. denied, $"SELECT subject_id FROM {pending} WHERE false",
                $"UPDATE {tokens} SET session_ciphertext = NULL WHERE false",
                $"UPDATE {identities} SET handle = NULL WHERE false"];
        foreach (string statement in denied)
        {
            await using var command = new NpgsqlCommand(statement, connection);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            await Assert.That(failure!.SqlState).IsEqualTo(PostgresErrorCodes.InsufficientPrivilege).Because(statement);
        }
    }

    [Test]
    [Arguments("ciphertext")]
    [Arguments("runtime")]
    [Arguments("identity")]
    [Arguments("session-key")]
    [Arguments("session-parent")]
    [Arguments("did-key")]
    [Arguments("identity-actor")]
    public async Task PersonalSessionsRejectChangedStorageOrPrivileges(string change)
    {
        await using var owner = fixture.CreateMigratorContext();
        var names = owner.GetService<ISqlGenerationHelper>();
        var enrollment = fixture.NativeQueueEnrollment;
        bool newAccount = change is "did-key" or "identity-actor";
        var login = newAccount ? enrollment.AtprotoEnrollmentLogin! : enrollment.AtprotoSignInLogin!;
        var tokens = owner.Model.FindEntityType(typeof(UserAuthenticationToken))!;
        var identities = owner.Model.FindEntityType(typeof(AtprotoIdentity))!;
        await owner.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await owner.Database.BeginTransactionAsync();
            var permissions = newAccount
                ? PostgresAtprotoEnrollmentPermissions.Permissions : PostgresAtprotoSignInPermissions.Permissions;
            await permissions.ApplyAsync(owner, enrollment, login, CancellationToken.None);
            string tokenTable = names.DelimitIdentifier(tokens.GetTableName()!, tokens.GetSchema());
            string identityTable = names.DelimitIdentifier(identities.GetTableName()!, identities.GetSchema());
            string runtime = names.DelimitIdentifier(enrollment.RuntimeLogin);
            var sessionKey = tokens.GetIndexes().Single(index => index.IsUnique && index.Properties.Count == 3);
            var parent = tokens.GetForeignKeys().Single(key => key.PrincipalEntityType.ClrType == typeof(Tenant));
            var didKey = identities.GetIndexes().Single(index => index.IsUnique
                && index.Properties.Count == 1 && index.Properties[0].Name == nameof(AtprotoIdentity.Did));
            var actor = identities.GetForeignKeys().Single(key => key.PrincipalEntityType.ClrType == typeof(Actor));
            string grant = change switch
            {
                "did-key" => $"DROP INDEX {names.DelimitIdentifier(didKey.GetDatabaseName()!, identities.GetSchema())}",
                "identity-actor" => $"ALTER TABLE {identityTable} DROP CONSTRAINT {names.DelimitIdentifier(actor.GetConstraintName()!)}",
                "session-key" => $"DROP INDEX {names.DelimitIdentifier(sessionKey.GetDatabaseName()!, tokens.GetSchema())}",
                "session-parent" => $"ALTER TABLE {tokenTable} DROP CONSTRAINT {names.DelimitIdentifier(parent.GetConstraintName()!)}",
                "ciphertext" => $"GRANT SELECT (session_ciphertext) ON {tokenTable} TO {names.DelimitIdentifier(login)}",
                "runtime" => $"GRANT UPDATE (session_ciphertext) ON {tokenTable} TO {runtime}",
                "identity" => $"GRANT UPDATE (handle) ON {identityTable} TO {runtime}",
                _ => throw new ArgumentOutOfRangeException(nameof(change))
            };
            await owner.Database.ExecuteSqlRawAsync(grant);
            var rejected = await Assert.ThrowsAsync<PostgresException>(() =>
                permissions.ApplyAsync(owner, enrollment, login, CancellationToken.None));
            await Assert.That(rejected!.MessageText).IsEqualTo(change switch
            {
                "ciphertext" => "atproto_sign_in_login_drift",
                "did-key" or "identity-actor" => "atproto_enrollment_identity_drift",
                "session-key" or "session-parent" => "atproto_sign_in_session_drift",
                _ => "atproto_sign_in_runtime_source_privilege"
            });
            await transaction.RollbackAsync();
        });
    }

    [Test]
    [Arguments("unique")]
    [Arguments("event")]
    [Arguments("tag")]
    public async Task TagWriterRejectsMissingAssignmentConstraints(string constraint)
    {
        await using var owner = fixture.CreateMigratorContext();
        var names = owner.GetService<ISqlGenerationHelper>();
        var enrollment = fixture.NativeQueueEnrollment;
        var assignment = owner.Model.FindEntityType(typeof(EventTags))!;
        var table = names.DelimitIdentifier(assignment.GetTableName()!, assignment.GetSchema());
        var uniqueIndex = assignment.GetIndexes().Single(index => index.IsUnique && index.Properties.Count == 3);
        var parentType = constraint == "tag" ? typeof(Tag) : typeof(global::Explore.Domain.Event);
        var parentKey = assignment.GetForeignKeys().Single(key => key.PrincipalEntityType.ClrType == parentType);
        string dropConstraint = constraint == "unique"
            ? $"DROP INDEX {names.DelimitIdentifier(uniqueIndex.GetDatabaseName()!, assignment.GetSchema())}"
            : $"ALTER TABLE {table} DROP CONSTRAINT {names.DelimitIdentifier(parentKey.GetConstraintName()!)}";
        var cancellationToken = TestContext.Current!.Execution.CancellationToken;
        await owner.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await owner.Database.BeginTransactionAsync(cancellationToken);
            await PostgresEventTagPermissions.ApplyAsync(owner, enrollment, cancellationToken);
            await owner.Database.ExecuteSqlRawAsync(dropConstraint, cancellationToken);
            var failure = await Assert.ThrowsAsync<PostgresException>(() =>
                PostgresEventTagPermissions.ApplyAsync(owner, enrollment, cancellationToken));
            await Assert.That(failure!.MessageText).IsEqualTo(constraint == "unique"
                ? "event_tag_unique_index_drift" : "event_tag_tenant_foreign_key_drift");
            await transaction.RollbackAsync(cancellationToken);
        });
    }

    [Test]
    [Arguments("sequence")]
    [Arguments("maintain")]
    [Arguments("column")]
    [Arguments("runtime-membership")]
    [Arguments("membership")]
    [Arguments("unrelated-table")]
    [Arguments("runtime-read")]
    [Arguments("runtime-update")]
    public async Task TagLoginRejectsExcessAuthorityWithoutRepair(string change)
    {
        await using var owner = fixture.CreateMigratorContext();
        var names = owner.GetService<ISqlGenerationHelper>();
        var enrollment = fixture.NativeQueueEnrollment;
        var login = names.DelimitIdentifier(enrollment.EventTagMutationLogin!);
        var entity = owner.Model.FindEntityType(typeof(EventTags))!;
        var table = names.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        var sequence = names.DelimitIdentifier("tag_login_drift", entity.GetSchema());
        await owner.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await owner.Database.BeginTransactionAsync();
            await PostgresEventTagPermissions.ApplyAsync(owner, enrollment, CancellationToken.None);
            string sql = change switch
            {
                "sequence" => $"CREATE SEQUENCE {sequence}; GRANT USAGE ON SEQUENCE {sequence} TO {login}",
                "maintain" => $"GRANT MAINTAIN ON {table} TO {login}",
                "column" => $"GRANT UPDATE (created_by) ON {table} TO {login}",
                "runtime-read" => $"GRANT SELECT (id) ON {table} TO {names.DelimitIdentifier(enrollment.RuntimeLogin)}",
                "runtime-update" => $"GRANT UPDATE (tag_id) ON {table} TO {names.DelimitIdentifier(enrollment.RuntimeLogin)}",
                "runtime-membership" => $"GRANT {login} TO {names.DelimitIdentifier(enrollment.RuntimeLogin)} WITH INHERIT FALSE, SET TRUE",
                "membership" => $"GRANT {login} TO {names.DelimitIdentifier(enrollment.GlobalLogin)} WITH INHERIT FALSE, SET TRUE",
                "unrelated-table" => $"CREATE SCHEMA tag_drift; CREATE TABLE tag_drift.unrelated(id uuid); GRANT SELECT ON tag_drift.unrelated TO {login}",
                _ => throw new ArgumentOutOfRangeException(nameof(change))
            };
            await owner.Database.ExecuteSqlRawAsync(sql);
            var failure = await Assert.ThrowsAsync<PostgresException>(() =>
                PostgresEventTagPermissions.ApplyAsync(owner, enrollment, CancellationToken.None));
            await Assert.That(failure!.MessageText).IsEqualTo(change is "runtime-read" or "runtime-update" or "runtime-membership"
                ? "event_tag_runtime_source_privilege" : "event_tag_login_drift");
            await transaction.RollbackAsync();
        });
    }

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
