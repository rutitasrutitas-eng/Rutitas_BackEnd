using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;

namespace Rutitas.Infrastructure.Repositories;

// Synthetic metadata only. Neither token issuance nor business writes are implemented.
// The caller must independently verify the actual credential and current authorization.
public sealed record SyntheticIntent(Guid IntentId, CommandBinding Binding, string CredentialDigest, long Issued)
{
    public long Expires => checked(Issued + 86400);
}
public enum SyntheticIssue { Recorded, AlreadyRecorded, ConflictOrUnknown }
public enum SyntheticRecovery { Unknown, Issued, InProgress, ReplayReference, ResultUnavailable }
public sealed record SyntheticInspection(SyntheticRecovery State, string? ResultReference = null);

public sealed partial class IsolatedC08IntentLedger
{
    private readonly IMongoCollection<BsonDocument> rows;
    private bool initialized;
    private static readonly Regex Digest = new(@"\A[a-f0-9]{64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex DbName = new(@"\Arutitas_c0803_test_[a-f0-9]{32}\z", RegexOptions.CultureInvariant);
    public IsolatedC08IntentLedger(IMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!DbName.IsMatch(database.DatabaseNamespace.DatabaseName) ||
            !database.Client.Settings.Servers.Any() || !database.Client.Settings.Servers.All(x => x.Host == "127.0.0.1"))
            throw new InvalidOperationException("Synthetic loopback test database required.");
        rows = database.GetCollection<BsonDocument>("intentEvidence")
            .WithWriteConcern(WriteConcern.WMajority).WithReadConcern(ReadConcern.Majority)
            .WithReadPreference(ReadPreference.Primary);
    }
    public async Task InitializeAsync(CancellationToken ct)
    {
        await rows.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
            Builders<BsonDocument>.IndexKeys.Ascending("digest"),
            new CreateIndexOptions { Unique = true, Name = "unique_credential_digest" }), cancellationToken: ct);
        initialized = true;
    }
    private static void Check(SyntheticIntent x)
    {
        if (x is null || x.IntentId == Guid.Empty || !CandidateKeyRules.ValidBinding(x.Binding) ||
            x.CredentialDigest is null || !Digest.IsMatch(x.CredentialDigest) || x.Issued < 0 ||
            x.Issued > DateTimeOffset.MaxValue.ToUnixTimeSeconds() - 86400)
            throw new ArgumentException("Invalid synthetic metadata.");
    }
    private static string Id(SyntheticIntent x) => x.Binding.Account + ":" + x.Binding.Environment + ":" + x.IntentId.ToString("D");
    private static BsonDocument Binding(SyntheticIntent x) => new()
    {
        { "account", x.Binding.Account }, { "environment", x.Binding.Environment },
        { "operation", x.Binding.Operation }, { "resource", x.Binding.ResourceId is null ? BsonNull.Value : new BsonString(x.Binding.ResourceId) },
        { "fingerprint", x.Binding.Fingerprint }
    };
    private static BsonDocument Match(SyntheticIntent x) => new()
    {
        { "_id", Id(x) }, { "binding", Binding(x) }, { "digest", x.CredentialDigest },
        { "issued", x.Issued }, { "expires", x.Expires }
    };
    public async Task<SyntheticIssue> RegisterAsync(SyntheticIntent x, DateTimeOffset now, CancellationToken ct)
    {
        if (!initialized) throw new InvalidOperationException("Initialize unique index first.");
        Check(x);
        long t = now.ToUnixTimeSeconds();
        if (t < x.Issued || t >= x.Expires) return SyntheticIssue.ConflictOrUnknown;
        var row = Match(x);
        row.Add("state", "ISSUED");
        try
        {
            await rows.InsertOneAsync(row, cancellationToken: ct);
            return SyntheticIssue.Recorded;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            var existing = await rows.Find(new BsonDocument("_id", Id(x))).FirstOrDefaultAsync(ct);
            // A second proposed credential for the same intent is not issued, even with identical binding.
            // This does not recover the original raw token; never mint one automatically on uncertainty.
            return existing is not null && existing["binding"].Equals(Binding(x))
                ? SyntheticIssue.AlreadyRecorded : SyntheticIssue.ConflictOrUnknown;
        }
    }
    public async Task<Guid?> ClaimAsync(SyntheticIntent x, DateTimeOffset now, CancellationToken ct)
    {
        Check(x);
        long t = now.ToUnixTimeSeconds();
        if (t < x.Issued || t >= x.Expires) return null;
        var filter = Match(x).Add("state", "ISSUED");
        var claim = Guid.NewGuid();
        var update = new BsonDocument("$set", new BsonDocument
        { { "state", "UNRESOLVED" }, { "claim", claim.ToString("D") }, { "claimed", t } });
        var result = await rows.UpdateOneAsync(filter, update, cancellationToken: ct);
        return result.IsAcknowledged && result.ModifiedCount == 1 ? claim : null;
    }
    public Task<bool> CompleteSyntheticAsync(SyntheticIntent x, Guid claim, Guid resultReference, DateTimeOffset now, CancellationToken ct) =>
        CompleteCoreAsync(null, x, claim, resultReference, now, ct);

    // Laboratory only: enlist the terminal evidence in the caller's synthetic transaction.
    // Claim remains outside the transaction, so abort leaves UNRESOLVED, not automatically retryable.
    public Task<bool> CompleteSyntheticInTransactionAsync(IClientSessionHandle session, SyntheticIntent x,
        Guid claim, Guid resultReference, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.IsInTransaction) throw new InvalidOperationException("Active synthetic transaction required.");
        return CompleteCoreAsync(session, x, claim, resultReference, now, ct);
    }
    private async Task<bool> CompleteCoreAsync(IClientSessionHandle? session, SyntheticIntent x, Guid claim,
        Guid resultReference, DateTimeOffset now, CancellationToken ct)
    {
        Check(x);
        if (claim == Guid.Empty || resultReference == Guid.Empty) return false;
        long t = now.ToUnixTimeSeconds();
        var filter = Match(x).Add("state", "UNRESOLVED").Add("claim", claim.ToString("D"))
            .Add("claimed", new BsonDocument("$lte", t));
        var update = new BsonDocument("$set", new BsonDocument
        { { "state", "TERMINAL" }, { "terminal", t }, { "resultRef", resultReference.ToString("D") } });
        var result = session is null
            ? await rows.UpdateOneAsync(filter, update, cancellationToken: ct)
            : await rows.UpdateOneAsync(session, filter, update, cancellationToken: ct);
        return result.IsAcknowledged && result.ModifiedCount == 1;
    }
    public async Task<SyntheticInspection> InspectAsync(SyntheticIntent x, DateTimeOffset now, CancellationToken ct)
    {
        Check(x);
        long t = now.ToUnixTimeSeconds();
        if (t < x.Issued) return new(SyntheticRecovery.Unknown);
        var row = await rows.Find(Match(x)).FirstOrDefaultAsync(ct);
        if (row is null) return new(SyntheticRecovery.Unknown);
        switch (row["state"].AsString)
        {
            case "ISSUED": return new(t < x.Expires ? SyntheticRecovery.Issued : SyntheticRecovery.Unknown);
            case "UNRESOLVED": return new(SyntheticRecovery.InProgress);
            case "TERMINAL":
                long terminal = row["terminal"].ToInt64();
                if (terminal > t || terminal < x.Issued) return new(SyntheticRecovery.Unknown);
                return t - terminal < 7L * 86400
                    ? new(SyntheticRecovery.ReplayReference, row["resultRef"].AsString)
                    : new(SyntheticRecovery.ResultUnavailable);
            default: return new(SyntheticRecovery.Unknown);
        }
    }
    // Explicit laboratory operation; no TTL, no automatic purge, no unresolved deletion.
    public async Task<bool> PurgeTerminalSyntheticAsync(SyntheticIntent x, DateTimeOffset now, CancellationToken ct)
    {
        Check(x);
        long cutoff = now.ToUnixTimeSeconds() - 30L * 86400;
        if (x.Expires > cutoff) return false;
        var filter = Match(x).Add("state", "TERMINAL").Add("terminal", new BsonDocument("$lte", cutoff));
        var result = await rows.DeleteOneAsync(filter, cancellationToken: ct);
        return result.IsAcknowledged && result.DeletedCount == 1;
    }
}
