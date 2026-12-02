using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Explore.Application.Features.Tenants.Handlers.Commands;
using Explore.Application.Features.Tenants.Requests.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Application.UnitTests.Operations;

public sealed class TenantRetirementOwnerSelectionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MissingRetirementOwnerRejectsBeforeAmbientAuthorizationSourcesCanBeAcquired(bool unavailable)
    {
        var policy = new OperationAuthorizationTests.Policy(AuthorizationDecision.Deny(
            AuthorizationProviderMetadata.Cerbos,
            unavailable ? AuthorizationDecisionReasonCodes.ProviderUnavailable
                : AuthorizationDecisionReasonCodes.Denied));
        var services = OperationCompositionTests.Services(
            typeof(DeleteTenantCommand), typeof(DeleteTenantCommandHandler));
        services.AddSingleton<IAuthorizationProvider>(policy);
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        await using var request = provider.CreateAsyncScope();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            request.ServiceProvider.GetRequiredService<ICommandHandler<DeleteTenantCommand, bool>>()
                .ExecuteAsync(new DeleteTenantCommand { Id = Guid.CreateVersion7() }, CancellationToken.None));

        await Assert.That(failure!.Message.Contains(
            typeof(IPolicyMutationExecutionScopeFactory).FullName!, StringComparison.Ordinal)).IsTrue();
        await Assert.That(policy.Observed).IsNull();
    }
}
