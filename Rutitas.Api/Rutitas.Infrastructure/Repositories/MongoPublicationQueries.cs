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
