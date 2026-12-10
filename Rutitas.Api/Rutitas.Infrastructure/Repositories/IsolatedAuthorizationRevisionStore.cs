using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

// Deliberately no DI registration. No change to the existing User writer/serializer.
// This primitive neither authenticates nor authorizes a caller; callers must abort
// on any failure and independently verify JWT, authority and transaction outcome.
public sealed record AuthorizationRevisionSnapshot(string UserId, string Status,
    long SessionVersion, AuthorizationRevision Revision, bool LegacyMissing);

// The typed User is a read-only projection for this isolated path; never replace a stored row with it.
public sealed record IsolatedPersistedUser(User User, AuthorizationRevisionSnapshot Authorization);

public sealed class IsolatedAuthorizationRevisionStore
{
    private readonly IMongoCollection<BsonDocument> users;
    private static readonly Regex Name = new(@"\Arutitas_authrev019a_test_[a-f0-9]{32}\z", RegexOptions.CultureInvariant);
    public IsolatedAuthorizationRevisionStore(IMongoDatabase db)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!Name.IsMatch(db.DatabaseNamespace.DatabaseName) ||
            !db.Client.Settings.Servers.Any() ||
            !db.Client.Settings.Servers.All(s => s.Host == "127.0.0.1" && s.Port == 27032) ||
            !Regex.IsMatch(db.Client.Settings.ReplicaSetName ?? "", @"\Ars[a-f0-9]{12}\z"))
            throw new InvalidOperationException("Dedicated synthetic 01.9-A replica set required.");
        users = db.GetCollection<BsonDocument>("users")
            .WithReadPreference(ReadPreference.Primary)
            .WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
    }

    private static bool ValidUserId(string? id) => id is not null &&
        Regex.IsMatch(id, @"\A[a-fA-F0-9]{24}\z", RegexOptions.CultureInvariant);

    public static AuthorizationRevisionSnapshot Decode(BsonDocument row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.TryGetValue("_id", out var id) || id.BsonType != BsonType.String || !ValidUserId(id.AsString) ||
            !row.TryGetValue("Status", out var status) || status.BsonType != BsonType.String ||
            string.IsNullOrWhiteSpace(status.AsString) ||
            !row.TryGetValue("SessionVersion", out var version) || version.BsonType != BsonType.Int64 || version.AsInt64 < 1)
            throw new InvalidOperationException("Invalid persisted authority metadata.");
        bool present = row.TryGetValue("AuthorizationRevision", out var revision);
        if (present && (revision!.BsonType != BsonType.Int64 || revision.AsInt64 < 0))
            throw new InvalidOperationException("Invalid persisted authorization revision.");
        return new(id.AsString, status.AsString, version.AsInt64,
            new AuthorizationRevision(present ? revision!.AsInt64 : 0L), !present);
    }

    private static void RequireTransaction(IClientSessionHandle session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.IsInTransaction) throw new InvalidOperationException("Active transaction required.");
    }

    private async Task<BsonDocument> ReadRowAsync(IClientSessionHandle session, string id, CancellationToken ct)
    {
        RequireTransaction(session);
        if (!ValidUserId(id)) throw new InvalidOperationException("Invalid user identifier.");
        var row = await users.Find(session, new BsonDocument("_id", id)).FirstOrDefaultAsync(ct);
        if (row is null || !string.Equals(Decode(row).UserId, id, StringComparison.Ordinal))
            throw new InvalidOperationException("Authority not found or identity mismatch.");
        return row;
    }

    public async Task<AuthorizationRevisionSnapshot> ReadAsync(IClientSessionHandle session, string id, CancellationToken ct) =>
        Decode(await ReadRowAsync(session, id, ct));

    // Transitional read-only adapter: validate the BSON guard first, then materialize the
    // existing domain User separately. The authoritative revision remains in the snapshot.
    // This does not make old binaries compatible or permit mixed writers.
    public async Task<IsolatedPersistedUser> ReadUserAsync(IClientSessionHandle session, string id, CancellationToken ct)
    {
        var row = await ReadRowAsync(session, id, ct);
        var authorization = Decode(row);
        var projection = row.DeepClone().AsBsonDocument;
        projection.Remove("AuthorizationRevision");
        var user = BsonSerializer.Deserialize<User>(projection);
        if (!string.Equals(user.Id, authorization.UserId, StringComparison.Ordinal) ||
            user.SessionVersion != authorization.SessionVersion ||
            !string.Equals(user.Status, authorization.Status, StringComparison.Ordinal))
            throw new InvalidOperationException("Typed authority projection mismatch.");
        return new(user, authorization);
    }

    private static BsonDocument ExactType(string field, string bsonType) =>
        new("$eq", new BsonArray { new BsonDocument("$type", "$" + field), bsonType });

    public async Task<AuthorizationRevision> AcquireAsync(IClientSessionHandle session,
        AuthorizationRevisionSnapshot observed, CancellationToken ct)
    {
        RequireTransaction(session);
        ArgumentNullException.ThrowIfNull(observed);
        if (!ValidUserId(observed.UserId) || observed.SessionVersion < 1 || string.IsNullOrWhiteSpace(observed.Status) ||
            (observed.LegacyMissing && observed.Revision.Value != 0))
            throw new InvalidOperationException("Invalid observation.");
        var next = observed.Revision.Next(); // overflow before any write
        var types = new BsonArray { ExactType("_id", "string"), ExactType("Status", "string"), ExactType("SessionVersion", "long"),
            ExactType("AuthorizationRevision", observed.LegacyMissing ? "missing" : "long") };
        var filter = new BsonDocument
        {
            { "_id", observed.UserId }, { "Status", observed.Status },
            { "SessionVersion", new BsonInt64(observed.SessionVersion) },
            { "AuthorizationRevision", observed.LegacyMissing ?
                (BsonValue)new BsonDocument("$exists", false) : new BsonInt64(observed.Revision.Value) },
            { "$expr", new BsonDocument("$and", types) }
        };
        var update = new BsonDocument("$inc", new BsonDocument("AuthorizationRevision", new BsonInt64(1L)));
        var result = await users.UpdateOneAsync(session, filter, update,
            new UpdateOptions { IsUpsert = false, Collation = Collation.Simple }, ct);
        if (!result.IsAcknowledged || result.MatchedCount != 1 || result.ModifiedCount != 1)
            throw new InvalidOperationException("Authorization revision CAS failed; abort transaction.");
        return next;
    }
}
