using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Moderation;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ProfilePhotoMongoTests
{
    [Fact]
    public async Task ReplacementAndRemovalQueuePrivateObjectsAndRespectSessionVersion()
    {
        const string local = "mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0";
        Assert.Equal(local, Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO"));
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = budget.Token;
        var mongo = new MongoClient(local + "&serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);
        var name = $"rutitas_profile_photo_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        var users = db.GetCollection<User>("users");
        try
        {
            await users.InsertOneAsync(new User { Id = "owner", SessionVersion = 2 }, cancellationToken: ct);
            using var transport = new BlobHandler();
            using var http = new HttpClient(transport);
            var blobs = new AzurePrivatePhotoBlobs(http, "https://synthetic.blob.core.windows.net/",
                "profile-photos-testing", _ => Task.FromResult("synthetic-token"));
            var store = new MongoPrivateProfilePhotoStore(db, blobs, TimeProvider.System);
            var first = await store.ReplaceAsync("owner", 2, new(new byte[] { 1 }, "image/png", 1, 1), ct);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                store.RemoveAsync("owner", 1, ct));
            Assert.Equal(new byte[] { 1 }, (await store.ReadAsync("owner", 2, ct))!.Bytes);

            var second = await store.ReplaceAsync("owner", 2, new(new byte[] { 2 }, "image/png", 1, 1), ct);
            Assert.NotEqual(first.PhotoId, second.PhotoId);
            Assert.Equal(new byte[] { 2 }, (await store.ReadAsync("owner", 2, ct))!.Bytes);
            transport.FailNextDelete = true;
            Assert.Equal(0, await store.DrainCleanupAsync(ct));
            Assert.True(transport.Objects.ContainsKey(first.PhotoId));
            await db.GetCollection<BsonDocument>("profilePhotoCleanup").UpdateOneAsync(
                new BsonDocument("_id", first.PhotoId),
                new BsonDocument("$set", new BsonDocument("dueAt", DateTime.UtcNow.AddMinutes(-1))),
                cancellationToken: ct);
            Assert.Equal(1, await store.DrainCleanupAsync(ct));
            Assert.False(transport.Objects.ContainsKey(first.PhotoId));
            Assert.True(transport.Objects.ContainsKey(second.PhotoId));

            await store.RemoveAsync("owner", 2, ct);
            await store.RemoveAsync("owner", 2, ct);
            Assert.Null(await store.ReadAsync("owner", 2, ct));
            Assert.Equal(1, await store.DrainCleanupAsync(ct));
            Assert.Empty(transport.Objects);
        }
        finally
        {
            await mongo.DropDatabaseAsync(name);
        }
    }

    private sealed class BlobHandler : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Objects { get; } = new();
        public bool FailNextDelete { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = request.RequestUri!.Segments[^1];
            if (request.Method == HttpMethod.Put)
            {
                Objects.Add(key, await request.Content!.ReadAsByteArrayAsync(ct));
                return new(HttpStatusCode.Created);
            }
            if (request.Method == HttpMethod.Delete)
            {
                if (FailNextDelete)
                {
                    FailNextDelete = false;
                    return new(HttpStatusCode.ServiceUnavailable);
                }
                return new(Objects.Remove(key) ? HttpStatusCode.Accepted : HttpStatusCode.NotFound);
            }
            if (!Objects.TryGetValue(key, out var bytes))
                return new(HttpStatusCode.NotFound);

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            response.Content.Headers.ContentType = new("image/png");
            return response;
        }
    }
}
