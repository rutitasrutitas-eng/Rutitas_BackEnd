using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

// Preparation-only test fixture. No real recurrent repositories, routes, DI or business operations.
public sealed class C01CommonFixturePreparationTests
{
    private const string UserId = "000000000000000000000001";
    private static readonly TransactionOptions Tx = new(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);
    private sealed class DeliberateAbort : Exception { }
    private static IMongoCollection<BsonDocument> Rows(IMongoDatabase db, string name) =>
        db.GetCollection<BsonDocument>(name).WithReadPreference(ReadPreference.Primary)
            .WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
    private static async Task Lab(Func<IMongoDatabase, CancellationToken, Task> run, bool legacy = false)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_AUTHREV019A_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:27032/\?directConnection=true&replicaSet=rs[a-f0-9]{12}\z"))
            throw new InvalidOperationException("Dedicated C01 synthetic replica set required.");
        using var mongo = new MongoClient(uri);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = deadline.Token;
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (!hello.GetValue("isWritablePrimary", false).AsBoolean || hello.GetValue("setName", "").AsString != mongo.Settings.ReplicaSetName)
            throw new InvalidOperationException("Replica identity mismatch.");
        var db = mongo.GetDatabase("rutitas_authrev019a_test_" + Guid.NewGuid().ToString("N"));
        foreach (var name in new[] { "users", "c01_fixture_resource", "c01_fixture_evidence" })
            await db.CreateCollectionAsync(name, cancellationToken: ct);
        var row = new BsonDocument { { "_id", UserId }, { "Status", "active" }, { "SessionVersion", new BsonInt64(1) } };
        if (!legacy) row.Add("AuthorizationRevision", new BsonInt64(0));
        await Rows(db, "users").InsertOneAsync(row, cancellationToken: ct);
        await run(db, ct);
    }
    private static Task<BsonDocument> UserRow(IMongoDatabase db, CancellationToken ct) =>
        Rows(db, "users").Find(new BsonDocument("_id", UserId)).SingleAsync(ct);
    private static async Task Stage(IMongoDatabase db, IClientSessionHandle s, CancellationToken ct)
    {
        if (!s.IsInTransaction || !ReferenceEquals(s.Client, db.Client))
            throw new InvalidOperationException("Fixture session/client mismatch.");
        var guard = new IsolatedAuthorizationRevisionStore(db);
        var before = await guard.ReadAsync(s, UserId, ct);
        Assert.Equal("active", before.Status);
        Assert.Equal(1L, before.SessionVersion);
        var next = await guard.AcquireAsync(s, before, ct);
        Assert.Equal(1L, next.Value);
        // Sentinels only: these are not a trip, booking, claim, or idempotent result.
        await Rows(db, "c01_fixture_resource").InsertOneAsync(s,
            new BsonDocument { { "_id", "fixture-resource" }, { "revision", new BsonInt64(next.Value) } }, cancellationToken: ct);
        await Rows(db, "c01_fixture_evidence").InsertOneAsync(s,
            new BsonDocument { { "_id", "fixture-evidence" }, { "revision", new BsonInt64(next.Value) } }, cancellationToken: ct);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CommonCommitMaterializesAllThreeWrites(bool legacy) => Lab(async (db, ct) =>
    {
        var before = await UserRow(db, ct);
        Assert.Equal(!legacy, before.Contains("AuthorizationRevision"));
        using var s = await db.Client.StartSessionAsync(cancellationToken: ct);
        Assert.True(await s.WithTransactionAsync(async (session, token) =>
        {
            await Stage(db, session, token);
            return true;
        }, Tx, ct));
        var after = await UserRow(db, ct);
        Assert.Equal(new BsonInt64(1), after["AuthorizationRevision"]);
        Assert.Equal(new BsonInt64(1), after["SessionVersion"]);
        foreach (var name in new[] { "c01_fixture_resource", "c01_fixture_evidence" })
        {
            var row = await Rows(db, name).Find(FilterDefinition<BsonDocument>.Empty).SingleAsync(ct);
            Assert.Equal(new BsonInt64(1), row["revision"]);
        }
    }, legacy);
    [Fact]
    public Task CommonAbortRollsBackAllThreeWrites() => Lab(async (db, ct) =>
    {
        var before = await UserRow(db, ct);
        using var s = await db.Client.StartSessionAsync(cancellationToken: ct);
        await Assert.ThrowsAsync<DeliberateAbort>(async () =>
        {
            await s.WithTransactionAsync<bool>(async (session, token) =>
            {
                await Stage(db, session, token);
                throw new DeliberateAbort();
            }, Tx, ct);
        });
        Assert.Equal(before, await UserRow(db, ct));
        foreach (var name in new[] { "c01_fixture_resource", "c01_fixture_evidence" })
            Assert.Equal(0L, await Rows(db, name).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: ct));
    });
    [Fact]
    public Task ExistingScopesRemainClosed() => Lab(async (db, ct) =>
    {
        var before = await UserRow(db, ct);
        Assert.Throws<InvalidOperationException>(() => new IsolatedFunctionalPublicationStore(db));
        Assert.Throws<InvalidOperationException>(() => new IsolatedC08IntentLedger(db));
        var wrong = db.Client.GetDatabase("rutitas_c0803_test_" + Guid.NewGuid().ToString("N"));
        Assert.Throws<InvalidOperationException>(() => new IsolatedAuthorizationRevisionStore(wrong));
        Assert.Throws<InvalidOperationException>(() => new IsolatedAuthControls(wrong));
        Assert.Equal(before, await UserRow(db, ct));
    });
}
