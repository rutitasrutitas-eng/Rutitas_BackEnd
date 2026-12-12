using System.Collections.Immutable;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

public sealed record PublicationCreationReceipt(string PublicationId, bool Replayed);

public sealed class MongoPublicationQueries(IMongoDatabase database)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IMongoCollection<BsonDocument> publications =
        database.GetCollection<BsonDocument>("recurringPublications")
            .WithReadConcern(ReadConcern.Majority)
            .WithReadPreference(ReadPreference.Primary);
    private readonly IMongoCollection<BsonDocument> creationReceipts =
        database.GetCollection<BsonDocument>("recurringPublicationCreationReceipts")
            .WithReadPreference(ReadPreference.Primary);
    private readonly IMongoCollection<BsonDocument> updateReceipts =
        database.GetCollection<BsonDocument>("recurringPublicationUpdateReceipts")
            .WithReadPreference(ReadPreference.Primary);

    public async Task<PublicationPage> ListAsync(string actor, bool mine, int page, int pageSize, CancellationToken ct)
    {
        var filter = mine ? new BsonDocument("ownerId", actor) : new BsonDocument("status", "PUBLISHED");
        var count = await publications.CountDocumentsAsync(filter, cancellationToken: ct);
        var skip = checked((int)((long)(page - 1) * pageSize));
        var items = ImmutableArray<PublicationView>.Empty;
        if (skip < count)
        {
            var rows = await publications.Find(filter).Sort(new BsonDocument("_id", 1))
                .Skip(skip).Limit(pageSize).ToListAsync(ct);
            items = rows.Select(row => Project(row, actor, mine)).ToImmutableArray();
        }

        return new PublicationPage(items, page, pageSize, count, (count + pageSize - 1L) / pageSize);
    }

    public async Task<PublicationView?> FindAsync(string actor, string id, CancellationToken ct)
    {
        var filter = Builders<BsonDocument>.Filter;
        var row = await publications.Find(filter.Eq("_id", id)
            & (filter.Eq("ownerId", actor) | filter.Eq("status", "PUBLISHED"))).FirstOrDefaultAsync(ct);
        return row is null ? null : Project(row, actor, row["ownerId"].AsString == actor);
    }

    // Owner-only entity read used to reproduce the terminal result of a replayed creation.
    public async Task<PublishedRoute?> FindOwnedEntityAsync(string actor, string id, CancellationToken ct)
    {
        var filter = Builders<BsonDocument>.Filter;
        var row = await publications.Find(filter.Eq("_id", id) & filter.Eq("ownerId", actor))
            .FirstOrDefaultAsync(ct);
        return row is null ? null : DecodeOwned(row, actor);
    }

    // Same owner-only read inside the caller's transaction, before a conditional update.
    public async Task<PublishedRoute?> FindOwnedEntityInTransactionAsync(IClientSessionHandle session,
        string actor, string id, CancellationToken ct)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the publication database is required.");
        var filter = Builders<BsonDocument>.Filter;
        var row = await publications.Find(session, filter.Eq("_id", id) & filter.Eq("ownerId", actor))
            .FirstOrDefaultAsync(ct);
        return row is null ? null : DecodeOwned(row, actor);
    }

    private static PublishedRoute DecodeOwned(BsonDocument row, string actor)
    {
        var publication = JsonSerializer.Deserialize<PublishedRoute>(row["payload"].AsString, Json);
        if (publication is null || publication.PublishedRouteId != row["_id"].AsString
            || publication.OwnerId != actor || publication.Status != row["status"].AsString)
            throw new InvalidOperationException("Inconsistent recurring publication.");
        return publication;
    }

    // The caller supplies an already admitted C08 intent and rechecks write authority in this transaction.
    public async Task<PublicationCreationReceipt> RecordCreationInTransactionAsync(IClientSessionHandle session,
        Guid intentId, CommandBinding binding, PublishedRoute publication, DateTimeOffset now, CancellationToken ct)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the publication database is required.");
        if (intentId == Guid.Empty || !CandidateKeyRules.ValidBinding(binding) || binding.Operation != "CREATE_PUBLICATION"
            || publication.OwnerId != binding.Account || publication.Status != "PUBLISHED" || publication.Version != 1)
            throw new ArgumentException("Invalid publication creation binding.");

        var receiptId = $"{binding.Account}:{binding.Environment}:{intentId:D}";
        var filter = new BsonDocument("_id", receiptId);
        var receipt = await creationReceipts.Find(session, filter).FirstOrDefaultAsync(ct);
        if (receipt is not null)
        {
            if (receipt["fingerprint"].AsString != binding.Fingerprint)
                throw new PublicationRuleException("IDEMPOTENCY_KEY_REUSED", 409);
            var terminalAt = receipt["terminalAtUtc"].AsBsonDateTime.ToUniversalTime();
            if (terminalAt > now.UtcDateTime)
                throw new InvalidOperationException("Publication receipt is in the future.");
            if (now.UtcDateTime - terminalAt >= TimeSpan.FromDays(7))
                throw new PublicationRuleException("IDEMPOTENCY_RESULT_UNAVAILABLE", 409);
            return new PublicationCreationReceipt(receipt["publicationId"].AsString, true);
        }

        await creationReceipts.InsertOneAsync(session, new BsonDocument
        {
            { "_id", receiptId },
            { "fingerprint", binding.Fingerprint },
            { "publicationId", publication.PublishedRouteId },
            { "terminalAtUtc", now.UtcDateTime }
        }, cancellationToken: ct);
        await publications.InsertOneAsync(session, new BsonDocument
        {
            { "_id", publication.PublishedRouteId },
            { "ownerId", publication.OwnerId },
            { "status", publication.Status },
            { "version", publication.Version },
            { "payload", JsonSerializer.Serialize(publication, Json) }
        }, cancellationToken: ct);
        return new PublicationCreationReceipt(publication.PublishedRouteId, false);
    }

    // A repeated credential must replay before admission or authority is revalidated.
    public async Task<PublicationCreationReceipt?> FindCreationReceiptInTransactionAsync(
        IClientSessionHandle session, Guid intentId, CommandBinding binding, DateTimeOffset now,
        CancellationToken ct)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the publication database is required.");
        if (intentId == Guid.Empty || !CandidateKeyRules.ValidBinding(binding) || binding.Operation != "CREATE_PUBLICATION")
            throw new ArgumentException("Invalid publication creation binding.");
        var receiptId = $"{binding.Account}:{binding.Environment}:{intentId:D}";
        var receipt = await creationReceipts.Find(session, new BsonDocument("_id", receiptId))
            .FirstOrDefaultAsync(ct);
        return ReplayOrValidate(receipt, binding, now);
    }

    // A repeated credential must replay before the stale expected version is revalidated.
    public async Task<PublicationCreationReceipt?> FindUpdateReceiptInTransactionAsync(IClientSessionHandle session,
        Guid intentId, CommandBinding binding, DateTimeOffset now, CancellationToken ct)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the publication database is required.");
        if (intentId == Guid.Empty || !CandidateKeyRules.ValidBinding(binding) || binding.Operation != "UPDATE_PUBLICATION")
            throw new ArgumentException("Invalid publication update binding.");
        var receiptId = $"{binding.Account}:{binding.Environment}:{intentId:D}";
        var receipt = await updateReceipts.Find(session, new BsonDocument("_id", receiptId))
            .FirstOrDefaultAsync(ct);
        return ReplayOrValidate(receipt, binding, now);
    }

    private static PublicationCreationReceipt? ReplayOrValidate(BsonDocument? receipt, CommandBinding binding,
        DateTimeOffset now)
    {
        if (receipt is null) return null;
        if (receipt["fingerprint"].AsString != binding.Fingerprint)
            throw new PublicationRuleException("IDEMPOTENCY_KEY_REUSED", 409);
        var terminalAt = receipt["terminalAtUtc"].AsBsonDateTime.ToUniversalTime();
        if (terminalAt > now.UtcDateTime)
            throw new InvalidOperationException("Publication receipt is in the future.");
        if (now.UtcDateTime - terminalAt >= TimeSpan.FromDays(7))
            throw new PublicationRuleException("IDEMPOTENCY_RESULT_UNAVAILABLE", 409);
        return new PublicationCreationReceipt(receipt["publicationId"].AsString, true);
    }

    // Conditional owner edit plus a terminal receipt in the same transaction. The
    // replace compares the exact observed document, so a lost revision never applies.
    public async Task<PublicationCreationReceipt> RecordUpdateInTransactionAsync(IClientSessionHandle session,
        Guid intentId, CommandBinding binding, PublishedRoute current, PublishedRoute changed,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the publication database is required.");
        if (intentId == Guid.Empty || !CandidateKeyRules.ValidBinding(binding) || binding.Operation != "UPDATE_PUBLICATION"
            || binding.ResourceId != current.PublishedRouteId || changed.PublishedRouteId != current.PublishedRouteId
            || current.OwnerId != binding.Account || changed.OwnerId != binding.Account
            || changed.Status != "PUBLISHED" || changed.Version < current.Version || changed.Version > current.Version + 1)
            throw new ArgumentException("Invalid publication update binding.");

        var receiptId = $"{binding.Account}:{binding.Environment}:{intentId:D}";
        var filter = new BsonDocument("_id", receiptId);
        var receipt = await updateReceipts.Find(session, filter).FirstOrDefaultAsync(ct);
        var replay = ReplayOrValidate(receipt, binding, now);
        if (replay is not null) return replay;

        var observed = new BsonDocument
        {
            { "_id", current.PublishedRouteId },
            { "ownerId", current.OwnerId },
            { "status", current.Status },
            { "version", current.Version },
            { "payload", JsonSerializer.Serialize(current, Json) }
        };
        var replacement = new BsonDocument
        {
            { "_id", changed.PublishedRouteId },
            { "ownerId", changed.OwnerId },
            { "status", changed.Status },
            { "version", changed.Version },
            { "payload", JsonSerializer.Serialize(changed, Json) }
        };
        var result = await publications.ReplaceOneAsync(session, observed, replacement, cancellationToken: ct);
        if (!result.IsAcknowledged || result.MatchedCount != 1)
            throw new PublicationRuleException("VERSION_CONFLICT", 409);
        await updateReceipts.InsertOneAsync(session, new BsonDocument
        {
            { "_id", receiptId },
            { "fingerprint", binding.Fingerprint },
            { "publicationId", changed.PublishedRouteId },
            { "terminalAtUtc", now.UtcDateTime }
        }, cancellationToken: ct);
        return new PublicationCreationReceipt(changed.PublishedRouteId, false);
    }

    private static PublicationView Project(BsonDocument row, string actor, bool owner)
    {
        var publication = JsonSerializer.Deserialize<PublishedRoute>(row["payload"].AsString, Json);
        if (publication is null || publication.PublishedRouteId != row["_id"].AsString
            || publication.OwnerId != row["ownerId"].AsString || publication.Status != row["status"].AsString
            || (owner ? publication.OwnerId != actor : publication.Status != "PUBLISHED"))
        {
            throw new InvalidOperationException("Inconsistent recurring publication.");
        }

        return PublicationService.ToReadOnlyView(publication, owner);
    }
}
