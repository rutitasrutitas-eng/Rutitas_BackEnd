using System.Collections.Immutable;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

public sealed class MongoPublicationQueries(IMongoDatabase database)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IMongoCollection<BsonDocument> publications =
        database.GetCollection<BsonDocument>("recurringPublications")
            .WithReadConcern(ReadConcern.Majority)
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

    // The caller owns authorization and must persist C08 terminal evidence in this same transaction.
    public Task InsertPublicationInTransactionAsync(IClientSessionHandle session, PublishedRoute publication, CancellationToken ct)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the publication database is required.");

        return publications.InsertOneAsync(session, new BsonDocument
        {
            { "_id", publication.PublishedRouteId },
            { "ownerId", publication.OwnerId },
            { "status", publication.Status },
            { "version", publication.Version },
            { "payload", JsonSerializer.Serialize(publication, Json) }
        }, cancellationToken: ct);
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
