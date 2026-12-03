using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Explore.Atproto.Transport;

/// <summary>Event's ES256 signing-key admission and rotation policy.</summary>
public sealed class AtprotoSigningKeySet
{
    private static readonly HashSet<string> KeyProperties = new(StringComparer.Ordinal)
        { "kty", "crv", "x", "y", "d", "kid", "use", "alg", "status" };

    private readonly Dictionary<string, ECParameters> _keys;

    private AtprotoSigningKeySet(Dictionary<string, ECParameters> keys, string? activeKeyId, string? failureCode)
    {
        _keys = keys;
        ActiveKeyId = activeKeyId;
        FailureCode = failureCode;
    }

    public string? ActiveKeyId { get; }
    public string? FailureCode { get; }
    public IReadOnlyList<string> KeyIds => _keys.Keys.Order(StringComparer.Ordinal).ToArray();
    public bool HasKey(string id) => !string.IsNullOrWhiteSpace(id) && _keys.ContainsKey(id);

    public ECParameters ExportParameters(string id, bool includePrivateKey)
    {
        if (!HasKey(id))
            throw new InvalidOperationException("ATProto signing key is unavailable.");
        var key = _keys[id];
        return new ECParameters
        {
            Curve = key.Curve,
            D = includePrivateKey ? key.D!.ToArray() : null,
            Q = new ECPoint { X = key.Q.X!.ToArray(), Y = key.Q.Y!.ToArray() }
        };
    }

    public static AtprotoSigningKeySet Parse(string? serialized)
    {
        if (string.IsNullOrWhiteSpace(serialized))
            return Refuse("missing_key_ring");
        if (Encoding.UTF8.GetByteCount(serialized) > 64 * 1024)
            return Refuse("invalid_key_ring");

        var keys = new Dictionary<string, ECParameters>(StringComparer.Ordinal);
        bool admitted = false;
        try
        {
            using var document = JsonDocument.Parse(serialized, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.EnumerateObject().Count() != 1
                || !root.TryGetProperty("keys", out var entries)
                || entries.ValueKind != JsonValueKind.Array
                || entries.GetArrayLength() is 0 or > 16)
                return Refuse("invalid_key_ring");

            string? activeId = null;
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    return Refuse("invalid_key_ring");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                if (entry.EnumerateObject().Any(property =>
                    !KeyProperties.Contains(property.Name) || !seen.Add(property.Name)))
                    return Refuse("invalid_key_ring");
                var id = ReadString(entry, "kid");
                var status = !seen.Contains("status") && entries.GetArrayLength() == 1
                    ? "active" : ReadString(entry, "status");
                if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || keys.ContainsKey(id)
                    || status is not ("active" or "retired")
                    || ReadString(entry, "kty") != "EC" || ReadString(entry, "crv") != "P-256"
                    || ReadString(entry, "use") != "sig" || ReadString(entry, "alg") != "ES256")
                    return Refuse("invalid_key_ring");
                if (status == "active" && activeId is not null)
                    return Refuse("invalid_active_key_count");

                var x = Decode(ReadString(entry, "x"));
                var y = Decode(ReadString(entry, "y"));
                var d = Decode(ReadString(entry, "d"));
                keys.Add(id, new ECParameters
                {
                    Curve = ECCurve.NamedCurves.nistP256,
                    D = d,
                    Q = new ECPoint { X = x, Y = y }
                });
                // Import the scalar independently and compare its derived public point.
                using var derived = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = d });
                var point = derived.ExportParameters(false).Q;
                if (!CryptographicOperations.FixedTimeEquals(x, point.X)
                    || !CryptographicOperations.FixedTimeEquals(y, point.Y))
                    return Refuse("invalid_key_ring");
                if (status == "active")
                    activeId = id;
            }

            if (activeId is null)
                return Refuse("invalid_active_key_count");
            admitted = true;
            return new(keys, activeId, null);
        }
        catch (Exception exception) when (exception is JsonException or CryptographicException or FormatException or ArgumentException)
        {
            return Refuse("invalid_key_ring");
        }
        finally
        {
            if (!admitted)
                foreach (var key in keys.Values)
                    CryptographicOperations.ZeroMemory(key.D);
        }
    }

    private static AtprotoSigningKeySet Refuse(string code) =>
        new(new Dictionary<string, ECParameters>(StringComparer.Ordinal), null, code);

    private static string ReadString(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? string.Empty : string.Empty;

    private static byte[] Decode(string value)
    {
        if (value.Length != 43 || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new FormatException();
        var decoded = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + "=");
        if (!string.Equals(Encode(decoded), value, StringComparison.Ordinal))
        {
            CryptographicOperations.ZeroMemory(decoded);
            throw new FormatException();
        }
        return decoded;
    }

    public static string Encode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
