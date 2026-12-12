using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Rutitas.IntegrationTests;

// Product POST /api/v1/published-routes. Writes stay off unless Recurring:EnableWrites
// is explicitly enabled; the isolated lab never exposes this operation by default.
public sealed class PublicationCreationProductHttpTests
{
    private const string Path = "/api/v1/published-routes";

    [Fact]
    public async Task CreatePersistsReplaysAndRejectsKeyReuseInLocalReplicaSet()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);
        Assert.True(hello["isWritablePrimary"].AsBoolean);

        var name = $"rutitas_recurring_writes_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Recurring:EnableWrites"] = "true",
                        ["Recurring:EnableReads"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var client = configured.CreateClient();

            // Anonymous requests never reach the handler.
            using (var anonymous = await PostAsync(client, ValidJson(), NewKey()))
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var actor = await SignInAsync(client);

            // First write: terminal result and persisted receipt.
            var key = NewKey();
            using var created = await PostAsync(client, ValidJson(), key);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.Equal("false", Header(created, "Idempotency-Replayed"));
            var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
            var publicationId = createdBody.GetProperty("publishedRouteId").GetString();
            Assert.False(string.IsNullOrWhiteSpace(publicationId));
            Assert.Equal("OWNER", createdBody.GetProperty("projection").GetString());
            Assert.Equal("PUBLISHED", createdBody.GetProperty("status").GetString());
            Assert.Equal(1, createdBody.GetProperty("version").GetInt64());
            Assert.NotEmpty(createdBody.GetProperty("editableFields").EnumerateArray());

            var stored = await db.GetCollection<BsonDocument>("recurringPublications")
                .Find(new BsonDocument("_id", publicationId)).FirstOrDefaultAsync(ct);
            Assert.NotNull(stored);
            Assert.Equal(actor, stored!["ownerId"].AsString);
            Assert.Equal("PUBLISHED", stored["status"].AsString);
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringPublicationCreationReceipts")
                .CountDocumentsAsync(new BsonDocument("publicationId", publicationId), cancellationToken: ct));

            // Replay of the same key and body returns the original terminal result.
            using var replay = await PostAsync(client, ValidJson(), key);
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            Assert.Equal("true", Header(replay, "Idempotency-Replayed"));
            var replayBody = JsonDocument.Parse(await replay.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(publicationId, replayBody.GetProperty("publishedRouteId").GetString());
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringPublications").CountDocumentsAsync(
                new BsonDocument("ownerId", actor), cancellationToken: ct));

            // Same key, different canonical body is a conflict, never a second publication.
            using var reused = await PostAsync(client, ValidJson(capacity: 4), key);
            Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
            Assert.Equal("IDEMPOTENCY_KEY_REUSED", await CodeAsync(reused));
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringPublications").CountDocumentsAsync(
                new BsonDocument("ownerId", actor), cancellationToken: ct));

            // Validation rejects out-of-contract capacity and unknown members before writing.
            using (var tooLarge = await PostAsync(client, ValidJson(capacity: 5), NewKey()))
            {
                Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);
                Assert.Equal("INVALID_REQUEST", await CodeAsync(tooLarge));
            }
            using (var unknownMember = await PostAsync(client,
                ValidJson(extra: "unexpected"), NewKey()))
            {
                Assert.Equal(HttpStatusCode.BadRequest, unknownMember.StatusCode);
            }
            using (var missingKey = await client.PostAsync(Path,
                new StringContent(ValidJson(), Encoding.UTF8, "application/json"), ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
                Assert.Equal("INVALID_IDEMPOTENCY_KEY", await CodeAsync(missingKey));
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task UpdateIsOwnerOnlyVersionedIdempotentAndReplaysInLocalReplicaSet()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);
        Assert.True(hello["isWritablePrimary"].AsBoolean);

        var name = $"rutitas_recurring_update_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Recurring:EnableWrites"] = "true",
                        ["Recurring:EnableReads"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var owner = configured.CreateClient();
            var actor = await SignInAsync(owner);

            using var created = await PostAsync(owner, ValidJson(), NewKey());
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
            var id = createdBody.GetProperty("publishedRouteId").GetString()!;
            var path = Path + "/" + id;

            // Owner edit increments once and persists with its terminal receipt.
            var updateKey = NewKey();
            using var updated = await PatchAsync(owner, path, UpdateJson(1, 4), updateKey);
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            Assert.Equal("false", Header(updated, "Idempotency-Replayed"));
            var updatedBody = JsonDocument.Parse(await updated.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(2, updatedBody.GetProperty("version").GetInt64());
            Assert.Equal(4, updatedBody.GetProperty("defaultCapacity").GetInt32());
            var stored = await db.GetCollection<BsonDocument>("recurringPublications")
                .Find(new BsonDocument("_id", id)).FirstOrDefaultAsync(ct);
            Assert.Equal(2L, stored!["version"].ToInt64());
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringPublicationUpdateReceipts")
                .CountDocumentsAsync(new BsonDocument("publicationId", id), cancellationToken: ct));

            // Replay returns the original terminal result without a second edit.
            using var replay = await PatchAsync(owner, path, UpdateJson(1, 4), updateKey);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Header(replay, "Idempotency-Replayed"));
            var replayBody = JsonDocument.Parse(await replay.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(2, replayBody.GetProperty("version").GetInt64());
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringPublications")
                .CountDocumentsAsync(new BsonDocument("ownerId", actor), cancellationToken: ct));

            // Same credential with another canonical body never applies a second edit.
            using (var reused = await PatchAsync(owner, path, UpdateJson(1, 3), updateKey))
            {
                Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
                Assert.Equal("IDEMPOTENCY_KEY_REUSED", await CodeAsync(reused));
            }

            // A stale expectedVersion is a conflict, not a silent overwrite.
            using (var stale = await PatchAsync(owner, path, UpdateJson(1, 3), NewKey()))
            {
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                Assert.Equal("VERSION_CONFLICT", await CodeAsync(stale));
            }

            // A no-op still uses the observed revision and does not advance it.
            using (var noop = await PatchAsync(owner, path, UpdateJson(2, 4), NewKey()))
            {
                Assert.Equal(HttpStatusCode.OK, noop.StatusCode);
                var noopBody = JsonDocument.Parse(await noop.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(2, noopBody.GetProperty("version").GetInt64());
            }

            // Unknown editable fields and missing credentials are rejected before writing.
            using (var unknown = await PatchAsync(owner, path, UpdateJson(2, 4, "origin"), NewKey()))
            {
                Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
                Assert.Equal("INVALID_REQUEST", await CodeAsync(unknown));
            }
            using (var missingKey = await owner.PatchAsync(path,
                new StringContent(UpdateJson(2, 4), Encoding.UTF8, "application/json"), ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
                Assert.Equal("INVALID_IDEMPOTENCY_KEY", await CodeAsync(missingKey));
            }

            // Another active account cannot even observe the owner-only resource.
            using var foreign = configured.CreateClient();
            await SignInAsync(foreign);
            using (var forbidden = await PatchAsync(foreign, path, UpdateJson(2, 4), NewKey()))
            {
                Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
                Assert.Equal("NOT_FOUND", await CodeAsync(forbidden));
            }

            // Stored revision is unchanged by every rejected request above.
            stored = await db.GetCollection<BsonDocument>("recurringPublications")
                .Find(new BsonDocument("_id", id)).FirstOrDefaultAsync(ct);
            Assert.Equal(2L, stored!["version"].ToInt64());
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task WritesStayDisabledUnlessTheRuntimeOptsIn()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        await SignInAsync(client);
        using var response = await PostAsync(client, ValidJson(), NewKey());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string NewKey() => "idem_" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];

    private static string ValidJson(int capacity = 3, string? extra = null)
    {
        var location = new { name = "Origen QA", lat = 19.0, lng = -99.0 };
        var body = new
        {
            catalogRouteId = (string?)null,
            origin = location,
            destination = new { name = "Destino QA", lat = 20.0, lng = -99.0 },
            recurring = false,
            days = Array.Empty<string>(),
            departureLocalTime = "08:00",
            timeZoneId = "America/Mexico_City",
            defaultCapacity = capacity,
            defaultPricePerSeat = new { amountMinor = 1200, currency = "MXN" },
            defaultOperationalDurationMinutes = 60,
            defaultWaitMinutes = 5,
            pickupPoints = new[] { new { location, order = 0 } }
        };
        if (extra is null) return JsonSerializer.Serialize(body);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                property.WriteTo(writer);
            }
            writer.WriteString("unexpected", extra);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string UpdateJson(long expectedVersion, int capacity, string? unknown = null) =>
        unknown is null
            ? JsonSerializer.Serialize(new { expectedVersion, defaultCapacity = capacity })
            : JsonSerializer.Serialize(new
            {
                expectedVersion,
                defaultCapacity = capacity,
                origin = new { name = "No editable", lat = 1.0, lng = 1.0 }
            });

    private static Task<HttpResponseMessage> PatchAsync(HttpClient client, string path, string json, string? key,
        CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return client.SendAsync(request, ct);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string json, string? key,
        CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return client.SendAsync(request, ct);
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        return root.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<string> SignInAsync(HttpClient client)
    {
        var email = $"recurring-write-{Guid.NewGuid():N}@example.test";
        const string password = "SyntheticTestPassword123!";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password, displayName = "Synthetic write test" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var response = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", response.RootElement.GetProperty("accessToken").GetString());
        return response.RootElement.GetProperty("user").GetProperty("id").GetString()!;
    }
}
