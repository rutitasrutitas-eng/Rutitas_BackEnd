using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

// Experimental adapter only. It refuses non-test databases and non-loopback Mongo.
// No production registration, eligibility guard transaction or idempotency.
public sealed class IsolatedMongoPublicationRepository : IPublishedRouteRepository
{
    private readonly IMongoCollection<BsonDocument> collection;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public IsolatedMongoPublicationRepository(IMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!database.DatabaseNamespace.DatabaseName.StartsWith("rutitas_publications_a02_test_", StringComparison.Ordinal) ||
            !database.Client.Settings.Servers.All(s => s.Host == "127.0.0.1"))
            throw new InvalidOperationException("Isolated loopback publications test database required.");
        collection = database.GetCollection<BsonDocument>("publications").WithWriteConcern(WriteConcern.WMajority);
    }

    private static BsonDocument Encode(PublishedRoute item) => new()
    {
        { "_id", item.PublishedRouteId }, { "ownerId", item.OwnerId }, { "version", item.Version },
        { "payload", JsonSerializer.Serialize(item, JsonOptions) }
    };

    private static PublishedRoute Decode(BsonDocument row)
    {
        var item = JsonSerializer.Deserialize<PublishedRoute>(row["payload"].AsString, JsonOptions)
            ?? throw new InvalidOperationException("Invalid stored publication.");
        if (item.PublishedRouteId != row["_id"].AsString || item.OwnerId != row["ownerId"].AsString ||
            item.Version != row["version"].ToInt64()) throw new InvalidOperationException("Inconsistent publication.");
        return item;
    }

    public async Task<IReadOnlyList<PublishedRoute>> SnapshotAsync(CancellationToken cancellationToken)
    {
        // Bound prototype memory; never return a silently truncated page.
        var rows = await collection.Find(new BsonDocument()).Limit(1001).ToListAsync(cancellationToken);
        if (rows.Count > 1000) throw new PublicationRuleException("TEMPORARILY_UNAVAILABLE", 503);
        return rows.Select(Decode).ToArray();
    }

    public async Task<PublishedRoute?> FindAsync(string id, CancellationToken cancellationToken)
    {
        var row = await collection.Find(new BsonDocument("_id", id)).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : Decode(row);
    }

    public async Task<bool> TryInsertAsync(PublishedRoute publication, CancellationToken cancellationToken)
    {
        try { await collection.InsertOneAsync(Encode(publication), cancellationToken: cancellationToken); return true; }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey) { return false; }
    }

    public async Task<bool> TryReplaceAsync(PublishedRoute publication, string expectedOwnerId,
        long expectedVersion, CancellationToken cancellationToken)
    {
        if (publication.OwnerId != expectedOwnerId || expectedVersion < 1 ||
            (publication.Version != expectedVersion && publication.Version != expectedVersion + 1)) return false;
        var filter = new BsonDocument { { "_id", publication.PublishedRouteId },
            { "ownerId", expectedOwnerId }, { "version", expectedVersion } };
        var result = await collection.ReplaceOneAsync(filter, Encode(publication), cancellationToken: cancellationToken);
        return result.IsAcknowledged && result.MatchedCount == 1;
    }
}
