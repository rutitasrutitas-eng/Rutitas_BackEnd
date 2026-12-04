using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;

namespace Rutitas.Infrastructure.Repositories;

public enum SyntheticIssuanceState { Issued, Recovered, Unknown, Conflict, Unauthorized, Expired }
// Do not use record-generated ToString: it would include the credential.
public sealed class SyntheticIssuance(SyntheticIssuanceState state, string? credential = null, SyntheticIntent? metadata = null)
{
    public SyntheticIssuanceState State { get; } = state;
    public string? Credential { get; } = credential;
    public SyntheticIntent? Metadata { get; } = metadata;
    public override string ToString() => State.ToString();
}

public sealed partial class IsolatedC08IntentLedger
{
    private static string Scope(Guid intentId, CommandBinding b) => b.Account + ":" + b.Environment + ":" + intentId.ToString("D");
    private static string HashCredential(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token))).ToLowerInvariant();
    private static bool Authorized(Guid intentId, CommandBinding binding, string actor, string environment, bool authorized) =>
        authorized && intentId != Guid.Empty && CandidateKeyRules.ValidBinding(binding) && binding.Account == actor && binding.Environment == environment;

    // Synthetic authority inputs only. A product adapter must recheck actual authorization.
    // This method is for an explicit new intent, not automatic recovery of an unknown one.
    public async Task<SyntheticIssuance> IssueNewSyntheticAsync(Guid intentId, CommandBinding binding,
        string actor, string environment, bool authorized, string activeKid, Func<string, byte[]?> resolveKey,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!initialized) throw new InvalidOperationException("Initialize unique index first.");
        if (!Authorized(intentId, binding, actor, environment, authorized)) return new(SyntheticIssuanceState.Unauthorized);
        var filter = new BsonDocument("_id", Scope(intentId, binding));
        var existing = await rows.Find(filter).FirstOrDefaultAsync(ct);
        if (existing is not null) return RecoverRow(existing, intentId, binding, resolveKey, now);
        // Recovery of a missing intent must use RecoverSyntheticAsync and must never enter this branch.
        var key = resolveKey(activeKid);
        if (key is null || key.Length < 32) return new(SyntheticIssuanceState.Unknown);
        var nonce = RandomNumberGenerator.GetBytes(32);
        string credential;
        try { credential = CandidateKeyRules.ReconstructCandidate(binding, activeKid, key, now, nonce); }
        catch (ArgumentException) { return new(SyntheticIssuanceState.Unknown); }
        var intent = new SyntheticIntent(intentId, binding, HashCredential(credential), now.ToUnixTimeSeconds());
        Check(intent);
        var row = Match(intent).Add("state", "ISSUED").Add("kid", activeKid).Add("nonce", new BsonBinaryData(nonce));
        try
        {
            // Persist before returning the credential. Never persist key material or raw token.
            await rows.InsertOneAsync(row, cancellationToken: ct);
            return new(SyntheticIssuanceState.Issued, credential, intent);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            existing = await rows.Find(filter).FirstOrDefaultAsync(ct);
            return existing is null ? new(SyntheticIssuanceState.Unknown) : RecoverRow(existing, intentId, binding, resolveKey, now);
        }
        // A network error / unknown acknowledgement propagates. No second credential is returned.
    }
    public async Task<SyntheticIssuance> RecoverSyntheticAsync(Guid intentId, CommandBinding binding,
        string actor, string environment, bool authorized, Func<string, byte[]?> resolveKey,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!Authorized(intentId, binding, actor, environment, authorized)) return new(SyntheticIssuanceState.Unauthorized);
        var row = await rows.Find(new BsonDocument("_id", Scope(intentId, binding))).FirstOrDefaultAsync(ct);
        return row is null ? new(SyntheticIssuanceState.Unknown) : RecoverRow(row, intentId, binding, resolveKey, now);
    }
    private static SyntheticIssuance RecoverRow(BsonDocument row, Guid intentId, CommandBinding binding,
        Func<string, byte[]?> resolveKey, DateTimeOffset now)
    {
        try
        {
            var intent = new SyntheticIntent(intentId, binding, row["digest"].AsString, row["issued"].ToInt64());
            Check(intent);
            if (!row["binding"].Equals(Binding(intent))) return new(SyntheticIssuanceState.Conflict);
            if (row["expires"].ToInt64() != intent.Expires || now.ToUnixTimeSeconds() < intent.Issued ||
                row["state"].AsString is not ("ISSUED" or "UNRESOLVED" or "TERMINAL")) return new(SyntheticIssuanceState.Unknown);
            if (now.ToUnixTimeSeconds() >= intent.Expires) return new(SyntheticIssuanceState.Expired);
            if (!row.TryGetValue("kid", out var kid) || !kid.IsString || !row.TryGetValue("nonce", out var nonce) || !nonce.IsBsonBinaryData)
                return new(SyntheticIssuanceState.Unknown); // Older metadata cannot reconstruct a token.
            var key = resolveKey(kid.AsString);
            if (key is null || key.Length < 32) return new(SyntheticIssuanceState.Unknown);
            var credential = CandidateKeyRules.ReconstructCandidate(binding, kid.AsString, key,
                DateTimeOffset.FromUnixTimeSeconds(intent.Issued), nonce.AsBsonBinaryData.Bytes);
            if (HashCredential(credential) != intent.CredentialDigest ||
                CandidateKeyRules.Evaluate(credential, binding, now, resolveKey, new(EvidenceState.Missing)) != KeyDecision.AdmitCandidate)
                return new(SyntheticIssuanceState.Unknown);
            // Only reconstructs the original issuance. This does NOT authorize a new business execution.
            return new(SyntheticIssuanceState.Recovered, credential, intent);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidCastException or KeyNotFoundException or OverflowException)
        { return new(SyntheticIssuanceState.Unknown); }
    }
}
