namespace Event.Api.IntegrationTests.Features;

using Explore.API.Controllers;
using Event.Testing.Persistence;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.LegalDocuments;
using Explore.Application.Features.ConfigurationManifest.LegalDocuments;
using Explore.Application.Features.LegalDocuments.Handlers.Queries;
using Explore.Domain;
using Explore.Domain.ValueObjects;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

public sealed class LegalDocumentsControllerTests
{
    private static readonly DateTime OccurredAt =
        new(2026, 8, 30, 16, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task Get_PublishedInstanceDocumentReturnsRenderedRoleLabeledDto()
    {
        await using var clone = await PersistenceTestDatabases.CloneAsync();
        await using var database = await clone.CreateGlobalContextAsync();
        database.LegalDocuments.Add(PublishedDocument());
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        var controller = CreateController(database);

        ActionResult<PublicLegalDocumentDto> response =
            await controller.Get(
                "terms-of-service",
                CancellationToken.None);

        OkObjectResult ok = (OkObjectResult)response.Result!;
        PublicLegalDocumentDto document = (PublicLegalDocumentDto)ok.Value!;
        await Assert.That(ok.StatusCode).IsEqualTo(StatusCodes.Status200OK);
        await Assert.That(document.OwnerRoleCode).IsEqualTo("instance_operator");
        await Assert.That(document.RenderedHtml)
            .Contains("Operator &amp; Community");
        await Assert.That(document.RenderedHtml).DoesNotContain("{{");
    }

    [Test]
    public async Task Get_UnknownKindReturnsNonCacheableValueSafe404()
    {
        await using var clone = await PersistenceTestDatabases.CloneAsync();
        await using var database = await clone.CreateGlobalContextAsync();
        var controller = CreateController(database);

        ActionResult<PublicLegalDocumentDto> response =
            await controller.Get(
                "unknown-kind",
                CancellationToken.None);

        ObjectResult result = (ObjectResult)response.Result!;
        ProblemDetails problem = (ProblemDetails)result.Value!;
        await Assert.That(result.StatusCode).IsEqualTo(StatusCodes.Status404NotFound);
        await Assert.That(problem.Extensions["code"]?.ToString())
            .IsEqualTo("legal_document_not_found");
        await Assert.That(controller.Response.Headers.CacheControl.ToString())
            .IsEqualTo("no-store");
    }

    private static LegalDocumentsController CreateController(ExploreDbContext database) =>
        new(new GetPublicLegalDocumentQueryHandler(
            new LegalDocumentRepository(database),
            new LegalDocumentRenderingService(),
            new FixedTenantContext(Guid.CreateVersion7()),
            new UnexpectedTenantIdentityEvaluator(),
            new FixedInstanceIdentityEvaluator(InstanceIdentity()),
            Substitute.For<ITenantLifecycleAccessService>()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

    private static LegalDocument PublishedDocument()
    {
        LegalDocument document = LegalDocument.CreateDraft(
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
            "review:evidence",
            OccurredAt.AddMinutes(2));
        document.Schedule(
            OccurredAt.AddMinutes(4),
            OccurredAt.AddMinutes(3));
        document.Publish(OccurredAt.AddMinutes(4));
        return document;
    }

    private static InstanceOperatorIdentity InstanceIdentity() =>
        InstanceOperatorIdentity.Create(
            new InstanceOperatorIdentityOptions
            {
                OperatorId = Guid.CreateVersion7(),
                PublicName = "Community Operator",
                LegalName = "Operator & Community",
                OfficialOrigin = "https://example.test",
                OperatorKindCode =
                    TenantDirectoryOperatorKinds.RegisteredOrganization,
                JurisdictionCountryCode = "BE",
                PublicContactEmail = "public@example.test",
                WebsiteUrl = "https://example.test",
                LegalNoticeUrl = "https://example.test/legal",
                TermsUrl = "https://example.test/terms",
                PrivacyUrl = "https://example.test/privacy"
            });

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
                "Instance legal requests must not resolve tenant identity.");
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
