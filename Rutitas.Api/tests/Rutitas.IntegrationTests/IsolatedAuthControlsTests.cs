using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Exceptions;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class IsolatedAuthControlsTests
{
    private static readonly DateTime Expiry = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static async Task Lab(Func<IMongoDatabase, IsolatedAuthControls, CancellationToken, Task> run)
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
        await run(db, new IsolatedAuthControls(db), ct);
        // Retain fixtures; no TTL or purge enabled.
    }
    private static User Account(string email) => new() { Email = email, DisplayName = "Synthetic", PasswordHash = "not-a-real-hash" };
    [Fact] public Task UniqueIndexAndConcurrentNormalizedRegistration() => Lab(async (db, controls, ct) =>
    {
        await controls.InitializeEmailIndexAsync(ct);
        await controls.InitializeEmailIndexAsync(ct);
        var repo = new MongoUserRepository(db);
        async Task<bool> Create(string email)
        {
            try { await repo.CreateAsync(Account(email), ct); return true; }
            catch (DuplicateEmailException) { return false; }
        }
        var outcomes = await Task.WhenAll(Create("  SYNTHETIC@example.test  "), Create("synthetic@example.test"));
        Assert.Single(outcomes, x => x);
        Assert.Single(outcomes, x => !x);
        var rows = db.GetCollection<BsonDocument>("users");
        Assert.Equal(1L, await rows.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
        var indexes = await (await rows.Indexes.ListAsync(ct)).ToListAsync(ct);
        var index = Assert.Single(indexes, x => x["name"].AsString == "ux_users_email");
        Assert.True(index["unique"].AsBoolean);
        Assert.Equal(1, index["key"]["Email"].AsInt32);
    });
    [Fact] public Task ExistingDuplicatesBlockIndexWithoutDeletion() => Lab(async (db, controls, ct) =>
    {
        var repo = new MongoUserRepository(db);
        await repo.CreateAsync(Account("synthetic@example.test"), ct);
        await repo.CreateAsync(Account("synthetic@example.test"), ct);
        await Assert.ThrowsAnyAsync<MongoException>(() => controls.InitializeEmailIndexAsync(ct));
        Assert.Equal(2L, await db.GetCollection<User>("users").CountDocumentsAsync(Builders<User>.Filter.Empty, cancellationToken: ct));
    });
    [Fact] public Task RetentionIncludesJwtClockSkewAndNoTtl() => Lab(async (db, controls, ct) =>
    {
        await controls.RevokeAsync("synthetic-jti", Expiry, ct);
        var row = await db.GetCollection<RevokedToken>("revoked_tokens").Find(x => x.Jti == "synthetic-jti").SingleAsync(ct);
        Assert.Equal(Expiry.AddSeconds(30), row.ExpiresAt);
        Assert.True(await controls.IsRevokedAsync("synthetic-jti", ct));
        Assert.False(await controls.IsRevokedAsync("not-revoked", ct));
        var indexes = await (await db.GetCollection<RevokedToken>("revoked_tokens").Indexes.ListAsync(ct)).ToListAsync(ct);
        Assert.DoesNotContain(indexes, x => x.Contains("expireAfterSeconds"));
    });
    [Fact] public Task RepeatedAndConcurrentRevocationNeverShortensRetention() => Lab(async (db, controls, ct) =>
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => controls.RevokeAsync("synthetic-jti", Expiry.AddSeconds(i), ct)));
        await controls.RevokeAsync("synthetic-jti", Expiry.AddMinutes(-1), ct);
        var rows = await db.GetCollection<RevokedToken>("revoked_tokens").Find(x => x.Jti == "synthetic-jti").ToListAsync(ct);
        Assert.Equal(Expiry.AddSeconds(37), Assert.Single(rows).ExpiresAt);
    });
    [Fact] public Task LegacyMarkerCanBeExtendedWithoutChangingRevokedAt() => Lab(async (db, controls, ct) =>
    {
        var existing = new RevokedToken { Jti = "synthetic-legacy", ExpiresAt = Expiry, RevokedAt = Expiry.AddHours(-1) };
        var rows = db.GetCollection<RevokedToken>("revoked_tokens");
        await rows.InsertOneAsync(existing, cancellationToken: ct);
        await controls.RevokeAsync(existing.Jti, Expiry, ct);
        var actual = await rows.Find(x => x.Jti == existing.Jti).SingleAsync(ct);
        Assert.Equal(Expiry.AddSeconds(30), actual.ExpiresAt);
        Assert.Equal(existing.RevokedAt, actual.RevokedAt);
    });
    [Fact] public Task InvalidInputFailsWithoutWriting() => Lab(async (db, controls, ct) =>
    {
        await Assert.ThrowsAsync<ArgumentException>(() => controls.RevokeAsync("", Expiry, ct));
        await Assert.ThrowsAsync<ArgumentException>(() => controls.RevokeAsync("synthetic-jti", DateTime.SpecifyKind(Expiry, DateTimeKind.Unspecified), ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => controls.RevokeAsync("synthetic-jti", DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc), ct));
        Assert.True(await controls.IsRevokedAsync("", ct));
        Assert.Equal(0L, await db.GetCollection<RevokedToken>("revoked_tokens").CountDocumentsAsync(Builders<RevokedToken>.Filter.Empty, cancellationToken: ct));
    });
    [Fact] public Task WrongDatabaseRejected() => Lab((db, _, _) =>
    {
        Assert.Throws<InvalidOperationException>(() => new IsolatedAuthControls(db.Client.GetDatabase("not-an-authorized-lab")));
        return Task.CompletedTask;
    });
}
