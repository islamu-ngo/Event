using System.Data;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Infrastructure;
using Explore.Domain.Enums;
using Explore.Persistence.Database.ProviderPrimitives;
using Explore.Persistence.Schema;
using Explore.Persistence.Security;
using Explore.Persistence.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Explore.Persistence.Database;

/// <summary>One signed request and one tenant. Only standalone tag commands open a separate writer.</summary>
internal sealed class EventTagMutationSession(
    ExploreDbContext context,
    EventTagMutationDatabase database,
    ICurrentUserService currentUser,
    IHttpContextAccessor requestAccessor,
    IHumanAuthenticationLifetimeObserver lifetimeObserver)
{
    private readonly DbContextId _contextId = context.ContextId;
    private readonly RelationalConnectionIdentity _connection = RelationalConnectionIdentity.Capture(context);
    private readonly Guid? _tenantId = context.TenantFilterTenantId;
    private readonly Guid? _authenticatedUserId = currentUser.UserId;
    private readonly HttpContext? _originalRequest = requestAccessor.HttpContext;
    private readonly System.Security.Claims.ClaimsPrincipal? _originalPrincipal = requestAccessor.HttpContext?.User;
    private HumanAuthenticationLifetime? _validatedLifetime;
    private ExploreDbContext? _writer;

    internal ExploreDbContext Writer
    {
        get
        {
            RequireOriginalRequest();
            return _writer ?? throw new UnauthorizedAccessException("event_tag_mutation_scope_required");
        }
    }

    internal async Task<TResult> ReadAsync<TResult>(
        Func<ExploreDbContext, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken)
    {
        await RequireValidCredentialAsync(cancellationToken);
        if (_writer is not null)
            return await read(Writer, cancellationToken);

        // The authorization enricher needs the persisted parent before entering a command.
        await using var reader = database.Open(context);
        await using var transaction = await reader.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        await RequireMembershipAsync(reader, cancellationToken);
        var result = await read(reader, cancellationToken);
        await RequireValidCredentialAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task RequireMembershipAsync(ExploreDbContext writer, CancellationToken cancellationToken)
    {
        await PostgresEventTagPermissions.RequireReadyAsync(writer, database.Enrollment, cancellationToken);
        bool activeMember = await writer.TenantUsers.AsNoTracking().AnyAsync(membership =>
            membership.TenantId == _tenantId && membership.UserId == _authenticatedUserId
            && membership.StatusId == (int)TenantUserStatusEnum.Active && !membership.IsDeleted, cancellationToken);
        if (!activeMember)
            throw new UnauthorizedAccessException("event_tag_active_membership_required");
    }

    private async ValueTask RequireValidCredentialAsync(CancellationToken cancellationToken)
    {
        var principal = RequireOriginalRequest();
        var observed = await lifetimeObserver.ObserveAsync(principal, cancellationToken);
        if (observed is null || (_validatedLifetime is not null && !ReferenceEquals(observed, _validatedLifetime)))
            throw new UnauthorizedAccessException("event_tag_invalid_credential");
        _validatedLifetime = observed;
        RequireOriginalRequest();
    }

    private System.Security.Claims.ClaimsPrincipal RequireOriginalRequest()
    {
        context.RequireBoundTenantLease();
        if (_originalPrincipal is null || !ReferenceEquals(requestAccessor.HttpContext, _originalRequest)
            || !ReferenceEquals(_originalRequest?.User, _originalPrincipal))
            throw new UnauthorizedAccessException("event_tag_original_credential_required");
        if (!context.Database.IsNpgsql() || context.IsTenantFilterBypassed || context.IsConfigurationInstanceImportOwner
            || context.ContextId != _contextId || !_connection.Matches(context)
            || _tenantId is null || _tenantId == Guid.Empty || context.TenantFilterTenantId != _tenantId
            || !currentUser.IsAuthenticated || _authenticatedUserId is null || _authenticatedUserId == Guid.Empty || currentUser.UserId != _authenticatedUserId
            || context.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null)
            throw new UnauthorizedAccessException("event_tag_original_owner_required");
        return _originalPrincipal;
    }

    internal async Task<T> ExecuteMutationAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        await RequireValidCredentialAsync(cancellationToken);
        if (_writer is not null)
            throw new InvalidOperationException("event_tag_nested_mutation");
        await using var writer = database.Open(context);
        return await writer.ExecuteWithDisclosureGatesAsync(async transactionToken =>
        {
            await using var transaction = await writer.Database.BeginTransactionAsync(IsolationLevel.Serializable, transactionToken);
            writer.CurrentUserService = currentUser;
            await RequireMembershipAsync(writer, transactionToken);
            _writer = writer;
            try
            {
                await RequireValidCredentialAsync(transactionToken);
                var result = await operation(transactionToken);
                await writer.FlushDisclosureAsync(transactionToken);
                await RequireValidCredentialAsync(transactionToken);
                HumanSecuritySourceGate.RequireCurrent(writer);
                EventDiscoveryEnrollmentGate.RequireCurrent(writer);
                if (!ReferenceEquals(transaction, writer.Database.CurrentTransaction))
                    throw new UnauthorizedAccessException("event_tag_transaction_substitution");
                // A failed commit may already have reached PostgreSQL. Never replay a mutation.
                await transaction.CommitAsync(transactionToken);
                return result;
            }
            finally
            {
                _writer = null;
            }
        }, cancellationToken);
    }
}
