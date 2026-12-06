using System.Security.Cryptography;
using CarpaNet.OAuth;
using CarpaNet.OAuth.Crypto;
using Explore.Atproto.Transport;

namespace Explore.Infrastructure.Services.Federation;

internal sealed class InfrastructureAtprotoKeyRing(AtprotoSigningKeySet keys)
{
    public bool IsReady => ActiveKeyId is not null;
    public string? ActiveKeyId => keys.ActiveKeyId;
    public IReadOnlyList<string> KeyIds => keys.KeyIds;
    public bool HasKey(string keyId) => keys.HasKey(keyId);

    public static InfrastructureAtprotoKeyRing Parse(string? serialized) => new(AtprotoSigningKeySet.Parse(serialized));

    public DPoPKeyPair CreateKey(string keyId)
    {
        var key = keys.ExportParameters(keyId, includePrivateKey: true);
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

    public ECDsa CreateEcdsaKey(string keyId, bool includePrivateKey)
    {
        var key = keys.ExportParameters(keyId, includePrivateKey);
        try
        {
            return ECDsa.Create(key);
        }
        finally
        {
            if (includePrivateKey)
                CryptographicOperations.ZeroMemory(key.D);
        }
    }
}
