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

// Product POST /api/v1/published-routes/{publishedRouteId}/trips. The route is registered
// but the handler stays disabled unless Recurring:EnableWrites is on. Vehicle ownership and
// capacity come from a persistent `vehicles` document, never from the request body.
public sealed class TripCreationProductHttpTests
{
    [Fact]
    public async Task CreatePersistsReadsBackReplaysAndRejectsInvalidTripsInLocalReplicaSet()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);
        Assert.True(hello["isWritablePrimary"].AsBoolean);

        var name = $"rutitas_trip_writes_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            await db.GetCollection<BsonDocument>("recurringTrips").Indexes.CreateOneAsync(
                new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("publication").Ascending("departure"),
                    new CreateIndexOptions { Unique = true }), cancellationToken: ct);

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

            // Anonymous callers are rejected before any handler logic.
            using (var anonymous = await PostTripAsync(client, "publication",
                TripJson("pickup"), NewKey(), ct))
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var actor = await SignInAsync(client);
            var publication = await CreatePublicationAsync(client);
            var publicationId = publication.GetProperty("publishedRouteId").GetString()!;
            var pickupId = publication.GetProperty("pickupPoints")[0].GetProperty("pickupPointId").GetString()!;
            await SeedVehicleAsync(db, "v1", actor, seats: 3, status: "verified", ct);

            var key = NewKey();
            using var created = await PostTripAsync(client, publicationId, TripJson(pickupId), key, ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.Equal("false", Header(created, "Idempotency-Replayed"));
            Assert.Equal("no-store", Header(created, "Cache-Control"));
            var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
            var tripId = createdBody.GetProperty("tripInstanceId").GetString()!;
            Assert.Equal("OWNER", createdBody.GetProperty("projection").GetString());
            Assert.Equal("SCHEDULED", createdBody.GetProperty("status").GetString());
            Assert.Equal(publicationId, createdBody.GetProperty("publishedRouteId").GetString());
            Assert.Equal(2, createdBody.GetProperty("capacity").GetInt32());
            Assert.Equal(2, createdBody.GetProperty("availableSeats").GetInt32());
            Assert.Equal("v1", createdBody.GetProperty("vehicle").GetProperty("vehiclePublicId").GetString());
            Assert.False(string.IsNullOrWhiteSpace(
                createdBody.GetProperty("driver").GetProperty("displayName").GetString()));

            var stored = await db.GetCollection<BsonDocument>("recurringTrips")
                .Find(new BsonDocument("_id", tripId)).FirstOrDefaultAsync(ct);
            Assert.NotNull(stored);
            Assert.Equal(actor, stored!["owner"].AsString);
            Assert.Equal("v1", stored["vehicleId"].AsString);
            Assert.Equal("SCHEDULED", stored["status"].AsString);
            Assert.Equal(publicationId, stored["publication"].AsString);
            Assert.False(string.IsNullOrWhiteSpace(stored["serviceDate"].AsString));
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringTripCreationReceipts")
                .CountDocumentsAsync(new BsonDocument("tripInstanceId", tripId), cancellationToken: ct));
            Assert.Equal(2L, await db.GetCollection<BsonDocument>("recurringTripGuards")
                .CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));

            // The product read model reads the same collection; the new write is visible.
            using (var detail = await client.GetAsync($"/api/v1/trips/{tripId}", ct))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                Assert.Equal("no-store", Header(detail, "Cache-Control"));
            }
            var serviceDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
            using (var list = await client.GetAsync(
                $"/api/v1/published-routes/{publicationId}/trips?from={serviceDate:yyyy-MM-dd}&to={serviceDate.AddDays(2):yyyy-MM-dd}", ct))
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                var items = JsonDocument.Parse(await list.Content.ReadAsStringAsync())
                    .RootElement.GetProperty("items");
                Assert.Contains(items.EnumerateArray(),
                    item => item.GetProperty("tripInstanceId").GetString() == tripId);
            }

            // Same credential and body: replay the terminal result without a new trip.
            using (var replay = await PostTripAsync(client, publicationId, TripJson(pickupId), key, ct))
            {
                Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
                Assert.Equal("true", Header(replay, "Idempotency-Replayed"));
                Assert.Equal(tripId, JsonDocument.Parse(await replay.Content.ReadAsStringAsync())
                    .RootElement.GetProperty("tripInstanceId").GetString());
            }
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringTrips")
                .CountDocumentsAsync(new BsonDocument("publication", publicationId), cancellationToken: ct));

            // Same credential with a different canonical body never creates a second trip.
            using (var reused = await PostTripAsync(client, publicationId,
                TripJson(pickupId, capacity: 1), key, ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
                Assert.Equal("IDEMPOTENCY_KEY_REUSED", await CodeAsync(reused));
            }

            // Same publication and departure is a duplicate occurrence.
            using (var duplicate = await PostTripAsync(client, publicationId,
                TripJson(pickupId, capacity: 1), NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
                Assert.Equal("DUPLICATE_TRIP_OCCURRENCE", await CodeAsync(duplicate));
            }

            // Capacity above the verified vehicle is rejected from the server source.
            using (var tooLarge = await PostTripAsync(client, publicationId,
                TripJson(pickupId, capacity: 4), NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, tooLarge.StatusCode);
                Assert.Equal("VEHICLE_NOT_ELIGIBLE", await CodeAsync(tooLarge));
            }

            // A vehicle owned by another account is not eligible.
            await SeedVehicleAsync(db, "v2", "someone-else", seats: 4, status: "verified", ct);
            using (var foreign = await PostTripAsync(client, publicationId,
                TripJson(pickupId, vehicleId: "v2"), NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, foreign.StatusCode);
                Assert.Equal("VEHICLE_NOT_ELIGIBLE", await CodeAsync(foreign));
            }

            // The reschedule protocol remains an open decision and is not exposed here.
            using (var prepared = await PostTripAsync(client, publicationId,
                TripJson(pickupId, mode: "PREPARED"), NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, prepared.StatusCode);
                Assert.Equal("RESCHEDULE_NOT_ENABLED", await CodeAsync(prepared));
            }

            // Another authenticated account cannot create a trip on this publication.
            using var second = configured.CreateClient();
            await SignInAsync(second);
            using (var notOwner = await PostTripAsync(second, publicationId,
                TripJson(pickupId), NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, notOwner.StatusCode);
                Assert.Equal("NOT_FOUND", await CodeAsync(notOwner));
            }

            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringTrips")
                .CountDocumentsAsync(new BsonDocument("publication", publicationId), cancellationToken: ct));
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task TripWriteStaysDisabledUnlessTheRuntimeOptsIn()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rutitas_trip_write_flag_test_{Guid.NewGuid():N}";
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Recurring:EnableWrites"] = "false",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var client = configured.CreateClient();
            var actor = await SignInAsync(client);
            using var response = await PostTripAsync(client, "publication", TripJson("pickup"), NewKey(), ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("NOT_FOUND", await CodeAsync(response));
            Assert.Equal(0L, await mongo.GetDatabase(name).GetCollection<BsonDocument>("recurringTrips")
                .CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            Assert.False(string.IsNullOrWhiteSpace(actor));
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    private static async Task<JsonElement> CreatePublicationAsync(HttpClient client)
    {
        var location = new { name = "Origen QA", lat = 19.0, lng = -99.0 };
        var json = JsonSerializer.Serialize(new
        {
            catalogRouteId = (string?)null,
            origin = location,
            destination = new { name = "Destino QA", lat = 20.0, lng = -99.0 },
            recurring = false,
            days = Array.Empty<string>(),
            departureLocalTime = "08:00",
            timeZoneId = "America/Mexico_City",
            defaultCapacity = 3,
            defaultPricePerSeat = new { amountMinor = 1200, currency = "MXN" },
            defaultOperationalDurationMinutes = 60,
            defaultWaitMinutes = 5,
            pickupPoints = new[] { new { location, order = 0 } }
        });
        using var response = await PostJsonAsync(client, "/api/v1/published-routes", json, NewKey());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task SeedVehicleAsync(IMongoDatabase db, string id, string owner, int seats,
        string status, CancellationToken ct) =>
        await db.GetCollection<BsonDocument>("vehicles").InsertOneAsync(new BsonDocument
        {
            { "_id", id },
            { "ownerUserId", owner },
            { "make", "Nissan" },
            { "model", "Versa" },
            { "color", "Gris" },
            { "enabledPassengerSeats", seats },
            { "status", status }
        }, cancellationToken: ct);

    private static string TripJson(string pickupId, int capacity = 2, string vehicleId = "v1",
        string mode = "SCHEDULED")
    {
        var serviceDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        return JsonSerializer.Serialize(new
        {
            serviceDate = serviceDate.ToString("yyyy-MM-dd"),
            departureLocalTime = "09:00",
            capacity,
            operationalDurationMinutes = 60,
            waitMinutes = 5,
            pricePerSeat = new { amountMinor = 1200, currency = "MXN" },
            vehicleId,
            pickupPointIds = new[] { pickupId },
            mode
        });
    }

    private static string NewKey() => "idem_" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];

    private static Task<HttpResponseMessage> PostTripAsync(HttpClient client, string publicationId,
        string json, string key, CancellationToken ct) =>
        PostJsonAsync(client, $"/api/v1/published-routes/{publicationId}/trips", json, key, ct);

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path, string json,
        string? key, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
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
        var email = $"trip-write-{Guid.NewGuid():N}@example.test";
        const string password = "SyntheticTestPassword123!";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password, displayName = "Synthetic trip test" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var response = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", response.RootElement.GetProperty("accessToken").GetString());
        return response.RootElement.GetProperty("user").GetProperty("id").GetString()!;
    }
}
