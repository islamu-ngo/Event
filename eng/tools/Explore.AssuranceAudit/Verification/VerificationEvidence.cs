using System.Text.Json;

namespace Explore.AssuranceAudit.Verification;

// Independently reviewed TUnit 1.63 / MTP 2.3.3 projections. Discovery and TRX use
// different identifier spaces. Never derive one expectation from the current run.
internal sealed record VerificationEvidence(string Discovery, string Results)
{
    internal bool Confirms(int stage, int minimum, string? digest, int? executed) => stage switch
    {
        0 => executed is null,
        1 => executed is null && digest == Discovery,
        2 => executed == minimum && minimum > 0 && digest is { Length: 64 } && digest.All(char.IsAsciiHexDigit),
        _ => false
    };

    internal static VerificationEvidence For(Selection selection) => selection.Class switch
    {
        "EventLifecycleTests" => new(
            "9669e657a5ed99d3b2d1f052a8805ba074d1d0bedb7b7fc526d2ef43c36b0f3e",
            "a7824843a3f87ae3f604cce9c5ef8551bd2c4e4ce4a77abab520e2f14706259f"),
        "EventLifecycleReadinessEvaluatorTests" => new(
            "b18d0313cc71ab6df75280d05f975f0666e09728eb7bef35d7f042b286cb1678",
            "642ff771882960a60b2526272b3f5c10b65effc61873c0392abb6ea8d8959ce6"),
        "ExternalApiKeyIssuanceReceiptTests" => new(
            "baf51221777163ae96da17dca358d30331c70b9ecc06d33ed7dc9cc6ff3ca6d8",
            "124831db979afa4020b46c2becf1af780c8f5699b0df7467852988facbc7a48c"),
        "ExternalApiKeyIssuanceAuthorityTests" => new(
            "12eb0ebbde1b9c549e9faec76ba54c7a759b1c9bbec604fcb538ef7e82727c8a",
            "ec3b5d23924aa34f843684b7609fd9590000ec7644950b0aac2079ae13f5daab"),
        _ => throw new InvalidDataException()
    };

    internal bool Matches(Selection selection, byte[] output)
    {
        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1) return false;
        var rows = new SortedSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var test in root.GetProperty("tests").EnumerateArray())
        {
            var type = test.GetProperty("type");
            string? uid = test.GetProperty("uid").GetString();
            if (string.IsNullOrEmpty(uid) || !ids.Add(uid)
                || type.GetProperty("typeName").GetString() != selection.Class
                || type.GetProperty("assemblyFullName").GetString()?.Split(',')[0] != selection.Assembly)
                return false;
            rows.Add($"{uid}|{type.GetProperty("namespace")}.{selection.Class}.{type.GetProperty("methodName")}\n");
        }
        return rows.Count == selection.Minimum && VerificationInputs.Digest(string.Concat(rows)) == Discovery;
    }

    internal string Inspect(Selection selection, string directory, DateTimeOffset start, DateTimeOffset end,
        out string? digest)
    {
        digest = null;
        var path = Path.Combine(directory, "result.trx");
        if (VerificationInputs.Tree(directory, buildInputs: false)
            .Where(file => file.EndsWith(".trx", StringComparison.OrdinalIgnoreCase)).ToArray() is not [var report]
            || report != path || new FileInfo(path).Length is <= 0 or > 4_194_304) return "incomplete";
        using var stream = File.OpenRead(path);
        digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
        stream.Position = 0;
        return TrxEvidenceReader.ReadFrozen(stream, Path.GetFullPath(selection.Binary), Results, selection.Minimum, start, end);
    }
}
