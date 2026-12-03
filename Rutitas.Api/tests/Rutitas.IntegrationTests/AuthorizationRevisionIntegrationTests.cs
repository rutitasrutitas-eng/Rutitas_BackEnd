using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Infrastructure.Repositories;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.IntegrationTests;
public sealed class AuthorizationRevisionIntegrationTests
{
    private static readonly TransactionOptions Tx = new(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);
    private static async Task Lab(Func<IMongoClient, IMongoCollection<BsonDocument>, IsolatedAuthorizationRevisionStore, CancellationToken, Task> run)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_AUTHREV019A_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:27032/\?directConnection=true&replicaSet=rs[a-f0-9]{12}\z"))
            throw new InvalidOperationException("Dedicated synthetic replica set required.");
        using var client = new MongoClient(uri);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        var hello = await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (!hello.GetValue("isWritablePrimary", false).AsBoolean || hello.GetValue("setName", "").AsString != client.Settings.ReplicaSetName)
            throw new InvalidOperationException("Expected writable primary.");
        var name = "rutitas_authrev019a_test_" + Guid.NewGuid().ToString("N");
        var db = client.GetDatabase(name);
        await db.CreateCollectionAsync("users", cancellationToken: ct);
        await run(client, db.GetCollection<BsonDocument>("users"), new IsolatedAuthorizationRevisionStore(db), ct);
        // Retain the synthetic fixtures in the dedicated container; no purge enabled.
    }
    private static BsonDocument Row(BsonValue? revision = null) {
        var d = new BsonDocument { { "_id", ObjectId.GenerateNewId().ToString() }, { "Status", "active" }, { "SessionVersion", new BsonInt64(3) }, { "UpdatedAt", new BsonDateTime(1234567890L) } };
        if (revision is not null) d.Add("AuthorizationRevision", revision); return d;
    }
    private static async Task<BsonDocument> Read(IMongoCollection<BsonDocument> rows, string id, CancellationToken ct) =>
        await rows.Find(new BsonDocument("_id", id)).SingleAsync(ct);
    [Theory][InlineData(true)][InlineData(false)]
    public Task LegacyAndExplicitZeroAcquireExactlyOnce(bool missing) => Lab(async (client, rows, store, ct) => {
        var d = Row(missing ? null : new BsonInt64(0)); var id = d["_id"].AsString;
        await rows.InsertOneAsync(d, cancellationToken: ct);
        using var s = await client.StartSessionAsync(cancellationToken: ct); s.StartTransaction(Tx);
        var observed = await store.ReadAsync(s, id, ct); Assert.Equal(missing, observed.LegacyMissing);
        Assert.Equal(1L, (await store.AcquireAsync(s, observed, ct)).Value);
        await s.CommitTransactionAsync(ct);
        var after = await Read(rows, id, ct); Assert.Equal(new BsonInt64(1), after["AuthorizationRevision"]);
        Assert.Equal(d["SessionVersion"], after["SessionVersion"]); Assert.Equal(d["UpdatedAt"], after["UpdatedAt"]);
        Assert.Equal(d["Status"], after["Status"]);
    });
    [Theory][InlineData("revision")][InlineData("status")][InlineData("session")][InlineData("int32")][InlineData("array")][InlineData("null")]
    public Task CasRejectsChangedOrMalformedAuthority(string kind) => Lab(async (client, rows, store, ct) => {
        var d = Row(new BsonInt64(0)); var id = d["_id"].AsString; await rows.InsertOneAsync(d, cancellationToken: ct);
        using var s = await client.StartSessionAsync(cancellationToken: ct); s.StartTransaction(Tx);
        var observed = await store.ReadAsync(s, id, ct);
        string field = kind == "status" ? "Status" : kind == "session" ? "SessionVersion" : "AuthorizationRevision";
        BsonValue value = kind switch { "status" => new BsonString("pending_deletion"), "session" => new BsonInt64(4), "revision" => new BsonInt64(1), "int32" => new BsonInt32(0), "array" => new BsonArray { new BsonInt64(0) }, _ => BsonNull.Value };
        await rows.UpdateOneAsync(s, new BsonDocument("_id", id), new BsonDocument("$set", new BsonDocument(field, value)), cancellationToken: ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AcquireAsync(s, observed, ct));
        await s.AbortTransactionAsync(ct); Assert.Equal(d, await Read(rows, id, ct));
    });
    [Fact] public Task MissingUserNeverUpsertedAndNoTransactionRejected() => Lab(async (client, rows, store, ct) => {
        using var s = await client.StartSessionAsync(cancellationToken: ct); var id = ObjectId.GenerateNewId().ToString();
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadAsync(s, id, ct));
        s.StartTransaction(Tx);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadAsync(s, id, ct));
        var invented = new AuthorizationRevisionSnapshot(id, "active", 1, new(0), true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AcquireAsync(s, invented, ct));
        await s.AbortTransactionAsync(ct); Assert.Equal(0L, await rows.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
    });
    [Fact] public Task OverflowLeavesDocumentUntouched() => Lab(async (client, rows, store, ct) => {
        var d = Row(new BsonInt64(long.MaxValue)); var id = d["_id"].AsString; await rows.InsertOneAsync(d, cancellationToken: ct);
        using var s = await client.StartSessionAsync(cancellationToken: ct); s.StartTransaction(Tx);
        var observed = await store.ReadAsync(s, id, ct);
        await Assert.ThrowsAsync<OverflowException>(() => store.AcquireAsync(s, observed, ct));
        await s.AbortTransactionAsync(ct); Assert.Equal(d, await Read(rows, id, ct));
    });
    [Fact] public Task SnapshotConflictRequiresFreshObservation() => Lab(async (client, rows, store, ct) => {
        var d = Row(); var id = d["_id"].AsString; await rows.InsertOneAsync(d, cancellationToken: ct);
        using var first = await client.StartSessionAsync(cancellationToken: ct);
        using var second = await client.StartSessionAsync(cancellationToken: ct);
        first.StartTransaction(Tx); var stale = await store.ReadAsync(first, id, ct);
        second.StartTransaction(Tx); var current = await store.ReadAsync(second, id, ct);
        Assert.Equal(1L, (await store.AcquireAsync(second, current, ct)).Value); await second.CommitTransactionAsync(ct);
        var conflict = await Assert.ThrowsAnyAsync<MongoException>(() => store.AcquireAsync(first, stale, ct));
        Assert.True(conflict.HasErrorLabel("TransientTransactionError"), "Expected real transient write conflict.");
        if (first.IsInTransaction) await first.AbortTransactionAsync(ct);
        first.StartTransaction(Tx); current = await store.ReadAsync(first, id, ct);
        Assert.False(current.LegacyMissing); Assert.Equal(1L, current.Revision.Value);
        Assert.Equal(2L, (await store.AcquireAsync(first, current, ct)).Value); await first.CommitTransactionAsync(ct);
        Assert.Equal(new BsonInt64(2), (await Read(rows, id, ct))["AuthorizationRevision"]);
    });
    [Fact] public Task AbortedAcquireDoesNotPersist() => Lab(async (client, rows, store, ct) => {
        var d = Row(); var id = d["_id"].AsString; await rows.InsertOneAsync(d, cancellationToken: ct);
        using var s = await client.StartSessionAsync(cancellationToken: ct); s.StartTransaction(Tx);
        await store.AcquireAsync(s, await store.ReadAsync(s, id, ct), ct); await s.AbortTransactionAsync(ct);
        Assert.Equal(d, await Read(rows, id, ct));
    });
    [Fact] public Task ExistingRepositoryUserIsCompatibleWithIsolatedGuard() => Lab(async (client, rows, store, ct) => {
        var repo = new MongoUserRepository(rows.Database);
        var user = new User { Email = "authrev-" + Guid.NewGuid().ToString("N") + "@example.test", DisplayName = "Synthetic User" };
        await repo.CreateAsync(user, ct);
        var existing = await repo.GetByIdAsync(user.Id, ct);
        Assert.NotNull(existing);
        var created = await Read(rows, user.Id, ct);
        Assert.Equal(BsonType.String, created["_id"].BsonType);
        Assert.Equal(new BsonInt64(0), created["AuthorizationRevision"]);
        // Deliberately recreate a historical row without materializing a migration.
        await rows.UpdateOneAsync(new BsonDocument("_id", user.Id),
            new BsonDocument("$unset", new BsonDocument("AuthorizationRevision", 1)), cancellationToken: ct);
        var before = await Read(rows, user.Id, ct);
        Assert.False(before.Contains("AuthorizationRevision"));
        using var session = await client.StartSessionAsync(cancellationToken: ct);
        session.StartTransaction(Tx);
        var legacy = await store.ReadUserAsync(session, user.Id, ct);
        Assert.Equal(user.Id, legacy.User.Id);
        Assert.True(legacy.Authorization.LegacyMissing);
        Assert.Equal(1L, (await store.AcquireAsync(session, legacy.Authorization, ct)).Value);
        var current = await store.ReadUserAsync(session, user.Id, ct);
        Assert.Equal(user.Id, current.User.Id);
        Assert.Equal(user.SessionVersion, current.User.SessionVersion);
        Assert.Equal(user.DisplayName, current.User.DisplayName);
        Assert.False(current.Authorization.LegacyMissing);
        Assert.Equal(1L, current.Authorization.Revision.Value);
        Assert.Equal(1L, current.User.AuthorizationRevision);
        await session.CommitTransactionAsync(ct);
        var after = await Read(rows, user.Id, ct);
        Assert.Equal(new BsonInt64(1), after["AuthorizationRevision"]);
        after.Remove("AuthorizationRevision");
        Assert.Equal(before, after);
    });
}
