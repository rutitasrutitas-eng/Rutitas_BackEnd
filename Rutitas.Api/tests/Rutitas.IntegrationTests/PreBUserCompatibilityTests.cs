using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

// Uses the centralized experimental mapping.
public sealed class PreBUserCompatibilityTests
{
    private static async Task Lab(Func<IMongoDatabase, MongoUserRepository, CancellationToken, Task> run)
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
        var db = client.GetDatabase("rutitas_authrev019a_test_" + Guid.NewGuid().ToString("N"));
        await db.CreateCollectionAsync("users", cancellationToken: ct);
        await run(db, new MongoUserRepository(db), ct);
    }

    private static async Task<User> Create(MongoUserRepository repo, CancellationToken ct)
    {
        var user = new User { Email = "synthetic@example.test", DisplayName = "Synthetic", PasswordHash = "synthetic-not-a-real-hash" };
        await repo.CreateAsync(user, ct);
        return user;
    }
    private static IMongoCollection<BsonDocument> Rows(IMongoDatabase db) => db.GetCollection<BsonDocument>("users");
    private static BsonDocument Filter(User user) => new("_id", user.Id);
    private static Task<BsonDocument> Read(IMongoDatabase db, User user, CancellationToken ct) => Rows(db).Find(Filter(user)).SingleAsync(ct);

    [Fact] public Task NewUserHasExplicitInt64ZeroAndStringId() => Lab(async (db, repo, ct) =>
    {
        var user = await Create(repo, ct);
        var row = await Read(db, user, ct);
        Assert.Equal(BsonType.String, row["_id"].BsonType);
        Assert.Equal(new BsonInt64(0), row["AuthorizationRevision"]);
        Assert.Equal(new BsonInt64(1), row["SessionVersion"]);
        Assert.Equal(0L, (await repo.GetByIdAsync(user.Id, ct))!.AuthorizationRevision);
        Assert.DoesNotContain("AuthorizationRevision", System.Text.Json.JsonSerializer.Serialize(user));
    });

    [Fact] public Task LegacyMissingReadsZeroWithoutBackfill() => Lab(async (db, repo, ct) =>
    {
        var user = await Create(repo, ct);
        await Rows(db).UpdateOneAsync(Filter(user), new BsonDocument("$unset", new BsonDocument("AuthorizationRevision", 1)), cancellationToken: ct);
        Assert.Equal(0L, (await repo.GetByIdAsync(user.Id, ct))!.AuthorizationRevision);
        Assert.Equal(0L, (await repo.GetByEmailAsync(user.Email, ct))!.AuthorizationRevision);
        var row = await Read(db, user, ct);
        Assert.False(row.Contains("AuthorizationRevision"));
        Assert.True(IsolatedAuthorizationRevisionStore.Decode(row).LegacyMissing);
    });

    [Theory][InlineData("int32")][InlineData("null")][InlineData("string")][InlineData("negative")]
    public Task MalformedRevisionFailsTypedRead(string kind) => Lab(async (db, repo, ct) =>
    {
        var user = await Create(repo, ct);
        BsonValue bad = kind switch { "int32" => new BsonInt32(0), "null" => BsonNull.Value, "string" => new BsonString("0"), _ => new BsonInt64(-1) };
        await Rows(db).UpdateOneAsync(Filter(user), new BsonDocument("$set", new BsonDocument("AuthorizationRevision", bad)), cancellationToken: ct);
        var ex = await Record.ExceptionAsync(async () => { await repo.GetByIdAsync(user.Id, ct); });
        Assert.NotNull(ex);
        Assert.Contains("Revision must be", ex.ToString());
        Assert.Equal(bad, (await Read(db, user, ct))["AuthorizationRevision"]);
    });

    [Fact] public Task AcquiredRevisionSurvivesExistingProfileWriter() => Lab(async (db, repo, ct) =>
    {
        var user = await Create(repo, ct);
        var guard = new IsolatedAuthorizationRevisionStore(db);
        using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
        session.StartTransaction(new TransactionOptions(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority));
        var before = await guard.ReadAsync(session, user.Id, ct);
        Assert.False(before.LegacyMissing);
        Assert.Equal(1L, (await guard.AcquireAsync(session, before, ct)).Value);
        await session.CommitTransactionAsync(ct);
        Assert.Equal(1L, (await repo.GetByIdAsync(user.Id, ct))!.AuthorizationRevision);
        var result = await repo.UpdateProfileAsync(user.Id, "Changed synthetic", null, true, false, ct);
        Assert.NotNull(result);
        Assert.Equal(1L, result.AuthorizationRevision);
        Assert.Equal("Changed synthetic", result.DisplayName);
        Assert.Equal(new BsonInt64(1), (await Read(db, user, ct))["AuthorizationRevision"]);
    });

    [Fact] public Task ExistingDeletionAndRecoveryWritersPreserveRevision_NotSharedGuard() => Lab(async (db, repo, ct) =>
    {
        var user = await Create(repo, ct);
        await Rows(db).UpdateOneAsync(Filter(user), new BsonDocument("$set", new BsonDocument("AuthorizationRevision", new BsonInt64(9))), cancellationToken: ct);
        var now = DateTime.UtcNow;
        var deletion = new MongoAccountDeletionRepository(db);
        var pending = await deletion.ScheduleDeletionAsync(user.Id, 1, now, ct);
        Assert.NotNull(pending);
        Assert.Equal("pending_deletion", pending.Status);
        Assert.Equal(2L, pending.SessionVersion);
        Assert.Equal(9L, pending.AuthorizationRevision);
        var recovery = new MongoRecoveryTokenRepository(db);
        var hash = new string('a', 64);
        Assert.True(await recovery.IssueAsync(user.Id, hash, now, now.AddMinutes(5), ct));
        var status = await recovery.GetStatusAsync(hash, now, ct);
        Assert.NotNull(status);
        Assert.Equal(9L, status.AuthorizationRevision);
        var recovered = await recovery.CancelAsync(hash, DateTime.UtcNow, ct);
        Assert.NotNull(recovered);
        Assert.Equal("active", recovered.Status);
        Assert.Equal(3L, recovered.SessionVersion);
        Assert.Equal(9L, recovered.AuthorizationRevision);
        Assert.Equal(new BsonInt64(9), (await Read(db, user, ct))["AuthorizationRevision"]);
        // Preservation alone does not implement serialization with revocations.
    });
}