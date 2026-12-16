using System.Data.Common;
using System.Security.Claims;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.PrivacyErasure;
using Explore.Application.DTOs.TenantUserRoleGrant;
using Explore.Application.Exceptions;
using Explore.Application.Features.TenantUserRoleGrants.Handlers.Commands;
using Explore.Application.Features.TenantUserRoleGrants.Requests.Commands;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Infrastructure.Identity;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using SourceDatabase = Event.Persistence.IntegrationTests.Moderation.ModerationQualificationWriterTests.SourceDatabase;

namespace Event.Persistence.IntegrationTests.Moderation;

public sealed class TenantUserRoleGrantMutationBoundaryTests
{
    [Test]
    public async Task Grant_and_revoke_advance_qualification_only_with_successful_role_changes()
    {
        await using var database = await SourceDatabase.CreateAsync();
        await SeedAdministratorAsync(database);
        await using var context = database.Context();
        var repository = new TenantUserRoleGrantRepository(context);

        async Task<BaseCommandResponse<Guid>> Create(CreateTenantUserRoleGrantCommand request)
        {
            await using var session = Session(database, context, database.AdministratorId);
            await session.InitializeAsync();
            var handler = new CreateTenantUserRoleGrantCommandHandler(repository,
                new TenantUserRepository(context), new RoleRepository(context), database, session.Boundary, session.Preparation);
            return await handler.ExecuteAsync(request, CancellationToken.None);
        }

        async Task<bool> Revoke(RevokeTenantUserRoleGrantCommand request)
        {
            await using var session = Session(database, context, database.AdministratorId);
            await session.InitializeAsync();
            var handler = new RevokeTenantUserRoleGrantCommandHandler(repository, session.Boundary, session.Preparation);
            return await handler.ExecuteAsync(request, CancellationToken.None);
        }

        var target = await context.TenantUsers.AsNoTracking().SingleAsync(row => row.UserId == database.SubjectId);
        context.ChangeTracker.Clear();
        var command = new CreateTenantUserRoleGrantCommand
        {
            TenantId = database.TenantId,
            TenantUserRoleGrantDto = new() { TenantUserId = target.Id, RoleId = (int)RoleEnum.TenantModerator }
        };
        var before = await RevisionAsync(context);
        var result = await Create(command);
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before + 1);
        var grant = await context.TenantUserRoleGrants.AsNoTracking().SingleAsync(row => row.RoleId == (int)RoleEnum.TenantModerator);
        await Assert.That(grant.GrantedBy).IsEqualTo(database.AdministratorId);
        context.ChangeTracker.Clear();
        await Assert.That((await Create(command)).IsSuccess).IsFalse();
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before + 1);
        context.ChangeTracker.Clear();
        var removal = new RevokeTenantUserRoleGrantCommand { Id = grant.Id, TenantId = database.TenantId };
        await Assert.That(await Revoke(removal)).IsTrue();
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before + 2);
        context.ChangeTracker.Clear();
        await Assert.That(await Revoke(removal)).IsFalse();
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before + 2);
    }

    [Test]
    [Arguments("provider")]
    [Arguments("member")]
    [Arguments("foreign-target")]
    public async Task Native_boundary_does_not_borrow_provider_or_target_authority(string denial)
    {
        await using var database = await SourceDatabase.CreateAsync();
        await SeedAdministratorAsync(database);
        await using var context = database.Context();
        await using var session = Session(database, context,
            denial == "member" ? database.SubjectId : database.AdministratorId, denial != "provider");
        await session.InitializeAsync();
        var membership = await context.TenantUsers.AsNoTracking().SingleAsync(row => row.UserId == database.SubjectId);
        var before = await RevisionAsync(context);
        var invoked = false;
        await Assert.That(async () => await session.Boundary.ExecuteCreateAsync(database.TenantId,
            denial == "foreign-target" ? Guid.CreateVersion7() : membership.Id, (int)RoleEnum.TenantModerator,
            (_, _) => { invoked = true; return Task.FromResult(BaseCommandResponse.Success(Guid.CreateVersion7())); },
            CancellationToken.None)).Throws<AuthorizationException>();
        await Assert.That(invoked).IsFalse();
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before);
        await Assert.That(await context.TenantUserRoleGrants.CountAsync()).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_changed_caller_before_commit_rolls_back_role_and_qualification_together(bool colocated)
    {
        await using var database = await SourceDatabase.CreateAsync();
        await SeedAdministratorAsync(database);
        await using var context = database.Context();
        await using var privacy = colocated ? ModerationNoticePrivacyFixture.ReuseColocated(context) : null;
        await using var session = Session(database, context, database.AdministratorId,
            privacy: privacy?.Authority(context, database.Clock));
        await session.InitializeAsync();
        var membership = await context.TenantUsers.AsNoTracking().SingleAsync(row => row.UserId == database.SubjectId);
        var before = await RevisionAsync(context);
        bool? privacyOwnedCommit = null;
        await Assert.That(async () => await session.Boundary.ExecuteCreateAsync(database.TenantId,
            membership.Id, (int)RoleEnum.TenantModerator, async (actor, token) =>
            {
                privacyOwnedCommit = context.IdentityFenceOwnsTransaction;
                var grant = Grant(database, membership.Id, (int)RoleEnum.TenantModerator, actor);
                context.TenantUserRoleGrants.Add(grant);
                await context.SaveChangesAsync(token);
                session.Http.HttpContext!.User = Principal(database.SubjectId);
                return BaseCommandResponse.Success(grant.Id);
            }, CancellationToken.None)).Throws<AuthorizationException>();
        await Assert.That(privacyOwnedCommit).IsEqualTo(colocated);
        await Assert.That(await context.TenantUserRoleGrants.CountAsync()).IsEqualTo(1);
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before);
        await Assert.That(context.Database.CurrentTransaction).IsNull();
    }

    [Test]
    public async Task An_authorized_self_revocation_commits_but_cannot_authorize_a_later_write()
    {
        await using var database = await SourceDatabase.CreateAsync();
        var ownGrant = await SeedAdministratorAsync(database);
        await using var context = database.Context();

        async Task<bool> Revoke()
        {
            await using var session = Session(database, context, database.AdministratorId);
            await session.InitializeAsync();
            var handler = new RevokeTenantUserRoleGrantCommandHandler(new TenantUserRoleGrantRepository(context),
                session.Boundary, session.Preparation);
            return await handler.ExecuteAsync(new() { Id = ownGrant, TenantId = database.TenantId }, CancellationToken.None);
        }

        var before = await RevisionAsync(context);
        await Assert.That(await Revoke()).IsTrue();
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before + 1);
        context.ChangeTracker.Clear();
        await Assert.That(async () => await Revoke()).Throws<AuthorizationException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Retained_erasure_blocks_new_authority_even_before_primary_cleanup(bool erasedActor)
    {
        await using var database = await SourceDatabase.CreateAsync();
        await SeedAdministratorAsync(database);
        await using var context = database.Context();
        await database.Privacy.Authority(context, database.Clock).AppendAsync(PrivacyErasureRequest.Create(
            Guid.CreateVersion7(), PrivacyErasureSubjectKind.User,
            erasedActor ? database.AdministratorId : database.SubjectId,
            PrivacyErasureReasonCode.SubjectErasureRequest, 1));
        await using var session = Session(database, context, database.AdministratorId);
        await session.InitializeAsync();
        var membership = await context.TenantUsers.AsNoTracking().SingleAsync(row => row.UserId == database.SubjectId);
        var before = await RevisionAsync(context);
        var invoked = false;
        await Assert.That(async () => await session.Boundary.ExecuteCreateAsync(database.TenantId, membership.Id,
            (int)RoleEnum.TenantModerator, (_, _) =>
            {
                invoked = true;
                return Task.FromResult(BaseCommandResponse.Success(Guid.CreateVersion7()));
            }, CancellationToken.None)).Throws<AuthorizationException>();
        await Assert.That(invoked).IsFalse();
        await Assert.That(await context.TenantUserRoleGrants.CountAsync()).IsEqualTo(1);
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before);
    }

    [Test]
    [Arguments("create", false, false, true)]
    [Arguments("create", true, false, true)]
    [Arguments("revoke", false, false, true)]
    [Arguments("revoke", true, false, true)]
    [Arguments("self-revoke", false, false, true)]
    [Arguments("self-revoke", true, false, true)]
    [Arguments("create", true, true, true)]
    [Arguments("self-revoke", true, true, true)]
    [Arguments("create", false, false, false)]
    [Arguments("self-revoke", false, false, false)]
    public async Task Ambiguous_commit_reconciles_success_or_requires_fresh_authority_after_rollback(
        string mutation, bool verify, bool rollBack, bool retry)
    {
        await using var database = await SourceDatabase.CreateAsync();
        var ownGrant = await SeedAdministratorAsync(database);
        Guid targetGrant;
        Guid membership;
        await using (var seed = database.Context())
        {
            membership = await seed.TenantUsers.Where(row => row.UserId == database.SubjectId).Select(row => row.Id).SingleAsync();
            var grant = Grant(database, membership, (int)RoleEnum.TenantModerator, database.AdministratorId);
            if (mutation == "revoke") { seed.Add(grant); await seed.SaveChangesAsync(); }
            targetGrant = mutation == "self-revoke" ? ownGrant : grant.Id;
        }
        var fault = new LostRoleCommit(verify, rollBack) { Armed = false };
        await using var baseline = database.Context();
        await using var context = retry
            ? database.Context<TenantUserRoleGrantMutationBoundaryTests.RoleCommitRetryFactory>(fault)
            : database.Context(fault);
        var before = await RevisionAsync(context);
        async Task ExecuteAsync(ExploreDbContext attempt)
        {
            await using var session = Session(database, attempt, database.AdministratorId);
            await session.InitializeAsync();
            fault.Armed = true;
            var repository = new TenantUserRoleGrantRepository(attempt);
            if (mutation == "create")
            {
                var handler = new CreateTenantUserRoleGrantCommandHandler(repository,
                    new TenantUserRepository(attempt), new RoleRepository(attempt), database, session.Boundary, session.Preparation);
                var result = await handler.ExecuteAsync(new()
                {
                    TenantId = database.TenantId,
                    TenantUserRoleGrantDto = new() { TenantUserId = membership, RoleId = (int)RoleEnum.TenantModerator }
                }, CancellationToken.None);
                await Assert.That(result.IsSuccess).IsTrue();
                await Assert.That(await attempt.TenantUserRoleGrants.CountAsync(row => row.Id == result.Id)).IsEqualTo(1);
                return;
            }
            var revoke = new RevokeTenantUserRoleGrantCommandHandler(repository, session.Boundary, session.Preparation);
            await Assert.That(await revoke.ExecuteAsync(new() { TenantId = database.TenantId, Id = targetGrant },
                CancellationToken.None)).IsTrue();
            await Assert.That(await attempt.TenantUserRoleGrants.Where(row => row.Id == targetGrant)
                .Select(row => row.RevokedBy).SingleAsync()).IsEqualTo(database.AdministratorId);
        }
        if (rollBack)
        {
            await Assert.ThrowsAsync<LostRoleCommitException>(() => ExecuteAsync(context));
            await Assert.That(await RevisionAsync(baseline)).IsEqualTo(before);
            await Assert.That(await baseline.TenantUserRoleGrants.CountAsync()).IsEqualTo(1);
            await Assert.That(await baseline.TenantUserRoleGrants.AnyAsync(row => row.RevokedAt != null)).IsFalse();
        }
        await ExecuteAsync(rollBack ? baseline : context);
        await Assert.That(fault.Injected).IsTrue();
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before + 1);
        await Assert.That(context.Database.CurrentTransaction).IsNull();
    }

    [Test]
    public async Task Non_retrying_rollback_preserves_failure_and_does_not_invent_success()
    {
        await using var database = await SourceDatabase.CreateAsync();
        await SeedAdministratorAsync(database);
        await using var baseline = database.Context();
        var fault = new LostRoleCommit(verify: false, rollBack: true) { Armed = false };
        await using var context = database.Context(fault);
        await using var session = Session(database, context, database.AdministratorId);
        await session.InitializeAsync();
        fault.Armed = true;
        var membership = await context.TenantUsers.AsNoTracking().Where(row => row.UserId == database.SubjectId)
            .Select(row => row.Id).SingleAsync();
        var grant = Grant(database, membership, (int)RoleEnum.TenantModerator, database.AdministratorId);
        var before = await RevisionAsync(context);
        await Assert.That(async () => await session.Boundary.ExecuteCreateAsync(database.TenantId, membership,
            grant.RoleId, async (_, token) =>
            {
                context.Add(grant);
                await context.SaveChangesAsync(token);
                return BaseCommandResponse.Success(grant.Id);
            }, CancellationToken.None)).Throws<LostRoleCommitException>();
        await Assert.That(fault.Injected).IsTrue();
        await Assert.That(await context.TenantUserRoleGrants.CountAsync(row => row.Id == grant.Id)).IsEqualTo(0);
        await Assert.That(await RevisionAsync(context)).IsEqualTo(before);
        await Assert.That(context.Database.CurrentTransaction).IsNull();
    }

    private static async Task<Guid> SeedAdministratorAsync(SourceDatabase database)
    {
        await using var context = database.Context();
        var membership = await context.TenantUsers.SingleAsync(row => row.UserId == database.AdministratorId);
        var grant = Grant(database, membership.Id, (int)RoleEnum.TenantAdmin, database.AdministratorId);
        context.TenantUserRoleGrants.Add(grant);
        await context.SaveChangesAsync();
        return grant.Id;
    }

    private static TenantUserRoleGrant Grant(SourceDatabase database, Guid membership, int role, Guid actor) => new()
    {
        Id = Guid.CreateVersion7(),
        TenantId = database.TenantId,
        Tenant = null!,
        TenantUserId = membership,
        TenantUser = null!,
        RoleId = role,
        Role = null!,
        RoleScopeId = (int)RoleScopeEnum.Tenant,
        GrantedAt = database.EvaluationTime.UtcDateTime,
        GrantedBy = actor
    };

    private static Task<long> RevisionAsync(ExploreDbContext context) => context.ModerationQualificationEpochs.AsNoTracking()
        .Select(row => row.Revision).SingleAsync();

    private static ClaimsPrincipal Principal(Guid actor) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, actor.ToString())], "tenant-role-witness"));

    private static MembershipRequest<TenantUserRoleGrantMutationBoundary> Session(
        SourceDatabase database, ExploreDbContext context, Guid actor, bool allowed = true,
        IPrivacyIdentityFenceAuthority? privacy = null)
    {
        var authority = privacy ?? database.Privacy.Authority(context, database.Clock);
        return new(context, authority, actor, new Provider(context, allowed), services =>
            new(context, authority, services.GetRequiredService<IUserContext>(), services.GetRequiredService<IAdminContext>(),
                services.GetRequiredService<IMachinePrincipalAccessor>(), services.GetRequiredService<IAuthorizationProvider>(),
                services.GetRequiredService<IHumanActionCommitFinalizer>()));
    }

    internal sealed class LostRoleCommitException(bool verify) : TimeoutException("Role commit acknowledgement lost.")
    {
        public bool Verify { get; } = verify;
    }

    internal sealed class LostRoleCommit(bool verify, bool rollBack) : DbTransactionInterceptor
    {
        public bool Armed { get; set; } = true;
        public bool Injected { get; private set; }
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Armed && rollBack && !Injected)
            {
                Injected = true;
                await transaction.RollbackAsync(cancellationToken);
                throw new LostRoleCommitException(verify);
            }
            return result;
        }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Armed && !Injected)
            {
                Injected = true;
                throw new LostRoleCommitException(verify);
            }
            return Task.CompletedTask;
        }
    }

    // Fault-only SQLite retry policy; the role, privacy and transaction owners remain real.
    internal sealed class RoleCommitRetryFactory(ExecutionStrategyDependencies dependencies) : IExecutionStrategyFactory
    {
        public IExecutionStrategy Create() => new RoleCommitRetry(dependencies);
    }

    private sealed class RoleCommitRetry(ExecutionStrategyDependencies dependencies) : ExecutionStrategy(dependencies, 2, TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) => exception is LostRoleCommitException;
        protected override bool ShouldVerifySuccessOn(Exception exception) => exception is LostRoleCommitException { Verify: true };
    }

    private sealed class Provider(ExploreDbContext context, bool allowed) : IAuthorizationProvider
    {
        public Task<AuthorizationDecision> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken = default)
        {
            if (context.Database.CurrentTransaction is not null)
                throw new InvalidOperationException("Provider calls must precede the protected database unit.");
            return Task.FromResult(allowed ? AuthorizationDecision.Allow(AuthorizationProviderMetadata.Local)
                : AuthorizationDecision.Deny(AuthorizationProviderMetadata.Local));
        }

        public async Task<IReadOnlyList<AuthorizationDecision>> AuthorizeBatchAsync(
            IReadOnlyList<AuthorizationRequest> requests, CancellationToken cancellationToken = default)
        {
            var decisions = new List<AuthorizationDecision>();
            foreach (var request in requests) decisions.Add(await AuthorizeAsync(request, cancellationToken));
            return decisions;
        }
    }
}
