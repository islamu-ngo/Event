using System.Collections.Immutable;
using System.Security.Claims;
using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.Moderation.Handlers.Commands;
using Explore.Application.Features.Moderation.Policy;
using Explore.Application.Features.Moderation.Requests.Commands;
using Explore.Application.Services.Moderation;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Infrastructure.Identity;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using ISLAMU.Moderation.Domain;
using ISLAMU.Moderation.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Event.Persistence.IntegrationTests.Moderation;

public sealed partial class ModerationQualificationWriterTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

    internal sealed partial class SourceDatabase : IAsyncDisposable, ITenantContext
    {
        private readonly TestDatabase _database;
        public ModerationNoticePrivacyFixture Privacy { get; private set; } = null!;

        private SourceDatabase(TestDatabase database)
        {
            _database = database;
            _database.Time.SetUtcNow(Now);
            Instance = AuthorityScope.Instance(
                AuthorityScope.Solution(AuthorityScope.TrustDomain(Guid.CreateVersion7()), Guid.CreateVersion7()),
                Guid.CreateVersion7());
            Scope = AuthorityScope.Tenant(Instance, TenantId);
            CaseScope = Scope;
        }

        public Guid TenantId { get; } = Guid.CreateVersion7();
        public Guid HostId { get; } = Guid.CreateVersion7();
        public Guid EpochId { get; } = Guid.CreateVersion7();
        public Guid AdministratorId { get; } = Guid.CreateVersion7();
        public Guid UrgencyAssessorId { get; } = Guid.CreateVersion7();
        public Guid ReviewerId { get; } = Guid.CreateVersion7();
        public Guid SubjectId { get; } = Guid.CreateVersion7();
        public AuthorityScope Instance { get; }
        public AuthorityScope Scope { get; }
        public AuthorityScope CaseScope { get; private set; }
        public ModerationCapabilityRegistry Inventory { get; } =
            ModerationCapabilityRegistry.Parse(ModerationCapabilityRegistry.ReadInventory());
        public TimeSpan ReviewerLifetime { get; set; } = TimeSpan.FromHours(1);
        public TimeSpan UrgencyLifetime { get; set; } = TimeSpan.FromHours(1);
        public TimeSpan ApprovedReviewerLifetime { get; set; } = TimeSpan.FromHours(1);
        public TimeSpan ApprovedUrgencyLifetime { get; set; } = TimeSpan.FromHours(1);
        public bool GovernanceAvailable { get; set; } = true;
        public bool GovernanceOwnerAvailable { get; set; } = true;
        public Guid ProceduralSourceId { get; } = Guid.CreateVersion7();
        public Guid ProceduralApprovalId { get; } = Guid.CreateVersion7();
        public Guid CaseId { get; private set; }
        public bool FlushBeforeUnavailable { get; set; }
        public bool PartialFlushObserved { get; set; }
        public bool ExpireGovernanceAfterSave { get; set; }
        public TimeProvider Clock => _database.Time;

        public DateTimeOffset EvaluationTime
        {
            get => _database.Time.GetUtcNow();
            set => _database.Time.AdjustTime(value);
        }
        public IEnumerable<IModerationConsumerRuntimeSource> ConsumerRuntimeSources { get; set; } = [];
        public Action? QualificationSaved { get; set; }
        public Guid PartialEvidenceId { get; } = Guid.CreateVersion7();

        internal async Task<ExploreDbContext> CreateOtherTenantContextAsync()
        {
            var id = Guid.CreateVersion7();
            await new TenantBuilder().WithId(id).WithFullName("Other tenant").WithSlug($"other-{id:N}").SaveAsync(_database);
            return await _database.CreateTenantContextAsync(id);
        }

        public ExploreDbContext Context(IInterceptor? interceptor = null) =>
            _database.CreateTenantContext(TenantId, interceptor is null
                ? [new ExpireGovernanceOnSave(this)]
                : [new ExpireGovernanceOnSave(this), interceptor]);

        public ExploreDbContext Context<TStrategyFactory>(IInterceptor interceptor)
            where TStrategyFactory : class, IExecutionStrategyFactory =>
            _database.CreateTenantContext<TStrategyFactory>(TenantId, new ExpireGovernanceOnSave(this), interceptor);

        public static async Task<SourceDatabase> CreateAsync()
        {
            var database = new SourceDatabase(await PersistenceTestDatabases.CloneAsync());
            try
            {
                database.Privacy = await ModerationNoticePrivacyFixture.CreateAsync();
                await database.SeedAsync();
                return database;
            }
            catch
            {
                await database.DisposeAsync();
                throw;
            }
        }

        private async Task SeedAsync()
        {
            await new TenantBuilder().WithId(TenantId).WithFullName("Qualification source tenant")
                .WithSlug($"source-{TenantId:N}").SaveAsync(_database);
            await using var context = Context();
            var role = await context.Roles.SingleAsync(row =>
                row.RoleScopeId == (int)RoleScopeEnum.Platform && row.MasterCode == "platform.admin");
            foreach (var id in new[] { AdministratorId, UrgencyAssessorId, ReviewerId, SubjectId })
            {
                var user = await new UserBuilder().WithId(id).WithName("Source", "Witness")
                    .WithEmail($"{id:N}@example.invalid").SaveAsync(_database);
                context.Users.Attach(user);
                if (id != SubjectId)
                    context.PlatformUserRoles.Add(new PlatformUserRole
                    {
                        Id = Guid.CreateVersion7(),
                        UserId = id,
                        User = user,
                        RoleId = role.Id,
                        Role = role
                    });
                context.TenantUsers.Add(new TenantUser
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = TenantId,
                    Tenant = null!,
                    UserId = id,
                    User = user,
                    StatusId = (int)TenantUserStatusEnum.Active
                });
            }
            var principal = new ServicePrincipal
            {
                Id = Guid.CreateVersion7(),
                Code = $"maintenance-{TenantId:N}",
                DisplayName = "Source maintenance"
            };
            context.ServicePrincipals.Add(principal);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var identity = Identity(context, AdministratorId, false);
            var setup = await new EstablishModerationAuthoritySourcesCommandHandler(
                new ModerationAuthoritySourceRepository(context, identity.Admin, identity.Machine))
                .ExecuteAsync(new EstablishModerationAuthoritySourcesCommand
                {
                    HostBindingId = HostId,
                    TrustDomainId = Instance.TrustDomainId,
                    SolutionId = Instance.Parent!.Id,
                    InstanceId = Instance.Id,
                    MaintenanceServicePrincipalId = principal.Id,
                    TenantId = TenantId,
                    EpochId = EpochId
                });
            if (!setup.IsSuccess)
                throw new InvalidOperationException("The real native authority fixture did not install.");
        }

        public OpenModerationCaseSource OpenCase(AuthorityScope? target = null)
        {
            CaseId = Guid.CreateVersion7();
            CaseScope = target ?? Scope;
            return new()
            {
                OperationId = Guid.CreateVersion7(),
                Target = CaseScope,
                ExpectedQualificationRevision = 1,
                CaseId = CaseId,
                SubjectKind = ModerationSubjectKind.Human,
                SubjectId = SubjectId,
                OccurrenceId = Guid.CreateVersion7()
            };
        }

        public ModerationPolicyPublicationRequest Publication(
            long generation, ModerationReferenceProfileId referenceProfile = ModerationReferenceProfileId.CFG06)
        {
            var reference = ModerationReferenceCatalogue.GetProfile(referenceProfile);
            var response = reference.Responses[0];
            ModerationRuleReference Rule(string code) => ModerationRuleReference.Create(Scope.Id, code, 1);
            var classification = Rule("native-source-class");
            var reason = Rule("native-source-reason");
            var profile = new ModerationPolicyProfileDefinition(Guid.CreateVersion7(), Rule("native-source-witness"), reason,
                reference.Id, reference.Revision, response.Grade, [ModerationScopeKind.Tenant],
                [ModerationSubjectKind.Human], reference.Effects.ToImmutableArray(), reference.Bundle,
                reference.ProtectionPurpose, [], new(response.Timing.Kind, TimeSpan.FromHours(1)),
                response.RequiredApprovals, 6, ModerationReferenceRecognition.Never);
            var proposed = new ModerationPolicyProposedState(Guid.CreateVersion7(), 0, Guid.CreateVersion7(), Scope,
                ModerationReferenceCatalogue.Revision, Inventory.Revision, Inventory.Fingerprint,
                ModerationPolicyRequestedState.Draft, [ModerationNativeMode.Embedded],
                [new(classification, "Native source classification.", reference.Ground, reference.Basis)],
                [new(reason, "Current source authority and protected response.", classification)], [profile], [profile.Rule]);
            return new(Guid.CreateVersion7(), HostId, EpochId, generation,
                ModerationPolicyPublicationProjection.WriterGeneration, null, proposed);
        }

        public async Task<ModerationPolicyPublicationResult> PublishAsync(
            Guid actor, ModerationPolicyPublicationRequest request)
        {
            await using var context = Context();
            var identity = Identity(context, actor, false);
            return await new ModerationPolicyPublicationRepository(
                context, identity.Admin, identity.Machine, Inventory, null, new FakeTimeProvider(Now)).PublishAsync(request);
        }

        private static (AdminContext Admin, MachinePrincipalAccessor Machine) Identity(
            ExploreDbContext context, Guid userId, bool machineCaller)
        {
            var http = new HttpContextAccessor
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, "platform.admin")],
                        "source-witness"))
                }
            };
            var admin = new AdminContext(http, new AdministrativeAuthorityRepository(new SecurityTestSupport.AdministrativeAuthorityTestFactory(context)),
                new OrganizationMemberRepository(context),
                new GroupMemberRepository(context), new ExternalLoginAuthenticationRepository(new SecurityTestSupport.AdministrativeAuthorityTestFactory(context), null), NullLogger<AdminContext>.Instance);
            var machine = new MachinePrincipalAccessor(http);
            if (machineCaller)
                machine.SetPrincipal(new ApiKeyPrincipalContext(Guid.CreateVersion7().ToString(), context.TenantFilterTenantId,
                    ExternalApiKeyOwnerType.User, userId, []));
            return (admin, machine);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (Privacy is not null) await Privacy.DisposeAsync();
            }
            finally
            {
                await _database.DisposeAsync();
            }
        }
    }

    private sealed class ExpireGovernanceOnSave(SourceDatabase database) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<ModerationQualificationMutationReceipt>().Any())
                database.QualificationSaved?.Invoke();
            if (database.ExpireGovernanceAfterSave
                && eventData.Context!.ChangeTracker.Entries<ModerationQualificationMutationReceipt>().Any())
                database.EvaluationTime = Now.AddHours(1);
            return ValueTask.FromResult(result);
        }
    }
}
