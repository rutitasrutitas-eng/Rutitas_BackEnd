using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;

namespace Rutitas.Infrastructure.Repositories;

// Laboratory boundary only. No HTTP, DI or real authorization adapter.
public enum VerifiedSyntheticState { Unknown, Unauthorized, Claimed, InProgress, ReplayReference, ResultUnavailable }
public sealed record VerifiedSyntheticAdmission(VerifiedSyntheticState State, SyntheticIntent? Metadata = null,
    Guid? Claim = null, string? ResultReference = null);

public sealed partial class IsolatedC08IntentLedger
{
    // actor/environment/authorized must be trusted server facts, not client flags.
    // DTO validation must precede this boundary. No business operation is executed here.
    public async Task<VerifiedSyntheticAdmission> AdmitOrRecoverSyntheticAsync(string? credential,
        string actor, string environment, bool authorized, string operation, string? resourceId, byte[]? body,
        Func<string, byte[]?> resolveKey, DateTimeOffset now, CancellationToken ct)
    {
        if (!authorized) return new(VerifiedSyntheticState.Unauthorized);
        if (!initialized) throw new InvalidOperationException("Initialize unique index first.");
        if (credential is null || credential.Length is < 32 or > 2048 ||
            credential.Any(c => c > 127)) return new(VerifiedSyntheticState.Unknown);
        CommandBinding binding;
        try { binding = new(actor, environment, operation, resourceId,
            CandidateCommandFingerprint.Compute(operation, resourceId, body)); }
        catch (ArgumentException) { return new(VerifiedSyntheticState.Unknown); }
        var initial = CandidateKeyRules.Evaluate(credential, binding, now, resolveKey, new(EvidenceState.Missing));
        if (initial is not (KeyDecision.AdmitCandidate or KeyDecision.ResultUnknown)) return new(VerifiedSyntheticState.Unknown);
        var digest = HashCredential(credential);
        var row = await rows.Find(new BsonDocument("digest", digest)).FirstOrDefaultAsync(ct);
        if (row is null) return new(VerifiedSyntheticState.Unknown);
        SyntheticIntent intent;
        string state;
        DateTimeOffset? terminal = null;
        string? reference = null;
        try
        {
            var prefix = actor + ":" + environment + ":";
            var id = row["_id"].AsString;
            if (!id.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(id[prefix.Length..], "D", out var intentId))
                return new(VerifiedSyntheticState.Unknown);
            intent = new SyntheticIntent(intentId, binding, digest, row["issued"].ToInt64());
            Check(intent);
            if (id != Id(intent) || !row["binding"].Equals(Binding(intent)) || row["expires"].ToInt64() != intent.Expires)
                return new(VerifiedSyntheticState.Unknown);
            // Reconstruct the stored credential to bind issued time, kid and nonce to evidence.
            var kid = row["kid"].AsString;
            var key = resolveKey(kid);
            if (key is null || key.Length < 32) return new(VerifiedSyntheticState.Unknown);
            var reconstructed = CandidateKeyRules.ReconstructCandidate(binding, kid, key,
                DateTimeOffset.FromUnixTimeSeconds(intent.Issued), row["nonce"].AsBsonBinaryData.Bytes);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(credential), Encoding.ASCII.GetBytes(reconstructed)))
                return new(VerifiedSyntheticState.Unknown);
            state = row["state"].AsString;
            if (state == "TERMINAL")
            {
                terminal = DateTimeOffset.FromUnixTimeSeconds(row["terminal"].ToInt64());
                reference = row["resultRef"].AsString;
                if (!Guid.TryParseExact(reference, "D", out var resultId) || resultId == Guid.Empty)
                    return new(VerifiedSyntheticState.Unknown);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidCastException or KeyNotFoundException or OverflowException)
        { return new(VerifiedSyntheticState.Unknown); }
        if (state == "ISSUED" && initial == KeyDecision.AdmitCandidate)
        {
            var claim = await ClaimAsync(intent, now, ct);
            return claim is null ? new(VerifiedSyntheticState.Unknown) : new(VerifiedSyntheticState.Claimed, intent, claim);
        }
        if (state == "UNRESOLVED") return new(VerifiedSyntheticState.InProgress);
        if (state != "TERMINAL" || terminal is null) return new(VerifiedSyntheticState.Unknown);
        var result = CandidateKeyRules.Evaluate(credential, binding, now, resolveKey, new(EvidenceState.Terminal, terminal));
        return result switch
        {
            KeyDecision.ReplayCandidate => new(VerifiedSyntheticState.ReplayReference, ResultReference: reference),
            KeyDecision.ResultUnavailable => new(VerifiedSyntheticState.ResultUnavailable),
            _ => new(VerifiedSyntheticState.Unknown)
        };
    }
}
