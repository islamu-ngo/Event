using Explore.Application.Authentication;

namespace Explore.Application.Contracts.Services;

/// <summary>Protects verified AT Protocol enrollment and joins participation to its original transaction.</summary>
public interface IAtprotoParticipationMutationFactory
{
    Task<T> ExecuteEnrollmentAsync<T>(Func<CancellationToken, Task<T>> enrollment,
        CancellationToken cancellationToken);

    Task<IAtprotoParticipationMutation> AcquireAsync(ProviderAccountKey account, Guid userId,
        Guid externalLoginId, Guid tenantId, CancellationToken cancellationToken);
}

public interface IAtprotoParticipationMutation
{
    Task FenceActorAsync(Guid actorId, CancellationToken cancellationToken);
    Task RecordMembershipAsync(Guid memberId, CancellationToken cancellationToken);
    Task EnsureCurrentAsync(CancellationToken cancellationToken);
}
