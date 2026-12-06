using System.Security.Cryptography;
using CarpaNet.OAuth;
using CarpaNet.OAuth.Crypto;
using Explore.Atproto.Transport;
using Microsoft.Extensions.Options;

namespace Explore.Blazor.Services.Auth;

public sealed class AtprotoClientKeyProvider(IOptions<AtprotoClientKeyOptions> configuredOptions)
{
    public const string ConfigurationKey = "Atproto:OAuthClientPrivateJwks";

    private readonly AtprotoSigningKeySet _keys = AtprotoSigningKeySet.Parse(configuredOptions.Value.OAuthClientPrivateJwks);

    public bool IsReady => FailureCode is null;
    public string? ActiveKeyId => _keys.ActiveKeyId;
    public string? FailureCode => _keys.FailureCode;
    public bool HasKey(string keyId) => _keys.HasKey(keyId);
    public ECDsa CreateActiveSigningKey() => CreateSigningKey(ActiveKeyId ?? string.Empty);

    public DPoPKeyPair CreateCarpaSigningKey(string keyId)
    {
        var key = _keys.ExportParameters(keyId, includePrivateKey: true);
        try
        {
            return DPoPKeyPair.Import(new JsonWebKey
            {
                Kty = "EC",
                Crv = "P-256",
                Use = "sig",
                Alg = "ES256",
                Kid = keyId,
                X = AtprotoSigningKeySet.Encode(key.Q.X!),
                Y = AtprotoSigningKeySet.Encode(key.Q.Y!),
                D = AtprotoSigningKeySet.Encode(key.D!)
            });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key.D);
        }
    }

    public ECDsa CreateSigningKey(string keyId)
    {
        var key = _keys.ExportParameters(keyId, includePrivateKey: true);
        try
        {
            return ECDsa.Create(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key.D);
        }
    }

    public IReadOnlyList<AtprotoPublicJsonWebKey> GetPublicKeys() =>
        _keys.KeyIds.Select(id =>
        {
            var point = _keys.ExportParameters(id, includePrivateKey: false).Q;
            return new AtprotoPublicJsonWebKey(
                "EC", "P-256", AtprotoSigningKeySet.Encode(point.X!), AtprotoSigningKeySet.Encode(point.Y!), id, "sig", "ES256");
        }).ToArray();
}

public sealed record AtprotoPublicJsonWebKey(string Kty, string Crv, string X, string Y, string Kid, string Use, string Alg);

public sealed class AtprotoClientKeyOptions
{
    public string? OAuthClientPrivateJwks { get; set; }
}
