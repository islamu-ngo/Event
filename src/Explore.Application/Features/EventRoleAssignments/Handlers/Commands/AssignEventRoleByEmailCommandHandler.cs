using Explore.Application.Authorization;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Features.EventRoleAssignments.Requests.Commands;
using Explore.Application.Responses;

namespace Explore.Application.Features.EventRoleAssignments.Handlers.Commands;

public sealed class AssignEventRoleByEmailCommandHandler(
    IHumanEventTeamAssignmentOwner assignRoleHandler,
    IAdminContext identity,
    IMachinePrincipalAccessor machine,
    ITenantContext tenant,
    IAuthorizationProvider authorization,
    TimeProvider clock)
    : EventRoleAssignmentCommandHandlerBase(identity, machine, tenant, authorization, clock),
      ICommandHandler<AssignEventRoleByEmailCommand, BaseCommandResponse<Guid>>
{
    public async Task<BaseCommandResponse<Guid>> ExecuteAsync(
        AssignEventRoleByEmailCommand command,
        CancellationToken cancellationToken = default)
    {
        await RequireActorAsync(command.TenantId, command.EventId, AuthorizationActions.Events.ManageTeam, cancellationToken);
        if (string.IsNullOrWhiteSpace(command.TargetUserEmail))
            return Failure("Target user email is required.", "target_user_email_required");

        return await assignRoleHandler.ExecuteByEmailAsync(command, cancellationToken);
    }
}
