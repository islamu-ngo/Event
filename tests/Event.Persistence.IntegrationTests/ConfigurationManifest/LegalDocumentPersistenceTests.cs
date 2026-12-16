namespace Event.Persistence.IntegrationTests.ConfigurationManifest;

using Event.Persistence.IntegrationTests.Fixtures;
using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Domain;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Services;
using Explore.Application.Features.ConfigurationManifest.LegalDocuments;
using Explore.Application.Features.LegalDocuments.Handlers.Queries;
using Explore.Application.Features.LegalDocuments.Requests.Queries;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Explore.Domain.ValueObjects;

public sealed class LegalDocumentPersistenceTests
{
    private static readonly DateTime OccurredAt =
        new(2026, 8, 30, 12, 0, 0, DateTimeKind.Utc);

    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task Model_MapsAggregateGraphWithoutAcceptanceFacts()
    {
        await using ExploreDbContext context = CreateModelContext(
            PrimaryDatabaseProvider.Sqlite);
        IModel model = context.GetService<IDesignTimeModel>().Model;
        Type[] entityTypes =
        [
            typeof(LegalDocument),
            typeof(LegalDocumentVersion),
            typeof(LegalDocumentLocalizedSource),
            typeof(LegalDocumentPublication)
        ];

        foreach (Type entityType in entityTypes)
            await Assert.That(model.FindEntityType(entityType)).IsNotNull();

        string[] forbiddenProperties =
        [
            "AcceptedAt",
            "AcceptedBy",
            "AcceptanceHistory",
            "AcceptanceRecordId",
            "UserId",
            "SubjectId"
        ];
        foreach (Type entityType in entityTypes)
        {
            IEntityType mapped = model.FindEntityType(entityType)!;
            await Assert.That(mapped.GetProperties()
                    .Select(property => property.Name)
                    .Intersect(forbiddenProperties, StringComparer.Ordinal))
                .IsEmpty();
        }
    }

    [Test]
    public async Task Sqlite_RoundTripPreservesPublishedEvidenceAndLocalizedSource()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        var tenant = await new TenantBuilder().SaveAsync(database);
        await using var context = await database.CreateTenantContextAsync(tenant.Id);
        LegalDocument document = PublishedTenantDocument(tenant.Id);
        context.Set<LegalDocument>().Add(document);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        LegalDocument persisted = await context.Set<LegalDocument>()
            .AsNoTracking()
            .Include(candidate => candidate.Versions)
                .ThenInclude(version => version.Sources)
            .Include(candidate => candidate.Publications)
            .SingleAsync(candidate => candidate.Id == document.Id);

        await Assert.That(persisted.State)
            .IsEqualTo(LegalDocumentLifecycleState.Published);
        await Assert.That(persisted.Versions).HasSingleItem();
        await Assert.That(persisted.Versions[0].Sources).HasSingleItem();
        await Assert.That(persisted.Versions[0].Sources[0].LanguageTag)
            .IsEqualTo("en");
        await Assert.That(persisted.Publications).HasSingleItem();
        await Assert.That(persisted.Publications[0].ContentDigest)
            .IsEqualTo(persisted.Versions[0].ContentDigest);
    }

    [Test]
    public async Task RepositoryContract_ReturnsDomainEntitiesAndRequiresExplicitTarget()
    {
        Type applicationContract = typeof(ILegalDocumentRepository);
        await Assert.That(applicationContract.IsAssignableFrom(typeof(LegalDocumentRepository))).IsTrue();
        foreach (var method in applicationContract.GetMethods())
        {
            Type expectedReturn = method.Name switch
            {
                nameof(ILegalDocumentRepository.CaptureConfigurationImportTransaction) => typeof(Guid),
                nameof(ILegalDocumentRepository.AddAsync)
                    or nameof(ILegalDocumentRepository.SaveImportedAsync)
                    or nameof(ILegalDocumentRepository.FlushConfigurationImportInCurrentTransactionAsync) => typeof(Task),
                nameof(ILegalDocumentRepository.GetForConfigurationExportAsync)
                    or nameof(ILegalDocumentRepository.GetForInstanceConfigurationExportAsync) => typeof(Task<IReadOnlyList<LegalDocument>>),
                _ => typeof(Task<LegalDocument>)
            };
            await Assert.That(method.ReturnType).IsEqualTo(expectedReturn).Because(method.Name);
        }

        Type[] byKind = [typeof(LegalDocumentScope), typeof(Guid?), typeof(LegalDocumentKind), typeof(CancellationToken)];
        Type[] byId = [typeof(Guid), typeof(LegalDocumentScope), typeof(Guid?), typeof(CancellationToken)];
        await Assert.That(applicationContract.GetMethod(nameof(ILegalDocumentRepository.GetForUpdateAsync), byKind)).IsNotNull();
        await Assert.That(applicationContract.GetMethod(nameof(ILegalDocumentRepository.GetByIdForUpdateAsync), byId)).IsNotNull();
        await Assert.That(applicationContract.GetMethod(nameof(ILegalDocumentRepository.GetPublishedAsync), byKind)).IsNotNull();
        await Assert.That(applicationContract.GetMethod(nameof(ILegalDocumentRepository.AddAsync), [typeof(LegalDocument), typeof(CancellationToken)])).IsNotNull();
    }

    [Test]
    public async Task Repository_TargetCoordinatesPreventCrossTenantReads()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        Guid firstTenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        Guid secondTenantId = (await new TenantBuilder().SaveAsync(database)).Id;
        await using var firstContext = await database.CreateTenantContextAsync(firstTenantId);
        await using var secondContext = await database.CreateTenantContextAsync(secondTenantId);
        var firstRepository = new LegalDocumentRepository(firstContext);
        var secondRepository = new LegalDocumentRepository(secondContext);
        LegalDocument first = PublishedTenantDocument(firstTenantId);
        LegalDocument second = PublishedTenantDocument(secondTenantId);
        await firstRepository.AddAsync(first, CancellationToken.None);
        await firstContext.SaveChangesAsync();
        await secondRepository.AddAsync(second, CancellationToken.None);
        await secondContext.SaveChangesAsync();
        firstContext.ChangeTracker.Clear();
        secondContext.ChangeTracker.Clear();

        LegalDocument? firstRead = await firstRepository.GetPublishedAsync(
            LegalDocumentScope.Tenant,
            firstTenantId,
            LegalDocumentKind.TenantTerms,
            CancellationToken.None);
        LegalDocument? crossTenantRead = await secondRepository.GetByIdForUpdateAsync(
            first.Id,
            LegalDocumentScope.Tenant,
            secondTenantId,
            CancellationToken.None);

        await Assert.That(firstRead?.Id).IsEqualTo(first.Id);
        await Assert.That(crossTenantRead).IsNull();
    }

    [Test]
    public async Task PublicQuery_ComposesPersistedPublicationWithTargetIdentity()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        await using var context = await database.CreateGlobalContextAsync();
        var repository = new LegalDocumentRepository(context);
        LegalDocument document = PublishedInstanceDocument();
        await repository.AddAsync(document, CancellationToken.None);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        InstanceOperatorIdentity identity = InstanceOperatorIdentity.Create(
            new InstanceOperatorIdentityOptions
            {
                OperatorId = Guid.CreateVersion7(),
                PublicName = "Community Operator",
                LegalName = "Operator & Community",
                IsOfficialInstance = false,
                OfficialOrigin = "https://example.test",
                OperatorKindCode = TenantDirectoryOperatorKinds.RegisteredOrganization,
                JurisdictionCountryCode = "BE",
                RegistrationIdentifier = "registry-reference",
                PublicContactEmail = "public@example.test",
                WebsiteUrl = "https://example.test",
                LegalNoticeUrl = "https://example.test/legal",
                TermsUrl = "https://example.test/terms",
                PrivacyUrl = "https://example.test/privacy"
            });
        var handler = new GetPublicLegalDocumentQueryHandler(
            repository,
            new LegalDocumentRenderingService(),
            new FixedTenantContext(Guid.CreateVersion7()),
            new UnexpectedTenantIdentityEvaluator(),
            new FixedInstanceIdentityEvaluator(identity),
            new Explore.Application.Services.TenantLifecycleAccessService(
                new TenantRepository(context),
                NSubstitute.Substitute.For<Explore.Application.Contracts.Identity.IAdminContext>(),
                new TestInstanceBootstrapStateReader(new InstanceBootstrapStateRepository(context)),
                NSubstitute.Substitute.For<ITenantLookupSource>()));

        PublicLegalDocumentQueryResult result = await handler.QueryAsync(
            new GetPublicLegalDocumentQuery("terms-of-service", "en"),
            CancellationToken.None);

        await Assert.That(result.IsAvailable).IsTrue();
        await Assert.That(result.Document?.OwnerRoleCode)
            .IsEqualTo("instance_operator");
        await Assert.That(result.Document?.RenderedHtml)
            .Contains("Operator &amp; Community");
        await Assert.That(result.Document?.RenderedHtml)
            .DoesNotContain("instance-identity:v1");
    }

    [Test]
    [Arguments(PrimaryDatabaseProvider.PostgreSql)]
    [Arguments(PrimaryDatabaseProvider.Sqlite)]
    [Arguments(PrimaryDatabaseProvider.SqlServer)]
    [Arguments(PrimaryDatabaseProvider.MariaDb)]
    [Arguments(PrimaryDatabaseProvider.MySql)]
    public async Task ProviderModel_ContainsLegalTablesAndHasNoPendingChanges(
        PrimaryDatabaseProvider provider)
    {
        await using ExploreDbContext context = CreateModelContext(provider);
        IModel model = context.GetService<IDesignTimeModel>().Model;
        string prefix = provider is PrimaryDatabaseProvider.PostgreSql
            or PrimaryDatabaseProvider.SqlServer
            ? string.Empty
            : "ie_";

        await Assert.That(context.Database.HasPendingModelChanges()).IsFalse();
        await Assert.That(model.FindEntityType(typeof(LegalDocument))!.GetTableName())
            .IsEqualTo($"{prefix}legal_documents");
        await Assert.That(model.FindEntityType(typeof(LegalDocumentVersion))!.GetTableName())
            .IsEqualTo($"{prefix}legal_document_versions");
        await Assert.That(model.FindEntityType(typeof(LegalDocumentLocalizedSource))!.GetTableName())
            .IsEqualTo($"{prefix}legal_document_localized_sources");
        await Assert.That(model.FindEntityType(typeof(LegalDocumentPublication))!.GetTableName())
            .IsEqualTo($"{prefix}legal_document_publications");
    }

    private static LegalDocument PublishedTenantDocument(Guid tenantId)
    {
        var document = LegalDocument.CreateDraft(
            LegalDocumentScope.Tenant,
            tenantId,
            LegalDocumentKind.TenantTerms,
            LegalDocumentAudience.Public,
            [
                LegalDocumentLocalizedSource.Create(
                    "en",
                    "Policy",
                    "Portable summary",
                    "# Policy\n\nRepository-native source.")
            ],
            LegalDocumentTemplateProvenance.Create(
                "template.policy",
                "1.0.0",
                LegalDocumentTemplateSourceKind.ProjectOwned,
                "ISLAMU-Internal",
                "project-reviewed"),
            "target-tenant-identity:v1",
            requiresFreshAcceptance: true,
            OccurredAt);
        document.SubmitForReview(OccurredAt.AddMinutes(1));
        document.Approve(
            Guid.CreateVersion7(),
            "review-evidence:test",
            OccurredAt.AddMinutes(2));
        document.Schedule(
            OccurredAt.AddMinutes(4),
            OccurredAt.AddMinutes(3));
        document.Publish(OccurredAt.AddMinutes(4));
        return document;
    }

    private static LegalDocument PublishedInstanceDocument()
    {
        var document = LegalDocument.CreateDraft(
            LegalDocumentScope.Instance,
            tenantId: null,
            LegalDocumentKind.TermsOfService,
            LegalDocumentAudience.Public,
            [
                LegalDocumentLocalizedSource.Create(
                    "en",
                    "Published Terms",
                    "Reviewed public terms.",
                    "# Terms\n\nAccountable operator: {{accountable_identity}}.")
            ],
            templateProvenance: null,
            "instance-identity:v1",
            requiresFreshAcceptance: false,
            OccurredAt);
        document.SubmitForReview(OccurredAt.AddMinutes(1));
        document.Approve(
            Guid.CreateVersion7(),
            "review-evidence:test",
            OccurredAt.AddMinutes(2));
        document.Schedule(
            OccurredAt.AddMinutes(4),
            OccurredAt.AddMinutes(3));
        document.Publish(OccurredAt.AddMinutes(4));
        return document;
    }

    private static ExploreDbContext CreateModelContext(
        PrimaryDatabaseProvider provider)
    {
        var optionsBuilder = TestDbContextOptions.Create<ExploreDbContext>();
        PrimaryDatabaseProviderComposition.ConfigureApplication(
            optionsBuilder,
            CreateOptions(provider));
        return new ExploreDbContext(optionsBuilder.Options);
    }

    private static PrimaryDatabaseConnectionOptions CreateOptions(
        PrimaryDatabaseProvider provider)
    {
        if (provider == PrimaryDatabaseProvider.Sqlite)
        {
            return new PrimaryDatabaseConnectionOptions
            {
                Role = PrimaryDatabaseRole.Migrator,
                Provider = provider,
                Database = Path.Combine(
                    Path.GetTempPath(),
                    $"legal-document-model-{Guid.CreateVersion7():N}.db")
            };
        }

        return new PrimaryDatabaseConnectionOptions
        {
            Role = PrimaryDatabaseRole.Migrator,
            Provider = provider,
            Host = "localhost",
            Database = "legal_document_model",
            Username = $"legal_model_{Guid.CreateVersion7():N}",
            Password = Guid.NewGuid().ToString("N"),
            TlsMode = PrimaryDatabaseTlsMode.Prefer,
            ServerFlavor = provider switch
            {
                PrimaryDatabaseProvider.MariaDb => PrimaryDatabaseServerFlavor.MariaDb,
                PrimaryDatabaseProvider.MySql => PrimaryDatabaseServerFlavor.MySql,
                _ => null
            },
            ServerVersion = provider switch
            {
                PrimaryDatabaseProvider.MariaDb => new Version(11, 4),
                PrimaryDatabaseProvider.MySql => new Version(8, 4),
                _ => null
            }
        };
    }

    private sealed class FixedTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
    }

    private sealed class UnexpectedTenantIdentityEvaluator :
        ITenantDirectoryOperatorReadinessEvaluator
    {
        public Task<TenantDirectoryOperatorReadinessAssessment> EvaluateAsync(
            Guid tenantId,
            TenantDirectoryOperatorIdentityCapability capability,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException(
                "Instance legal composition must not resolve tenant identity.");
    }

    private sealed class FixedInstanceIdentityEvaluator(InstanceOperatorIdentity identity) :
        IInstanceOperatorIdentityReadinessEvaluator
    {
        public Task<InstanceOperatorIdentityReadinessAssessment> EvaluateAsync(
            InstanceOperatorIdentityCapability capability,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new InstanceOperatorIdentityReadinessAssessment(
                true,
                null,
                [],
                identity,
                Guid.CreateVersion7()));
    }
}
