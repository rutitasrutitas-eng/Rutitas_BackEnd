using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Rutitas.IntegrationTests;

// Product evidence for the remaining recurring writes: edit trip, cancel trip,
// create booking and cancel booking. Uses a local replica set and an isolated database.
public sealed class RecurringWritesProductHttpTests
{
    [Fact]
    public async Task EditBookCancelAndTripCancelAreVersionedAndIdempotent()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);

        var name = $"rutitas_recurring_writes_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Recurring:EnableReads"] = "true",
                        ["Recurring:EnableWrites"] = "true",
                        ["Recurring:EnableTripEdit"] = "true",
                        ["Recurring:EnableTripCancel"] = "true",
                        ["Recurring:EnableBookingCreate"] = "true",
                        ["Recurring:EnableBookingCancel"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var owner = configured.CreateClient();
            using var passenger = configured.CreateClient();
            using var stranger = configured.CreateClient();

            var ownerId = await SignInAsync(owner);
            await SignInAsync(passenger);
            await SignInAsync(stranger);

            var vehicleId = await SeedVehicleAsync(db, ownerId, ct);
            var publication = await CreatePublicationAsync(owner, ct);
            var publicationId = publication.GetProperty("publishedRouteId").GetString()!;
            var pickupId = publication.GetProperty("pickupPoints")[0].GetProperty("pickupPointId").GetString()!;
            var trip = await CreateTripAsync(owner, publicationId, pickupId, vehicleId, ct);
            var tripId = trip.GetProperty("tripInstanceId").GetString()!;
            Assert.Equal(1, trip.GetProperty("version").GetInt64());
            Assert.Equal(1, trip.GetProperty("conditionsVersion").GetInt64());

            // Edit is versioned and idempotent; the replay returns the stored result.
            var editKey = NewKey();
            var edited = await PatchJsonAsync(owner, $"/api/v1/trips/{tripId}",
                """{"expectedVersion":1,"command":"EDIT","capacity":2,"pricePerSeat":{"amountMinor":1500,"currency":"MXN"}}""",
                ct, editKey);
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
            var editedBody = JsonDocument.Parse(await edited.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(2, editedBody.GetProperty("version").GetInt64());
            Assert.Equal(2, editedBody.GetProperty("conditionsVersion").GetInt64());
            Assert.Equal(1500, editedBody.GetProperty("pricePerSeat").GetProperty("amountMinor").GetInt32());
            using (var replay = await PatchJsonAsync(owner, $"/api/v1/trips/{tripId}",
                """{"expectedVersion":1,"command":"EDIT","capacity":2,"pricePerSeat":{"amountMinor":1500,"currency":"MXN"}}""",
                ct, editKey))
            {
                Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
                Assert.Equal("true", Header(replay, "Idempotency-Replayed"));
                var replayBody = JsonDocument.Parse(await replay.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(2, replayBody.GetProperty("version").GetInt64());
            }

            using (var stale = await PatchJsonAsync(owner, $"/api/v1/trips/{tripId}",
                $$"""{"expectedVersion":1,"command":"EDIT","capacity":1}""", ct, NewKey()))
            {
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                Assert.Equal("VERSION_CONFLICT", await CodeAsync(stale));
            }
            using (var reschedule = await PatchJsonAsync(owner, $"/api/v1/trips/{tripId}",
                """{"expectedVersion":2,"command":"ACTIVATE"}""", ct, NewKey()))
            {
                Assert.Equal(HttpStatusCode.Conflict, reschedule.StatusCode);
                Assert.Equal("RESCHEDULE_NOT_ENABLED", await CodeAsync(reschedule));
            }

            // A passenger creates a booking with the accepted conditions version.
            var bookingKey = NewKey();
            using (var booking = await CreateBookingAsync(passenger, tripId, seats: 1,
                pickupId, acceptedVersion: 2, bookingKey, ct))
            {
                Assert.Equal(HttpStatusCode.Created, booking.StatusCode);
                var body = JsonDocument.Parse(await booking.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(1, body.GetProperty("seats").GetInt32());
                Assert.Equal("CONFIRMED", body.GetProperty("status").GetString());
            }
            using (var duplicate = await CreateBookingAsync(passenger, tripId, seats: 1,
                pickupId, acceptedVersion: 2, NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
                Assert.Equal("DUPLICATE_ACTIVE_BOOKING", await CodeAsync(duplicate));
            }
            using (var staleConditions = await CreateBookingAsync(stranger, tripId, seats: 1,
                pickupId, acceptedVersion: 1, NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, staleConditions.StatusCode);
                Assert.Equal("CONDITIONS_CHANGED", await CodeAsync(staleConditions));
            }
            using (var tooMany = await CreateBookingAsync(stranger, tripId, seats: 2,
                pickupId, acceptedVersion: 2, NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, tooMany.StatusCode);
                Assert.Equal("INSUFFICIENT_SEATS", await CodeAsync(tooMany));
            }
            using (var busy = await PatchJsonAsync(owner, $"/api/v1/trips/{tripId}",
                """{"expectedVersion":3,"command":"EDIT","capacity":1}""", ct, NewKey()))
            {
                Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
                Assert.Equal("TRIP_HAS_ACTIVE_BOOKINGS", await CodeAsync(busy));
            }
            using (var selfBooking = await CreateBookingAsync(owner, tripId, seats: 1,
                pickupId, acceptedVersion: 2, NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, selfBooking.StatusCode);
            }

            var bookingId = (await ItemsAsync(passenger, "/api/v1/bookings/me", ct))
                .Single().GetProperty("bookingId").GetString()!;
            var cancelBookingKey = NewKey();
            using (var cancel = await CancelAsync(passenger, $"/api/v1/bookings/{bookingId}/cancel",
                cancelBookingKey, ct))
            {
                Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
            }
            using (var replayCancel = await CancelAsync(passenger, $"/api/v1/bookings/{bookingId}/cancel",
                cancelBookingKey, ct))
            {
                Assert.Equal(HttpStatusCode.NoContent, replayCancel.StatusCode);
                Assert.Equal("true", Header(replayCancel, "Idempotency-Replayed"));
            }
            using (var again = await CancelAsync(passenger, $"/api/v1/bookings/{bookingId}/cancel",
                NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
                Assert.Equal("CANCELLATION_NOT_ALLOWED", await CodeAsync(again));
            }

            // Capacity is restored: a fresh booking fits and the trip can be cancelled with
            // its active booking, atomically and idempotently.
            using (var second = await CreateBookingAsync(passenger, tripId, seats: 2,
                pickupId, acceptedVersion: 2, NewKey(), ct))
                Assert.Equal(HttpStatusCode.Created, second.StatusCode);

            var tripCancelKey = NewKey();
            using (var cancelled = await PostJsonAsync(owner, $"/api/v1/trips/{tripId}/cancel",
                """{"expectedVersion":5,"reasonCode":"DRIVER_UNAVAILABLE"}""", ct, tripCancelKey))
            {
                Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
                var body = JsonDocument.Parse(await cancelled.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal("CANCELLED", body.GetProperty("status").GetString());
                Assert.Equal(6, body.GetProperty("version").GetInt64());
                Assert.Equal(1, body.GetProperty("cancelledBookings").GetInt32());
            }
            using (var replayTripCancel = await PostJsonAsync(owner, $"/api/v1/trips/{tripId}/cancel",
                """{"expectedVersion":5,"reasonCode":"DRIVER_UNAVAILABLE"}""", ct, tripCancelKey))
            {
                Assert.Equal(HttpStatusCode.OK, replayTripCancel.StatusCode);
                Assert.Equal("true", Header(replayTripCancel, "Idempotency-Replayed"));
            }
            using (var rescheduleCancel = await PostJsonAsync(owner, $"/api/v1/trips/{tripId}/cancel",
                """{"expectedVersion":6,"reasonCode":"RESCHEDULE","replacementTripInstanceId":"replacement"}""",
                ct, NewKey()))
            {
                Assert.Equal(HttpStatusCode.Conflict, rescheduleCancel.StatusCode);
                Assert.Equal("RESCHEDULE_NOT_ENABLED", await CodeAsync(rescheduleCancel));
            }
            using (var foreign = await PatchJsonAsync(stranger, $"/api/v1/trips/{tripId}",
                """{"expectedVersion":6,"command":"EDIT","capacity":1}""", ct, NewKey()))
            {
                Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
            }

            // The read model agrees with the writes.
            using (var tripRead = await owner.GetAsync($"/api/v1/trips/{tripId}", ct))
            {
                Assert.Equal(HttpStatusCode.OK, tripRead.StatusCode);
                var body = JsonDocument.Parse(await tripRead.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal("CANCELLED", body.GetProperty("status").GetString());
                Assert.Equal(0, body.GetProperty("occupiedSeats").GetInt32());
            }
            var mine = await ItemsAsync(passenger, "/api/v1/bookings/me", ct);
            Assert.Equal(2, mine.Length);
            Assert.All(mine, booking => Assert.Equal("CANCELLED",
                booking.GetProperty("status").GetString()));
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task RemainingWriteFlagsStayClosedByDefault()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rutitas_recurring_flags_test_{Guid.NewGuid():N}";
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var client = configured.CreateClient();
            await SignInAsync(client);

            foreach (var (method, path, body) in new[]
            {
                ("PATCH", "/api/v1/trips/trip1", """{"expectedVersion":1,"command":"EDIT","capacity":1}"""),
                ("POST", "/api/v1/trips/trip1/cancel", """{"expectedVersion":1,"reasonCode":"OTHER"}"""),
                ("POST", "/api/v1/trips/trip1/bookings", """{"seats":1,"pickupPointId":"pickup1","acceptedConditionsVersion":1}""")
            })
            {
                using var response = await SendAsync(client, new HttpMethod(method), path, body, ct);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
            using (var response = await CancelAsync(client, "/api/v1/bookings/booking1/cancel", NewKey(), ct))
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    private static async Task<string> SeedVehicleAsync(IMongoDatabase db, string ownerId, CancellationToken ct)
    {
        var vehicleId = "veh_" + Guid.NewGuid().ToString("N");
        await db.GetCollection<BsonDocument>("vehicles").InsertOneAsync(new BsonDocument
        {
            { "_id", vehicleId },
            { "ownerUserId", ownerId },
            { "make", "Nissan" },
            { "model", "Versa" },
            { "color", "Gris" },
            { "declaredPassengerSeats", 2 },
            { "enabledPassengerSeats", 2 },
            { "status", "verified" },
            { "version", 1L }
        }, cancellationToken: ct);
        return vehicleId;
    }

    private static async Task<JsonElement> CreatePublicationAsync(HttpClient client, CancellationToken ct)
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
            defaultCapacity = 2,
            defaultPricePerSeat = new { amountMinor = 1200, currency = "MXN" },
            defaultOperationalDurationMinutes = 60,
            defaultWaitMinutes = 5,
            pickupPoints = new[] { new { location, order = 0 } }
        });
        using var response = await PostJsonAsync(client, "/api/v1/published-routes", json, ct, NewKey());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<JsonElement> CreateTripAsync(HttpClient client, string publicationId,
        string pickupId, string vehicleId, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new
        {
            serviceDate = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd"),
            departureLocalTime = "09:00",
            capacity = 2,
            operationalDurationMinutes = 60,
            waitMinutes = 5,
            pricePerSeat = new { amountMinor = 1200, currency = "MXN" },
            vehicleId,
            pickupPointIds = new[] { pickupId },
            mode = "SCHEDULED"
        });
        using var response = await PostJsonAsync(client, $"/api/v1/published-routes/{publicationId}/trips",
            json, ct, NewKey());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static Task<HttpResponseMessage> CreateBookingAsync(HttpClient client, string tripId,
        int seats, string pickupId, long acceptedVersion, string key, CancellationToken ct) =>
        PostJsonAsync(client, $"/api/v1/trips/{tripId}/bookings",
            JsonSerializer.Serialize(new { seats, pickupPointId = pickupId, acceptedConditionsVersion = acceptedVersion }),
            ct, key);

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, string path, string key,
        CancellationToken ct) => SendAsync(client, HttpMethod.Post, path, null, ct, key);

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path,
        string? json, CancellationToken ct, string? key = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return client.SendAsync(request, ct);
    }

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path, string json,
        CancellationToken ct, string? key = null) => SendAsync(client, HttpMethod.Post, path, json, ct, key);

    private static Task<HttpResponseMessage> PatchJsonAsync(HttpClient client, string path, string json,
        CancellationToken ct, string? key = null) => SendAsync(client, HttpMethod.Patch, path, json, ct, key);

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string path, CancellationToken ct)
    {
        using var response = await client.GetAsync(path, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
            .GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToArray();
    }

    private static string NewKey() => "idem_" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        return root.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<string> SignInAsync(HttpClient client)
    {
        var email = $"writer-{Guid.NewGuid():N}@example.test";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = SyntheticPassword, displayName = "Synthetic write test" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = SyntheticPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", body.RootElement.GetProperty("accessToken").GetString());
        return body.RootElement.GetProperty("user").GetProperty("id").GetString()!;
    }

    private const string SyntheticPassword = "SyntheticTestPassword123!";
}
