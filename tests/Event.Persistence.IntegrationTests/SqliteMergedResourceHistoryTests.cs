using Event.Persistence.IntegrationTests.Database;
using Explore.Domain;
using Explore.Persistence;
using Explore.Persistence.Schema;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Event.Persistence.IntegrationTests;

// Current resource storage and focused native SQLite rebuild regressions.
public sealed class SqliteMergedResourceHistoryTests
{
    private const string Resources = "ie_event_resources";
    private const string Quarantines = "ie_event_resource_moderation_quarantines";
    private const string RelativeOrder = "ck_event_resources_relative_availability_order";

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(false, false, true)]
    public async Task Dependent_rebuild_before_principal_alternate_key_preserves_rows_and_restores_foreign_keys(
        bool explicitTableDrop, bool precedingRebuildBatch, bool invalidExistingOwnership)
    {
        await using var context = CreateContext();
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync("""
            PRAGMA foreign_keys = ON;
            CREATE TABLE rebuild_links (
                id INTEGER NOT NULL PRIMARY KEY,
                tenant_id INTEGER NOT NULL,
                report_id INTEGER NOT NULL,
                payload TEXT NOT NULL);
            CREATE TABLE rebuild_signals (
                id INTEGER NOT NULL PRIMARY KEY,
                tenant_id INTEGER NOT NULL,
                report_id INTEGER NOT NULL,
                legacy_link_id INTEGER NOT NULL REFERENCES rebuild_links(id) ON DELETE CASCADE,
                payload TEXT NOT NULL);
            CREATE TABLE rebuild_discarded (id INTEGER NOT NULL PRIMARY KEY);
            CREATE TABLE rebuild_first (id INTEGER NOT NULL PRIMARY KEY, owner_id INTEGER NOT NULL);
            INSERT INTO rebuild_links VALUES (7, 10, 20, 'retained link');
            INSERT INTO rebuild_signals VALUES (8, 10, 20, 7, 'retained signal');
            INSERT INTO rebuild_first VALUES (9, 30);
            """);
        if (invalidExistingOwnership)
            await context.Database.ExecuteSqlRawAsync("UPDATE rebuild_signals SET tenant_id = 11;");
        var builder = new ModelBuilder();
        var first = builder.Entity("FirstRebuild");
        first.ToTable("rebuild_first");
        first.Property<int>("id").HasColumnType("INTEGER");
        first.Property<int>("owner_id").HasColumnType("INTEGER");
        first.HasKey("id");
        first.HasAlternateKey("owner_id").HasName("ak_rebuild_first_owner");
        var links = builder.Entity("RebuildLink");
        links.ToTable("rebuild_links");
        foreach (string column in new[] { "id", "tenant_id", "report_id" })
            links.Property<int>(column).HasColumnType("INTEGER");
        links.Property<string>("payload").IsRequired().HasColumnType("TEXT");
        links.HasKey("id");
        links.HasAlternateKey("tenant_id", "report_id", "id").HasName("ak_rebuild_links_owner");
        var signals = builder.Entity("RebuildSignal");
        signals.ToTable("rebuild_signals");
        foreach (string column in new[] { "id", "tenant_id", "report_id", "legacy_link_id" })
            signals.Property<int>(column).HasColumnType("INTEGER");
        signals.Property<int?>("provider_link_id").HasColumnType("INTEGER");
        signals.Property<string>("payload").IsRequired().HasColumnType("TEXT");
        signals.HasKey("id");
        signals.HasOne("RebuildLink").WithMany().HasForeignKey("legacy_link_id")
            .HasPrincipalKey("id").OnDelete(DeleteBehavior.Cascade);
        signals.HasOne("RebuildLink").WithMany().HasForeignKey("tenant_id", "report_id", "provider_link_id")
            .HasPrincipalKey("tenant_id", "report_id", "id").OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_rebuild_signals_owner");
        IModel target = context.GetService<IModelRuntimeInitializer>()
            .Initialize(builder.FinalizeModel(), designTime: true);
        var operations = new List<MigrationOperation>
        {
            new AddColumnOperation
            {
                Table = "rebuild_signals", Name = "provider_link_id",
                ClrType = typeof(int), ColumnType = "INTEGER", IsNullable = true,
                DefaultValue = invalidExistingOwnership ? 7 : null
            },
            new AddUniqueConstraintOperation
            {
                Table = "rebuild_links", Name = "ak_rebuild_links_owner",
                Columns = ["tenant_id", "report_id", "id"]
            },
            new AddForeignKeyOperation
            {
                Table = "rebuild_signals", Name = "fk_rebuild_signals_owner",
                Columns = ["tenant_id", "report_id", "provider_link_id"],
                PrincipalTable = "rebuild_links", PrincipalColumns = ["tenant_id", "report_id", "id"],
                OnDelete = ReferentialAction.Restrict
            }
        };
        if (explicitTableDrop)
            operations.Add(new DropTableOperation { Name = "rebuild_discarded" });

        IReadOnlyList<MigrationCommand> commands;
        if (precedingRebuildBatch)
        {
            // The configurable generator concatenates two provider batches before wrapping.
            // An inner batch's FK-on command must not expose the next batch's incomplete keys.
            var dependencies = context.GetService<MigrationsSqlGeneratorDependencies>();
            var native = new SqliteMigrationsSqlGenerator(
                dependencies, context.GetService<IRelationalAnnotationProvider>());
            var preceding = native.Generate(
                [new AddUniqueConstraintOperation
                {
                    Table = "rebuild_first", Name = "ak_rebuild_first_owner", Columns = ["owner_id"]
                }], target);
            commands = ConfigurableSchemaMigrationOperations.WrapSqliteTableDrops(
                preceding.Concat(native.Generate(operations, target)).ToArray(), operations, dependencies);
        }
        else
        {
            commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, target);
        }
        if (invalidExistingOwnership)
        {
            SqliteException? rejection = null;
            try
            {
                foreach (MigrationCommand command in commands)
                    await context.Database.ExecuteSqlRawAsync(command.CommandText);
            }
            catch (SqliteException exception)
            {
                rejection = exception;
            }
            if (rejection is null)
                throw new InvalidOperationException("The rebuild must reject an existing cross-tenant reference.");
            await Assert.That(rejection.SqliteErrorCode).IsEqualTo(19);
            await Assert.That(rejection.SqliteExtendedErrorCode).IsEqualTo(275);
            return;
        }

        foreach (MigrationCommand command in commands)
            await context.Database.ExecuteSqlRawAsync(command.CommandText);

        await Assert.That(await ReadScalar(context, "PRAGMA foreign_keys;")).IsEqualTo(1L);
        await Assert.That(await ReadScalar(context,
            "SELECT COUNT(*) FROM rebuild_first WHERE id = 9 AND owner_id = 30;")).IsEqualTo(1L);
        await Assert.That(await ReadScalar(context,
            "SELECT COUNT(*) FROM rebuild_links WHERE id = 7 AND tenant_id = 10 AND report_id = 20 AND payload = 'retained link';"))
            .IsEqualTo(1L);
        await Assert.That(await ReadScalar(context,
            "SELECT COUNT(*) FROM rebuild_signals WHERE id = 8 AND legacy_link_id = 7 AND provider_link_id IS NULL AND payload = 'retained signal';"))
            .IsEqualTo(1L);
        await context.Database.ExecuteSqlRawAsync("UPDATE rebuild_signals SET provider_link_id = 7 WHERE id = 8;");
        await Assert.That(async () => await context.Database.ExecuteSqlRawAsync(
            "UPDATE rebuild_signals SET report_id = 21 WHERE id = 8;")).Throws<SqliteException>();
        await Assert.That(async () => await context.Database.ExecuteSqlRawAsync(
            "DELETE FROM rebuild_links WHERE id = 7;")).Throws<SqliteException>();
        await Assert.That(async () => await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO rebuild_signals (id, tenant_id, report_id, legacy_link_id, payload) VALUES (9, 10, 20, 99, 'orphan');"))
            .Throws<SqliteException>();
        await using var check = context.Database.GetDbConnection().CreateCommand();
        check.CommandText = "PRAGMA foreign_key_check;";
        await using var violations = await check.ExecuteReaderAsync();
        await Assert.That(await violations.ReadAsync()).IsFalse();
    }

    private static async Task<long> ReadScalar(ExploreDbContext context, string sql)
    {
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Init_resources_enforce_current_constraints_and_keep_evidence_through_rebuild(bool rebuild)
    {
        await using var context = CreateContext();
        await CreateResourceFixture(context);
        if (rebuild)
        {
            IModel target = context.GetService<IDesignTimeModel>().Model;
            var commands = context.GetService<IMigrationsSqlGenerator>()
                .Generate([RelativeOrderCorrection(target)], target);
            await Assert.That(commands.Any(command => command.CommandText.Contains(
                "CREATE TABLE \"ef_temp_ie_event_resources\"", StringComparison.Ordinal))).IsTrue();
            await ExecuteCommands(context, commands);
        }

        await Assert.That(await ReadScalar(context, "PRAGMA foreign_keys;")).IsEqualTo(1L);
        await Assert.That(await ReadScalar(context, """
            SELECT COUNT(*) FROM ie_event_resources AS r
            JOIN ie_event_resource_moderation_quarantines AS q
              ON q.tenant_id = r.tenant_id AND q.event_id = r.event_id AND q.event_resource_id = r.id
            WHERE r.title = 'retained resource' AND r.moderation_quarantine_count = 1
              AND r.material_version_id = '00000000-0000-0000-0000-000000000004'
              AND q.material_version_id = r.material_version_id
              AND q.effect_id = '00000000-0000-0000-0000-000000000006' AND q.binding_ordinal = 2
              AND r.availability_start_anchor_id = 1 AND r.availability_end_anchor_id = 1
              AND r.availability_start_offset_ticks = 10 AND r.availability_end_offset_ticks = 20;
            """)).IsEqualTo(1L);
        await RejectSqliteWrite(context, "UPDATE ie_event_resources SET availability_end_offset_ticks = 10;",
            275, RelativeOrder);
        await RejectSqliteWrite(context, """
            UPDATE ie_event_resources SET material_version_id = '00000000-0000-0000-0000-000000000000';
            """, 275, "ck_event_resources_material");
        await RejectSqliteWrite(context, "UPDATE ie_event_resources SET material_version_id = NULL;",
            275, "ck_event_resources_quarantine");
        await RejectSqliteWrite(context, "UPDATE ie_event_resources SET moderation_quarantine_count = -1;",
            275, "ck_event_resources_quarantine");
        await RejectSqliteWrite(context, """
            UPDATE ie_event_resource_moderation_quarantines
            SET material_version_id = '00000000-0000-0000-0000-000000000000';
            """, 275, "ck_event_resource_quarantines_material");
        await RejectSqliteWrite(context, """
            UPDATE ie_event_resource_moderation_quarantines
            SET tenant_id = '00000000-0000-0000-0000-000000000007';
            """, 787, "FOREIGN KEY");
        await RejectSqliteWrite(context, """
            UPDATE ie_event_resource_moderation_quarantines
            SET event_id = '00000000-0000-0000-0000-000000000008';
            """, 787, "FOREIGN KEY");
        await RejectSqliteWrite(context, """
            UPDATE ie_event_resource_moderation_quarantines
            SET release_id = '00000000-0000-0000-0000-000000000010';
            """, 787, "FOREIGN KEY");
        await Assert.That(await ReadScalar(context, "SELECT COUNT(*) FROM pragma_foreign_key_check;")).IsEqualTo(0L);
    }

    [Test]
    public async Task Unexpected_resource_column_is_rejected_before_rebuild_changes_rows_or_foreign_key_state()
    {
        await using var context = CreateContext();
        await CreateResourceFixture(context);
        await context.Database.ExecuteSqlRawAsync("""
            ALTER TABLE ie_event_resources ADD COLUMN unrecognized_evidence TEXT;
            UPDATE ie_event_resources SET unrecognized_evidence = 'must not be lost';
            """);
        IModel target = context.GetService<IDesignTimeModel>().Model;
        var commands = context.GetService<IMigrationsSqlGenerator>()
            .Generate([RelativeOrderCorrection(target)], target);
        await RejectSqliteWrite(() => ExecuteCommands(context, commands), 275, "ck_sqlite_merged_resource_history");

        await Assert.That(await ReadScalar(context, "PRAGMA foreign_keys;")).IsEqualTo(1L);
        await Assert.That(await ReadScalar(context, """
            SELECT COUNT(*) FROM sqlite_schema WHERE type = 'table' AND name = 'ef_temp_ie_event_resources';
            """)).IsEqualTo(0L);
        await Assert.That(await ReadScalar(context, """
            SELECT COUNT(*) FROM ie_event_resources
            WHERE unrecognized_evidence = 'must not be lost' AND moderation_quarantine_count = 1
              AND material_version_id = '00000000-0000-0000-0000-000000000004';
            """)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Partial_or_unknown_resource_operations_fail_before_SQL_is_returned(bool partial)
    {
        using var context = CreateContext();
        IModel target = context.GetService<IDesignTimeModel>().Model;
        MigrationOperation[] operations = partial
            ? NativeMaterialOperations(target).Skip(1).ToArray()
            : [RelativeOrderCorrection(target), new RenameColumnOperation
                { Table = Resources, Name = "title", NewName = "unexpected_title" }];

        await Assert.That(() => Generate(context, operations, target))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Missing_rebuild_target_is_rejected_instead_of_falling_back_to_the_current_model()
    {
        using var context = CreateContext();
        var correction = RelativeOrderCorrection(context.GetService<IDesignTimeModel>().Model);

        await Assert.That(() => context.GetService<IMigrationsSqlGenerator>().Generate([correction], null))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Unrelated_SQL_does_not_require_a_resource_target_or_emit_a_schema_preflight()
    {
        using var context = CreateContext();
        string script = string.Join('\n', context.GetService<IMigrationsSqlGenerator>()
            .Generate([new SqlOperation { Sql = "SELECT 1;" }]).Select(command => command.CommandText));

        await Assert.That(script.Trim()).IsEqualTo("SELECT 1;");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Repeated_resource_rebuild_generation_is_stable_and_does_not_mutate_the_target(bool addMaterial)
    {
        using var context = CreateContext();
        IModel target = context.GetService<IDesignTimeModel>().Model;
        var entity = target.FindEntityType(typeof(EventResource).FullName!)!;
        MigrationOperation[] operations = addMaterial ? NativeMaterialOperations(target) : [RelativeOrderCorrection(target)];
        string targetChecks = string.Join('\n', entity.GetCheckConstraints().Select(check => $"{check.Name}: {check.Sql}"));
        string first = Generate(context, operations, target);

        await Assert.That(Generate(context, operations, target)).IsEqualTo(first);
        await Assert.That(first).Contains("CREATE TABLE \"ef_temp_ie_event_resources\"");
        await Assert.That(string.Join('\n', entity.GetCheckConstraints().Select(check => $"{check.Name}: {check.Sql}")))
            .IsEqualTo(targetChecks);
    }

    private static ExploreDbContext CreateContext()
    {
        using var provider = ExploreDbContextModelProviderTests.CreateContext("Sqlite");
        var options = TestDbContextOptions.Create((DbContextOptions<ExploreDbContext>)provider.GetService<IDbContextOptions>());
        options.UseSqlite(provider.Database.GetConnectionString(),
            sqlite => sqlite.MigrationsAssembly("Explore.Persistence.Migrations.Sqlite"));
        options.ReplaceService<IMigrationsSqlGenerator, ConfigurableSqliteMigrationsSqlGenerator>();
        return new ExploreDbContext(options.Options);
    }

    private static async Task CreateResourceFixture(ExploreDbContext context)
    {
        IMigrationsAssembly assembly = context.GetService<IMigrationsAssembly>();
        var init = assembly.CreateMigration(
            assembly.Migrations.Single(entry => entry.Key.EndsWith("_Init", StringComparison.Ordinal)).Value,
            context.Database.ProviderName!);
        var tables = init.UpOperations.OfType<CreateTableOperation>().ToArray();
        var quarantines = tables.Single(table => table.Name == Quarantines);
        // The full Init defers the release FK to break a dependency cycle. This fixture already has its principal key.
        quarantines.ForeignKeys.Add(init.UpOperations.OfType<AddForeignKeyOperation>()
            .Single(key => key.Table == Quarantines));
        // Use the generated DDL for the tables under test; supply only the principal keys they reference.
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync("""
            PRAGMA foreign_keys = ON;
            CREATE TABLE ie_tenants (id TEXT PRIMARY KEY);
            CREATE TABLE ie_events (tenant_id TEXT NOT NULL, id TEXT NOT NULL, PRIMARY KEY (tenant_id, id));
            CREATE TABLE ie_event_sessions (tenant_id TEXT, event_id TEXT, id TEXT, PRIMARY KEY (tenant_id, event_id, id));
            CREATE TABLE ie_storage_objects (tenant_id TEXT, id TEXT, PRIMARY KEY (tenant_id, id));
            CREATE TABLE ie_event_resource_delivery_types (id INTEGER PRIMARY KEY);
            CREATE TABLE ie_event_resource_kinds (id INTEGER PRIMARY KEY);
            CREATE TABLE ie_event_resource_quarantine_releases (tenant_id TEXT, id TEXT, PRIMARY KEY (tenant_id, id));
            INSERT INTO ie_tenants VALUES ('00000000-0000-0000-0000-000000000001'), ('00000000-0000-0000-0000-000000000007');
            INSERT INTO ie_events VALUES
                ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002'),
                ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000008');
            INSERT INTO ie_event_resource_delivery_types VALUES (1);
            INSERT INTO ie_event_resource_kinds VALUES (1);
            """);
        await ExecuteCommands(context, context.GetService<IMigrationsSqlGenerator>().Generate(
            [tables.Single(table => table.Name == Resources), quarantines],
            context.GetService<IDesignTimeModel>().Model));
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO ie_event_resources (id, tenant_id, event_id, session_scope_id, event_resource_kind_id,
                event_resource_delivery_type_id, publication_state_id, disclosure_mode_id, title, sort_order,
                material_version_id, moderation_quarantine_count, availability_start_anchor_id, availability_start_offset_ticks,
                availability_end_anchor_id, availability_end_offset_ticks, created_at, concurrency_stamp)
            VALUES ('00000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-000000000001',
                '00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000002',
                1, 1, 1, 1, 'retained resource', 0, '00000000-0000-0000-0000-000000000004', 1,
                1, 10, 1, 20, '2026-11-30', '00000000-0000-0000-0000-000000000009');
            INSERT INTO ie_event_resource_moderation_quarantines
                (id, tenant_id, event_id, event_resource_id, material_version_id, effect_id, binding_ordinal, applied_at)
            VALUES ('00000000-0000-0000-0000-000000000005', '00000000-0000-0000-0000-000000000001',
                '00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000003',
                '00000000-0000-0000-0000-000000000004', '00000000-0000-0000-0000-000000000006', 2, '2026-11-30');
            """);
    }

    private static MigrationOperation[] NativeMaterialOperations(IModel target) =>
    [
        new AddColumnOperation
        {
            Table = Resources, Name = "material_version_id", ClrType = typeof(Guid), ColumnType = "TEXT",
            IsNullable = true
        },
        new AddColumnOperation
        {
            Table = Resources, Name = "moderation_quarantine_count", ClrType = typeof(int), ColumnType = "INTEGER",
            DefaultValue = 0
        },
        ResourceCheck(target, "ck_event_resources_material"),
        ResourceCheck(target, "ck_event_resources_quarantine")
    ];

    private static AddCheckConstraintOperation RelativeOrderCorrection(IModel target) => ResourceCheck(target, RelativeOrder);

    private static AddCheckConstraintOperation ResourceCheck(IModel target, string name) => new()
    {
        Name = name,
        Table = Resources,
        Sql = target.GetRelationalModel().FindTable(Resources, null)!.CheckConstraints
            .Single(check => check.Name == name).Sql
    };

    private static string Generate(ExploreDbContext context, IReadOnlyList<MigrationOperation> operations, IModel model) =>
        string.Join('\n', context.GetService<IMigrationsSqlGenerator>().Generate(operations, model)
            .Select(command => command.CommandText));

    private static async Task ExecuteCommands(ExploreDbContext context, IReadOnlyList<MigrationCommand> commands)
    {
        foreach (MigrationCommand command in commands)
            await context.Database.ExecuteSqlRawAsync(command.CommandText);
    }

    private static Task RejectSqliteWrite(ExploreDbContext context, string sql, int code, string constraint) =>
        RejectSqliteWrite(() => context.Database.ExecuteSqlRawAsync(sql), code, constraint);

    private static async Task RejectSqliteWrite(Func<Task> execute, int code, string constraint)
    {
        try
        {
            await execute();
        }
        catch (SqliteException rejection)
        {
            await Assert.That(rejection.SqliteExtendedErrorCode).IsEqualTo(code);
            await Assert.That(rejection.Message).Contains(constraint);
            return;
        }
        throw new InvalidOperationException($"Expected SQLite to reject the write: {constraint}.");
    }
}
