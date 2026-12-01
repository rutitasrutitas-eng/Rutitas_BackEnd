using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

// Experimental adapter only. It refuses non-test databases and non-loopback Mongo.
// All mutations require the same transaction as terminal C08 evidence. Synthetic authorization only.
public sealed class IsolatedFunctionalPublicationStore : IPublishedRouteRepository
{
    private readonly IMongoCollection<BsonDocument> collection;
    private readonly IClientSessionHandle? session;
    public IMongoCollection<BsonDocument> Results { get; }
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public IsolatedFunctionalPublicationStore(IMongoDatabase database, IClientSessionHandle? session = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!System.Text.RegularExpressions.Regex.IsMatch(database.DatabaseNamespace.DatabaseName, @"\Arutitas_c0803_test_[a-f0-9]{32}\z") ||
            !database.Client.Settings.Servers.Any() || !database.Client.Settings.Servers.All(s => s.Host == "127.0.0.1" && s.Port == 27018) ||
            (session is not null && (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))))
            throw new InvalidOperationException("Isolated loopback publications test database required.");
        this.session = session;
        collection = database.GetCollection<BsonDocument>("functionalPublications").WithWriteConcern(WriteConcern.WMajority)
            .WithReadConcern(ReadConcern.Majority).WithReadPreference(ReadPreference.Primary);
        Results = database.GetCollection<BsonDocument>("functionalPublicationResults").WithWriteConcern(WriteConcern.WMajority)
            .WithReadConcern(ReadConcern.Majority).WithReadPreference(ReadPreference.Primary);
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
        var filter = new BsonDocument();
        var rows = await (session is null ? collection.Find(filter) : collection.Find(session, filter)).Limit(1001).ToListAsync(cancellationToken);
        if (rows.Count > 1000) throw new PublicationRuleException("TEMPORARILY_UNAVAILABLE", 503);
        return rows.Select(Decode).ToArray();
    }

    public async Task<PublishedRoute?> FindAsync(string id, CancellationToken cancellationToken)
    {
        var filter = new BsonDocument("_id", id);
        var row = await (session is null ? collection.Find(filter) : collection.Find(session, filter)).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : Decode(row);
    }

    public async Task<bool> TryInsertAsync(PublishedRoute publication, CancellationToken cancellationToken)
    {
        if (session is null || !session.IsInTransaction) throw new InvalidOperationException("Transaction required.");
        await collection.InsertOneAsync(session, Encode(publication), cancellationToken: cancellationToken);
        return true;
    }

    public async Task<bool> TryReplaceAsync(PublishedRoute publication, string expectedOwnerId,
        long expectedVersion, CancellationToken cancellationToken)
    {
        if (publication.OwnerId != expectedOwnerId || expectedVersion < 1 ||
            (publication.Version != expectedVersion && publication.Version != expectedVersion + 1)) return false;
        var filter = new BsonDocument { { "_id", publication.PublishedRouteId },
            { "ownerId", expectedOwnerId }, { "version", expectedVersion } };
        if (session is null || !session.IsInTransaction) throw new InvalidOperationException("Transaction required.");
        var result = await collection.ReplaceOneAsync(session, filter, Encode(publication), cancellationToken: cancellationToken);
        return result.IsAcknowledged && result.MatchedCount == 1;
    }
}
