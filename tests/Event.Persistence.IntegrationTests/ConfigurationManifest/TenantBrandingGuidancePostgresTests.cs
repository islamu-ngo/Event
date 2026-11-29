using Event.Persistence.IntegrationTests.Fixtures;
using Explore.Domain.Settings.Documents;
using Explore.Persistence;
using Explore.Persistence.Privacy.ErasureAuthority;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using TUnit.Core.Interfaces;

namespace Event.Persistence.IntegrationTests.ConfigurationManifest;

/// <summary>EVENT-6891: branding and guidance share storage while retaining tenant and document-key isolation.</summary>
[ClassDataSource<TenantBrandingGuidancePostgresFixture>(Shared = SharedType.PerClass)]
[NotInParallel("PersistenceDb")]
public sealed class TenantBrandingGuidancePostgresTests(TenantBrandingGuidancePostgresFixture fixture)
{
    [Test]
    public async Task ApprovedGuidanceRightsPreserveBrandingAndTenantIsolation()
    {
        var database = fixture.Database;
        await using var runtime = database.CreateRuntime(database.FirstTenant);
        await runtime.Database.OpenConnectionAsync();

        var branding = await PostgresTenantBrandingReadContract.ReadAsync(
            runtime, database.Enrollment, database.FirstTenant);
        await Assert.That(branding.Select(document => document.Id))
            .IsEquivalentTo([fixture.FirstBrandingId]);
        await Assert.That(branding.Single().DocumentKey).IsEqualTo(SettingsDocumentKeys.Tenant.Branding);

        var direct = await runtime.TenantSettingsDocuments.IgnoreQueryFilters().AsNoTracking()
            .Select(document => new { document.Id, document.DocumentKey }).ToArrayAsync();
        await Assert.That(direct.Select(document => document.Id))
            .IsEquivalentTo([fixture.FirstGuidanceId]);
        await Assert.That(direct.Single().DocumentKey).IsEqualTo(SettingsDocumentKeys.Tenant.LearningGuidance);
        await Assert.That(runtime.TenantFilterTenantId).IsEqualTo((Guid?)database.FirstTenant);
        await Assert.That(runtime.IsTenantFilterBypassed).IsFalse();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            PostgresTenantBrandingReadContract.ReadAsync(runtime, database.Enrollment, database.SecondTenant));

        await using var foreignRuntime = database.CreateRuntime(database.SecondTenant);
        await foreignRuntime.Database.OpenConnectionAsync();
        var foreignBranding = await PostgresTenantBrandingReadContract.ReadAsync(
            foreignRuntime, database.Enrollment, database.SecondTenant);
        await Assert.That(foreignBranding.Select(document => document.Id))
            .IsEquivalentTo([fixture.SecondBrandingId]);
        await Assert.That(await foreignRuntime.TenantSettingsDocuments.IgnoreQueryFilters().AsNoTracking()
            .Select(document => document.Id).ToArrayAsync()).IsEquivalentTo([fixture.SecondGuidanceId]);
    }

    [Test]
    public async Task WhollyAbsentGuidanceRetainsBrandingAdmission()
    {
        var database = fixture.Database;
        await using var migrator = database.CreateMigrator();
        var names = new HumanPrincipalSourceSql(migrator);
        try
        {
            await using (var transaction = await migrator.Database.BeginTransactionAsync())
            {
                await migrator.Database.ExecuteSqlRawAsync(RevokeDocumentColumnsSql(migrator));
                await migrator.Database.ExecuteSqlRawAsync(
                    $"DROP POLICY learning_guidance_runtime ON {names.Table(typeof(TenantSettingsDocument))}");
                await PostgresTenantBrandingReadContract.ApplyAsync(migrator, database.Enrollment);
                await transaction.CommitAsync();
            }

            await using var runtime = database.CreateRuntime(database.FirstTenant);
            await runtime.Database.OpenConnectionAsync();
            var branding = await PostgresTenantBrandingReadContract.ReadAsync(
                runtime, database.Enrollment, database.FirstTenant);
            await Assert.That(branding.Select(document => document.Id))
                .IsEquivalentTo([fixture.FirstBrandingId]);
            var denied = await Assert.ThrowsAsync<PostgresException>(() =>
                runtime.TenantSettingsDocuments.IgnoreQueryFilters().AsNoTracking()
                    .Select(document => document.Id).ToArrayAsync());
            await Assert.That(denied!.SqlState).IsEqualTo("42501");
        }
        finally
        {
            await PostgresLearningPermissions.ApplyAsync(migrator, database.Enrollment);
        }
    }

    [Test]
    [Arguments("extra-update-column")]
    [Arguments("grant-option")]
    [Arguments("partial-rights")]
    [Arguments("missing-policy")]
    [Arguments("broadened-policy")]
    [Arguments("public-column")]
    [Arguments("inherited-column")]
    [Arguments("all-column-rights-removed")]
    public async Task GuidanceDriftIsRejectedInTheOriginalTransactionAndRollbackRestoresAdmission(string mutation)
    {
        var database = fixture.Database;
        await using var migrator = database.CreateMigrator();
        await PostgresTenantBrandingReadContract.ApplyAsync(migrator, database.Enrollment);
        await using var transaction = await migrator.Database.BeginTransactionAsync();
        var names = new HumanPrincipalSourceSql(migrator);
        var identifiers = migrator.GetService<ISqlGenerationHelper>();
        string table = names.Table(typeof(TenantSettingsDocument));
        string runtime = identifiers.DelimitIdentifier(database.Enrollment.RuntimeLogin);
        string payload = names.Column(typeof(TenantSettingsDocument), nameof(TenantSettingsDocument.PayloadJson));
        string createdBy = names.Column(typeof(TenantSettingsDocument), nameof(TenantSettingsDocument.CreatedBy));
        string policy = identifiers.DelimitIdentifier("learning_guidance_runtime");
        string inherited = identifiers.DelimitIdentifier($"guidance_drift_{Guid.CreateVersion7():N}");
        string change = mutation switch
        {
            "extra-update-column" => $"GRANT UPDATE ({createdBy}) ON {table} TO {runtime}",
            "grant-option" => $"GRANT SELECT ({payload}) ON {table} TO {runtime} WITH GRANT OPTION",
            "partial-rights" => $"REVOKE INSERT ({payload}) ON {table} FROM {runtime}",
            "missing-policy" => $"DROP POLICY {policy} ON {table}",
            "broadened-policy" => $"ALTER POLICY {policy} ON {table} USING (true) WITH CHECK (true)",
            "public-column" => $"GRANT SELECT ({payload}) ON {table} TO PUBLIC",
            "inherited-column" => $"""
                CREATE ROLE {inherited} NOLOGIN NOINHERIT NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB NOREPLICATION;
                GRANT SELECT ({payload}) ON {table} TO {inherited};
                GRANT {inherited} TO {runtime} WITH INHERIT TRUE, SET FALSE, ADMIN FALSE
                """,
            "all-column-rights-removed" => RevokeDocumentColumnsSql(migrator),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        await migrator.Database.ExecuteSqlRawAsync(change);

        var rejected = await Assert.ThrowsAsync<PostgresException>(() =>
            PostgresTenantBrandingReadContract.ApplyAsync(migrator, database.Enrollment));
        await Assert.That(rejected!.SqlState).IsEqualTo("42501");
        await Assert.That(rejected.MessageText).IsEqualTo("tenant_branding_read_contract_drift");
        await Assert.That(migrator.Database.CurrentTransaction!.TransactionId)
            .IsEqualTo(transaction.TransactionId);

        await transaction.RollbackAsync();
        await PostgresTenantBrandingReadContract.ApplyAsync(migrator, database.Enrollment);
    }

    private string RevokeDocumentColumnsSql(ExploreDbContext context)
    {
        var names = new HumanPrincipalSourceSql(context);
        string columns = string.Join(',', context.Model.FindEntityType(typeof(TenantSettingsDocument))!
            .GetProperties().Select(property => names.Column(typeof(TenantSettingsDocument), property.Name)));
        string runtime = context.GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(fixture.Database.Enrollment.RuntimeLogin);
        return $"""
            REVOKE SELECT ({columns}), INSERT ({columns}), UPDATE ({columns})
            ON {names.Table(typeof(TenantSettingsDocument))} FROM {runtime}
            """;
    }
}

/// <summary>One disposable native database shared only by the focused branding/guidance regression class.</summary>
public sealed class TenantBrandingGuidancePostgresFixture : IAsyncInitializer, IAsyncDisposable
{
    internal DiscoveryMetadataEnrollmentPostgresFixture Database { get; } =
        new(Explore.Persistence.Database.PrimaryDatabaseRole.Runtime, $"branding_guidance_{Guid.CreateVersion7():N}");
    internal Guid FirstBrandingId { get; } = Guid.CreateVersion7();
    internal Guid SecondBrandingId { get; } = Guid.CreateVersion7();
    internal Guid FirstGuidanceId { get; } = Guid.CreateVersion7();
    internal Guid SecondGuidanceId { get; } = Guid.CreateVersion7();

    public async Task InitializeAsync()
    {
        await Database.InitializeAsync();
        await using var migrator = Database.CreateMigrator();
        string erasure = migrator.GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(PostgresSubjectPrivacyErasureContract.GlobalRole);
        // Supply the installer's inert storage recipient, without installing or exercising erasure workflows.
        await migrator.Database.ExecuteSqlRawAsync($"""
            CREATE ROLE {erasure} NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS
            """);
        await PostgresLearningPermissions.ApplyAsync(migrator, Database.Enrollment);
        var names = new HumanPrincipalSourceSql(migrator);
        string table = names.Table(typeof(TenantSettingsDocument));
        string columns = string.Join(',', new[]
        {
            nameof(TenantSettingsDocument.Id), nameof(TenantSettingsDocument.TenantId),
            nameof(TenantSettingsDocument.DocumentKey), nameof(TenantSettingsDocument.SchemaVersion),
            nameof(TenantSettingsDocument.DefaultsVersion), nameof(TenantSettingsDocument.PayloadJson),
            nameof(TenantSettingsDocument.ConcurrencyStamp), nameof(TenantSettingsDocument.CreatedAt)
        }.Select(property => names.Column(typeof(TenantSettingsDocument), property)));
        foreach (var row in new[]
        {
            (FirstBrandingId, Database.FirstTenant, SettingsDocumentKeys.Tenant.Branding),
            (SecondBrandingId, Database.SecondTenant, SettingsDocumentKeys.Tenant.Branding),
            (FirstGuidanceId, Database.FirstTenant, SettingsDocumentKeys.Tenant.LearningGuidance),
            (SecondGuidanceId, Database.SecondTenant, SettingsDocumentKeys.Tenant.LearningGuidance)
        })
        {
            await migrator.Database.ExecuteSqlRawAsync($"""
                INSERT INTO {table} ({columns})
                VALUES (@id, @tenant, @key, 1, @defaults, @payload, @stamp, @created)
                """,
                new NpgsqlParameter("id", row.Item1),
                new NpgsqlParameter("tenant", row.Item2),
                new NpgsqlParameter("key", row.Item3),
                new NpgsqlParameter("defaults", "learning-guidance:1"),
                new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = "{}" },
                new NpgsqlParameter("stamp", Guid.CreateVersion7()),
                new NpgsqlParameter("created", DateTime.UtcNow));
        }
        await PostgresTenantBrandingReadContract.ApplyAsync(migrator, Database.Enrollment);
    }

    public ValueTask DisposeAsync() => Database.DisposeAsync();
}
