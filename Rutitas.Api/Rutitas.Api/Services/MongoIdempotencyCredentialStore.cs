using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;

namespace Rutitas.Api.Services;

// Candidate persistence for issued idempotency credentials. Only the digest of the
// credential is stored; the document keeps the immutable binding and admission window.
// Reissue is resolved by (account, environment, intentId) and never renews admission.
public sealed class MongoIdempotencyCredentialStore(IMongoDatabase database)
{
    private readonly IMongoCollection<BsonDocument> credentials = database
        .GetCollection<BsonDocument>("recurringIdempotencyCredentials")
        .WithReadConcern(ReadConcern.Majority)
        .WithReadPreference(ReadPreference.Primary)
        .WithWriteConcern(WriteConcern.WMajority);

    internal async Task<BsonDocument?> FindByIntentAsync(string account, string environment,
        Guid intentId, CancellationToken ct) =>
        await credentials.Find(new BsonDocument
        {
            { "account", account },
            { "environment", environment },
            { "intentId", intentId.ToString("D") }
        }).FirstOrDefaultAsync(ct);

    // Recovery must fail closed: the collection has no unique index on
    // (account, environment, intentId), so more than one candidate is ambiguous. The
    // bounded read returns at most two documents; callers reject any duplicate.
    internal async Task<IReadOnlyList<BsonDocument>> FindCandidatesByIntentAsync(string account,
        string environment, Guid intentId, CancellationToken ct) =>
        await credentials.Find(new BsonDocument
        {
            { "account", account },
            { "environment", environment },
            { "intentId", intentId.ToString("D") }
        }).Sort(new BsonDocument("_id", 1)).Limit(2).ToListAsync(ct);

    internal async Task<BsonDocument?> FindByCredentialHashAsync(string credentialHash,
        CancellationToken ct) =>
        await credentials.Find(new BsonDocument("_id", credentialHash)).FirstOrDefaultAsync(ct);

    internal async Task InsertAsync(BsonDocument document, CancellationToken ct)
    {
        try
        {
            await credentials.InsertOneAsync(document, cancellationToken: ct);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new PublicationRuleException("IDEMPOTENCY_INTENT_CONFLICT", 409);
        }
    }

    internal async Task<BsonDocument?> FindInTransactionAsync(IClientSessionHandle session,
        string credentialHash, CancellationToken ct)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the idempotency database is required.");
        return await credentials.Find(session, new BsonDocument("_id", credentialHash))
            .FirstOrDefaultAsync(ct);
    }

    // Enforces the issued binding and admission window when the presented credential was
    // issued by this runtime. Unregistered keys stay admitted for backward compatibility
    // with the candidate contract; requiring server issuance remains an open decision.
    internal static void Verify(BsonDocument? issued, string credentialHash,
        CommandBinding binding, DateTimeOffset now)
    {
        if (issued is null) return;
        if (issued["_id"].AsString != credentialHash
            || issued["account"].AsString != binding.Account
            || issued["environment"].AsString != binding.Environment
            || issued["operation"].AsString != binding.Operation
            || (issued["resource"].IsBsonNull ? null : issued["resource"].AsString) != binding.ResourceId
            || issued["fingerprint"].AsString != binding.Fingerprint)
            throw new PublicationRuleException("IDEMPOTENCY_KEY_REUSED", 409);
        var admission = issued["admissionExpiresAtUtc"].AsBsonDateTime.ToUniversalTime();
        if (now.UtcDateTime >= admission)
            throw new PublicationRuleException("IDEMPOTENCY_ADMISSION_EXPIRED", 409);
    }
}
