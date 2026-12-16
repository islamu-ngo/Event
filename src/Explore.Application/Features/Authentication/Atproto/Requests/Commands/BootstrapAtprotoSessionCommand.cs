using Explore.Application.Contracts.Operations;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Domain.ValueObjects;

namespace Explore.Application.Features.Authentication.Atproto.Requests.Commands;

public sealed record BootstrapAtprotoSessionCommand : ICommand<AtprotoSessionBootstrapResult>
{
    public BootstrapAtprotoSessionCommand(
        AtprotoDid ExpectedDid,
        string ExpectedPdsUri,
        string OAuthClientKeyId,
        AtprotoSubjectClassification Classification,
        ReadOnlyMemory<byte> OAuthSessionPayload,
        Guid? TargetActorId = null,
        Guid? ExpectedTargetActorConcurrencyStamp = null)
    {
        this.ExpectedDid = ExpectedDid;
        this.ExpectedPdsUri = ExpectedPdsUri;
        this.OAuthClientKeyId = OAuthClientKeyId;
        this.Classification = Classification;
        this.OAuthSessionPayload = OAuthSessionPayload.ToArray();
        this.TargetActorId = TargetActorId;
        this.ExpectedTargetActorConcurrencyStamp = ExpectedTargetActorConcurrencyStamp;
    }

    public AtprotoDid ExpectedDid { get; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal System.Security.Claims.ClaimsPrincipal? BridgePrincipal { get; init; }
    internal Guid? RequiredPendingSetupId { get; init; }
    public string ExpectedPdsUri { get; }
    public string OAuthClientKeyId { get; }
    public AtprotoSubjectClassification Classification { get; }
    public ReadOnlyMemory<byte> OAuthSessionPayload { get; }
    public Guid? TargetActorId { get; }
    public Guid? ExpectedTargetActorConcurrencyStamp { get; }
}
