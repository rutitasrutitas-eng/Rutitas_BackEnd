using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class PublicationA02MongoTests
{
    [Fact]
    public async Task IsolatedMongoRoundTripUniqueIdOwnerAndConcurrentCas()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:\d+/\?directConnection=true&replicaSet=rs0\z"))
            throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var client = new MongoClient(uri);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var hello = await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (hello.GetValue("setName", "").AsString != "rs0" || !hello.GetValue("isWritablePrimary", false).AsBoolean)
            throw new InvalidOperationException("Local writable rs0 required.");
        var name = "rutitas_publications_a02_test_" + Guid.NewGuid().ToString("N");
        var database = client.GetDatabase(name);
        var names = await (await client.ListDatabaseNamesAsync(cancellationToken: ct)).ToListAsync(ct);
        if (names.Contains(name)) throw new InvalidOperationException("Unexpected test database collision.");
        try
        {
            var repo = new IsolatedMongoPublicationRepository(database);
            var record = new PublishedRoute("test-id", "owner", null, new("Synthetic A", 19, -99),
                new("Synthetic B", 20, -99), true, ["SUN"], "08:30", "America/Mexico_City", 4, new(0, "MXN"),
                5, 0, [new("pickup-id", new("Synthetic pickup", 19, -99), 0)], "PUBLISHED", 1);
            Assert.True(await repo.TryInsertAsync(record, ct));
            Assert.False(await repo.TryInsertAsync(record, ct));
            var loaded = Assert.Single(await repo.SnapshotAsync(ct));
            Assert.Equal(record.OwnerId, loaded.OwnerId);
            Assert.Equal(record.Days.ToArray(), loaded.Days.ToArray());
            Assert.Equal(record.PickupPoints[0], loaded.PickupPoints[0]);
            Assert.False(await repo.TryReplaceAsync(record with { OwnerId = "other", Version = 2 }, "other", 1, ct));
            var outcomes = await Task.WhenAll(repo.TryReplaceAsync(record with { Version = 2, DefaultCapacity = 2 }, "owner", 1, ct),
                repo.TryReplaceAsync(record with { Version = 2, DefaultCapacity = 3 }, "owner", 1, ct));
            Assert.Single(outcomes, x => x);
            var updated = await repo.FindAsync("test-id", ct);
            Assert.NotNull(updated); Assert.Equal(2L, updated.Version);
            Assert.InRange(updated.DefaultCapacity, 2, 3);
            Assert.False(await repo.TryReplaceAsync(record with { Version = 2 }, "owner", 1, ct));
            Assert.True(await repo.TryReplaceAsync(updated, "owner", 2, ct));
            Assert.Null(await repo.FindAsync("missing", ct));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await client.DropDatabaseAsync(name, cleanup.Token);
        }
    }
}
