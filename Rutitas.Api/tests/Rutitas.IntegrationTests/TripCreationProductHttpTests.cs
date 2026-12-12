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
                        ["Recurring:EnableTripReschedule"] = "true",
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

            // PREPARED requires an existing owner/publication-linked occurrence and remains hidden from passengers.
            var preparedKey = NewKey();
            var preparedBody = TripJson(pickupId, mode: "PREPARED", replacementTripInstanceId: tripId,
                departureLocalTime: "11:00");
            using (var prepared = await PostTripAsync(client, publicationId, preparedBody, preparedKey, ct))
            {
                Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
                var body = JsonDocument.Parse(await prepared.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal("PREPARED", body.GetProperty("status").GetString());
                Assert.False(body.GetProperty("bookingEnabled").GetBoolean());
                Assert.Equal(tripId, body.GetProperty("replacesTripInstanceId").GetString());
                Assert.Equal("false", Header(prepared, "Idempotency-Replayed"));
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

            Assert.Equal(2L, await db.GetCollection<BsonDocument>("recurringTrips")
                .CountDocumentsAsync(new BsonDocument("publication", publicationId), cancellationToken: ct));

            using (var replayPrepared = await PostTripAsync(client, publicationId, preparedBody, preparedKey, ct))
            {
                Assert.Equal(HttpStatusCode.Created, replayPrepared.StatusCode);
                Assert.Equal("true", Header(replayPrepared, "Idempotency-Replayed"));
                var replayBody = JsonDocument.Parse(await replayPrepared.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal("PREPARED", replayBody.GetProperty("status").GetString());
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task RescheduleCancelsOriginalAtomicallyAndActivatesReplacementWithoutTransferringBookings()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rutitas_trip_reschedule_test_{Guid.NewGuid():N}";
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
                        ["Recurring:EnableTripEdit"] = "true",
                        ["Recurring:EnableTripCancel"] = "true",
                        ["Recurring:EnableTripReschedule"] = "true",
                        ["Recurring:EnableBookingCreate"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var owner = configured.CreateClient();
            using var passenger = configured.CreateClient();
            using var stranger = configured.CreateClient();
            var ownerId = await SignInAsync(owner);
            await SignInAsync(passenger);
            await SignInAsync(stranger);
            var publication = await CreatePublicationAsync(owner);
            var publicationId = publication.GetProperty("publishedRouteId").GetString()!;
            var pickupId = publication.GetProperty("pickupPoints")[0].GetProperty("pickupPointId").GetString()!;
            await SeedVehicleAsync(db, "v1", ownerId, 3, "verified", ct);

            var day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3));
            var originalBody = TripJson(pickupId, serviceDate: day, departureLocalTime: "09:00");
            using var originalResponse = await PostTripAsync(owner, publicationId, originalBody, NewKey(), ct);
            Assert.Equal(HttpStatusCode.Created, originalResponse.StatusCode);
            var original = JsonDocument.Parse(await originalResponse.Content.ReadAsStringAsync()).RootElement.Clone();
            var originalId = original.GetProperty("tripInstanceId").GetString()!;

            using var bookingResponse = await CreateBookingAsync(passenger, originalId, pickupId, 1, NewKey(), ct);
            Assert.Equal(HttpStatusCode.Created, bookingResponse.StatusCode);
            var originalBooking = await db.GetCollection<BsonDocument>("recurringBookings")
                .Find(new BsonDocument("trip", originalId)).SingleAsync(ct);
            using var bookingPayload = JsonDocument.Parse(originalBooking["payload"].AsString);
            var acceptedConditions = bookingPayload.RootElement.GetProperty("acceptedConditions").GetRawText();

            var replacementBody = TripJson(pickupId, mode: "PREPARED", replacementTripInstanceId: originalId,
                serviceDate: day, departureLocalTime: "11:00");
            var prepareKey = NewKey();
            using var preparedResponse = await PostTripAsync(owner, publicationId, replacementBody, prepareKey, ct);
            Assert.Equal(HttpStatusCode.Created, preparedResponse.StatusCode);
            var prepared = JsonDocument.Parse(await preparedResponse.Content.ReadAsStringAsync()).RootElement.Clone();
            var replacementId = prepared.GetProperty("tripInstanceId").GetString()!;
            Assert.Equal("PREPARED", prepared.GetProperty("status").GetString());
            Assert.False(prepared.GetProperty("bookingEnabled").GetBoolean());
            Assert.Equal(originalId, prepared.GetProperty("replacesTripInstanceId").GetString());

            using (var hidden = await passenger.GetAsync($"/api/v1/trips/{replacementId}", ct))
                Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            using (var bookingWhilePrepared = await CreateBookingAsync(passenger, replacementId, pickupId, 1, NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, bookingWhilePrepared.StatusCode);
                Assert.Equal("TRIP_NOT_BOOKABLE", await CodeAsync(bookingWhilePrepared));
            }

            using (var unauthorized = await PatchTripAsync(stranger, replacementId,
                """{"expectedVersion":1,"command":"DISCARD"}""", NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unauthorized.StatusCode);
                Assert.Equal("NOT_FOUND", await CodeAsync(unauthorized));
            }
            var observedBeforeCancel = await GetTripAsync(owner, originalId, ct);
            var observedVersion = observedBeforeCancel.GetProperty("version").GetInt64();
            using (var missingLink = await PostJsonAsync(owner,
                $"/api/v1/trips/{originalId}/cancel",
                JsonSerializer.Serialize(new { expectedVersion = observedVersion, reasonCode = "RESCHEDULE" }), NewKey(), ct))
                Assert.Equal(HttpStatusCode.BadRequest, missingLink.StatusCode);
            using (var unknownLink = await PostJsonAsync(owner,
                $"/api/v1/trips/{originalId}/cancel",
                JsonSerializer.Serialize(new { expectedVersion = observedVersion, reasonCode = "RESCHEDULE",
                    replacementTripInstanceId = "unknown-trip-instance-001" }),
                NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unknownLink.StatusCode);
                Assert.Equal("NOT_FOUND", await CodeAsync(unknownLink));
            }
            using (var stale = await PostJsonAsync(owner, $"/api/v1/trips/{originalId}/cancel",
                $$"""{"expectedVersion":1,"reasonCode":"RESCHEDULE","replacementTripInstanceId":"{{replacementId}}"}""",
                NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                Assert.Equal("VERSION_CONFLICT", await CodeAsync(stale));
            }

            var currentOriginal = await GetTripAsync(owner, originalId, ct);
            var currentVersion = currentOriginal.GetProperty("version").GetInt64();
            var cancelBody = JsonSerializer.Serialize(new
            {
                expectedVersion = currentVersion,
                reasonCode = "RESCHEDULE",
                replacementTripInstanceId = replacementId
            });
            var cancelKey = NewKey();
            var cancellationEventId = originalBooking["_id"].AsString + ":cancelled";
            await db.GetCollection<BsonDocument>("recurringBookingEvents").InsertOneAsync(new BsonDocument
            {
                { "_id", cancellationEventId }, { "booking", originalBooking["_id"].AsString },
                { "trip", originalId }, { "reason", "SYNTHETIC_CONFLICT" }, { "at", DateTimeOffset.UtcNow.ToUnixTimeSeconds() }
            }, cancellationToken: ct);
            using (var abortedCancel = await PostJsonAsync(owner, $"/api/v1/trips/{originalId}/cancel",
                cancelBody, cancelKey, ct))
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, abortedCancel.StatusCode);
                Assert.Equal("RESULT_UNKNOWN", await CodeAsync(abortedCancel));
            }
            var afterAbortedTrip = await db.GetCollection<BsonDocument>("recurringTrips")
                .Find(new BsonDocument("_id", originalId)).SingleAsync(ct);
            using (var payload = JsonDocument.Parse(afterAbortedTrip["payload"].AsString))
            {
                Assert.Equal("SCHEDULED", payload.RootElement.GetProperty("status").GetString());
                Assert.Equal(1, payload.RootElement.GetProperty("occupied").GetInt32());
            }
            Assert.Equal("CONFIRMED", (await db.GetCollection<BsonDocument>("recurringBookings")
                .Find(new BsonDocument("_id", originalBooking["_id"])).SingleAsync(ct))["status"].AsString);
            await db.GetCollection<BsonDocument>("recurringBookingEvents")
                .DeleteOneAsync(new BsonDocument("_id", cancellationEventId), ct);
            using (var cancel = await PostJsonAsync(owner, $"/api/v1/trips/{originalId}/cancel",
                cancelBody, cancelKey, ct))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
                using var result = JsonDocument.Parse(await cancel.Content.ReadAsStringAsync());
                Assert.Equal(1, result.RootElement.GetProperty("cancelledBookings").GetInt32());
                Assert.Equal(1, result.RootElement.GetProperty("eventsRecorded").GetInt32());
                Assert.False(result.RootElement.TryGetProperty("passengerId", out _));
            }

            var cancelledOriginal = await db.GetCollection<BsonDocument>("recurringTrips")
                .Find(new BsonDocument("_id", originalId)).SingleAsync(ct);
            using (var payload = JsonDocument.Parse(cancelledOriginal["payload"].AsString))
            {
                Assert.Equal("CANCELLED", payload.RootElement.GetProperty("status").GetString());
                Assert.Equal(0, payload.RootElement.GetProperty("occupied").GetInt32());
                Assert.Equal(replacementId, payload.RootElement.GetProperty("replacement").GetString());
            }
            var cancelledBooking = await db.GetCollection<BsonDocument>("recurringBookings")
                .Find(new BsonDocument("_id", originalBooking["_id"])).SingleAsync(ct);
            Assert.Equal("CANCELLED", cancelledBooking["status"].AsString);
            using (var payload = JsonDocument.Parse(cancelledBooking["payload"].AsString))
                Assert.Equal(acceptedConditions,
                    payload.RootElement.GetProperty("acceptedConditions").GetRawText());
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringBookingEvents")
                .CountDocumentsAsync(new BsonDocument("booking", originalBooking["_id"]), cancellationToken: ct));
            Assert.Equal(0L, await db.GetCollection<BsonDocument>("recurringBookings")
                .CountDocumentsAsync(new BsonDocument("trip", replacementId), cancellationToken: ct));

            using (var replayCancel = await PostJsonAsync(owner, $"/api/v1/trips/{originalId}/cancel",
                cancelBody, cancelKey, ct))
            {
                Assert.Equal(HttpStatusCode.OK, replayCancel.StatusCode);
                Assert.Equal("true", Header(replayCancel, "Idempotency-Replayed"));
            }
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringBookingEvents")
                .CountDocumentsAsync(new BsonDocument("booking", originalBooking["_id"]), cancellationToken: ct));

            var activateBody = """{"expectedVersion":1,"command":"ACTIVATE"}""";
            var activateKey = NewKey();
            using (var activate = await PatchTripAsync(owner, replacementId, activateBody, activateKey, ct))
            {
                Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
                using var result = JsonDocument.Parse(await activate.Content.ReadAsStringAsync());
                Assert.Equal("SCHEDULED", result.RootElement.GetProperty("status").GetString());
                Assert.Equal(2, result.RootElement.GetProperty("conditionsVersion").GetInt64());
                Assert.Equal(0, result.RootElement.GetProperty("occupiedSeats").GetInt32());
                Assert.True(result.RootElement.GetProperty("bookingEnabled").GetBoolean());
            }
            using (var replayActivate = await PatchTripAsync(owner, replacementId, activateBody, activateKey, ct))
            {
                Assert.Equal(HttpStatusCode.OK, replayActivate.StatusCode);
                Assert.Equal("true", Header(replayActivate, "Idempotency-Replayed"));
            }
            using (var replayPrepare = await PostTripAsync(owner, publicationId, replacementBody, prepareKey, ct))
            {
                Assert.Equal(HttpStatusCode.Created, replayPrepare.StatusCode);
                Assert.Equal("true", Header(replayPrepare, "Idempotency-Replayed"));
                using var historic = JsonDocument.Parse(await replayPrepare.Content.ReadAsStringAsync());
                Assert.Equal("PREPARED", historic.RootElement.GetProperty("status").GetString());
                Assert.Equal(1, historic.RootElement.GetProperty("version").GetInt64());
            }
            var currentReplacement = await GetTripAsync(owner, replacementId, ct);
            Assert.Equal("SCHEDULED", currentReplacement.GetProperty("status").GetString());
            using (var voluntary = await CreateBookingAsync(passenger, replacementId, pickupId, 2, NewKey(), ct))
                Assert.Equal(HttpStatusCode.Created, voluntary.StatusCode);
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("recurringBookings")
                .CountDocumentsAsync(new BsonDocument("trip", replacementId), cancellationToken: ct));
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task ActivationRevalidatesConflictsAndCanRetryWithANewIntentOrDiscard()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rt_m05_conflict_{Guid.NewGuid():N}";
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
                        ["Recurring:EnableTripEdit"] = "true",
                        ["Recurring:EnableTripCancel"] = "true",
                        ["Recurring:EnableTripReschedule"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var owner = configured.CreateClient();
            var ownerId = await SignInAsync(owner);
            var publication = await CreatePublicationAsync(owner);
            var publicationId = publication.GetProperty("publishedRouteId").GetString()!;
            var pickupId = publication.GetProperty("pickupPoints")[0].GetProperty("pickupPointId").GetString()!;
            await SeedVehicleAsync(db, "v1", ownerId, 3, "verified", ct);
            var day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3));

            var original = await CreateTripResultAsync(owner, publicationId,
                TripJson(pickupId, serviceDate: day, departureLocalTime: "09:00"), ct);
            var originalId = original.GetProperty("tripInstanceId").GetString()!;
            var preparedBody = TripJson(pickupId, mode: "PREPARED", replacementTripInstanceId: originalId,
                serviceDate: day, departureLocalTime: "11:00");
            var prepared = await CreateTripResultAsync(owner, publicationId, preparedBody, ct);
            var preparedId = prepared.GetProperty("tripInstanceId").GetString()!;

            var blockerBody = TripJson(pickupId, serviceDate: day, departureLocalTime: "10:50");
            var blocker = await CreateTripResultAsync(owner, publicationId, blockerBody, ct);
            var blockerId = blocker.GetProperty("tripInstanceId").GetString()!;

            using (var cancel = await PostJsonAsync(owner, $"/api/v1/trips/{originalId}/cancel",
                JsonSerializer.Serialize(new { expectedVersion = 1, reasonCode = "RESCHEDULE", replacementTripInstanceId = preparedId }),
                NewKey(), ct))
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

            using (var failedActivation = await PatchTripAsync(owner, preparedId,
                """{"expectedVersion":1,"command":"ACTIVATE"}""", NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, failedActivation.StatusCode);
                Assert.Equal("DRIVER_SCHEDULE_CONFLICT", await CodeAsync(failedActivation));
            }
            var stillPrepared = await GetTripAsync(owner, preparedId, ct);
            Assert.Equal("PREPARED", stillPrepared.GetProperty("status").GetString());
            var remainsCancelled = await GetTripAsync(owner, originalId, ct);
            Assert.Equal("CANCELLED", remainsCancelled.GetProperty("status").GetString());

            using (var cancelBlocker = await PostJsonAsync(owner, $"/api/v1/trips/{blockerId}/cancel",
                """{"expectedVersion":1,"reasonCode":"OTHER"}""", NewKey(), ct))
                Assert.Equal(HttpStatusCode.OK, cancelBlocker.StatusCode);
            using (var retry = await PatchTripAsync(owner, preparedId,
                """{"expectedVersion":1,"command":"ACTIVATE"}""", NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
                using var body = JsonDocument.Parse(await retry.Content.ReadAsStringAsync());
                Assert.Equal("SCHEDULED", body.RootElement.GetProperty("status").GetString());
            }
            Assert.Equal("CANCELLED", (await GetTripAsync(owner, originalId, ct))
                .GetProperty("status").GetString());

            var secondOriginal = await CreateTripResultAsync(owner, publicationId,
                TripJson(pickupId, serviceDate: day, departureLocalTime: "14:00"), ct);
            var secondOriginalId = secondOriginal.GetProperty("tripInstanceId").GetString()!;
            var discarded = await CreateTripResultAsync(owner, publicationId,
                TripJson(pickupId, mode: "PREPARED", replacementTripInstanceId: secondOriginalId,
                    serviceDate: day, departureLocalTime: "16:00"), ct);
            var discardedId = discarded.GetProperty("tripInstanceId").GetString()!;
            using (var discard = await PatchTripAsync(owner, discardedId,
                """{"expectedVersion":1,"command":"DISCARD"}""", NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.OK, discard.StatusCode);
                using var result = JsonDocument.Parse(await discard.Content.ReadAsStringAsync());
                Assert.Equal("DISCARDED", result.RootElement.GetProperty("status").GetString());
                Assert.False(result.RootElement.GetProperty("bookingEnabled").GetBoolean());
            }
            Assert.Equal("SCHEDULED", (await GetTripAsync(owner, secondOriginalId, ct))
                .GetProperty("status").GetString());
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task ConcurrentActivationHasOneWinnerAndNeverReactivatesTheOriginal()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rt_m05_race_{Guid.NewGuid():N}";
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
                        ["Recurring:EnableTripEdit"] = "true",
                        ["Recurring:EnableTripCancel"] = "true",
                        ["Recurring:EnableTripReschedule"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var owner = configured.CreateClient();
            var ownerId = await SignInAsync(owner);
            var publication = await CreatePublicationAsync(owner);
            var publicationId = publication.GetProperty("publishedRouteId").GetString()!;
            var pickupId = publication.GetProperty("pickupPoints")[0].GetProperty("pickupPointId").GetString()!;
            await SeedVehicleAsync(db, "v1", ownerId, 3, "verified", ct);
            var day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3));
            var original = await CreateTripResultAsync(owner, publicationId,
                TripJson(pickupId, serviceDate: day, departureLocalTime: "09:00"), ct);
            var originalId = original.GetProperty("tripInstanceId").GetString()!;
            var prepared = await CreateTripResultAsync(owner, publicationId,
                TripJson(pickupId, mode: "PREPARED", replacementTripInstanceId: originalId,
                    serviceDate: day, departureLocalTime: "11:00"), ct);
            var replacementId = prepared.GetProperty("tripInstanceId").GetString()!;
            using (var cancel = await PostJsonAsync(owner, $"/api/v1/trips/{originalId}/cancel",
                JsonSerializer.Serialize(new { expectedVersion = 1, reasonCode = "RESCHEDULE",
                    replacementTripInstanceId = replacementId }), NewKey(), ct))
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

            const string activate = """{"expectedVersion":1,"command":"ACTIVATE"}""";
            var responses = await Task.WhenAll(
                PatchTripAsync(owner, replacementId, activate, NewKey(), ct),
                PatchTripAsync(owner, replacementId, activate, NewKey(), ct));
            try
            {
                Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
                var conflict = Assert.Single(responses,
                    response => response.StatusCode == HttpStatusCode.Conflict);
                Assert.Equal("VERSION_CONFLICT", await CodeAsync(conflict));
            }
            finally
            {
                foreach (var response in responses) response.Dispose();
            }

            Assert.Equal("SCHEDULED", (await GetTripAsync(owner, replacementId, ct))
                .GetProperty("status").GetString());
            Assert.Equal("CANCELLED", (await GetTripAsync(owner, originalId, ct))
                .GetProperty("status").GetString());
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

    [Fact]
    public async Task RescheduleRemainsDisabledByDefaultEvenWhenOtherWriteGatesAreEnabled()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rt_m05_flags_{Guid.NewGuid():N}";
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Recurring:EnableWrites"] = "true",
                        ["Recurring:EnableTripEdit"] = "true",
                        ["Recurring:EnableTripCancel"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var client = configured.CreateClient();
            await SignInAsync(client);
            var preparedBody = TripJson("pickup001", mode: "PREPARED", replacementTripInstanceId: "original001");
            using (var prepared = await PostTripAsync(client, "publication001", preparedBody, NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, prepared.StatusCode);
                Assert.Equal("RESCHEDULE_NOT_ENABLED", await CodeAsync(prepared));
            }
            using (var activate = await PatchTripAsync(client, "replacement001",
                """{"expectedVersion":1,"command":"ACTIVATE"}""", NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, activate.StatusCode);
                Assert.Equal("RESCHEDULE_NOT_ENABLED", await CodeAsync(activate));
            }
            using (var cancel = await PostJsonAsync(client, "/api/v1/trips/original001/cancel",
                """{"expectedVersion":1,"reasonCode":"RESCHEDULE","replacementTripInstanceId":"replacement001"}""",
                NewKey(), ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
                Assert.Equal("RESCHEDULE_NOT_ENABLED", await CodeAsync(cancel));
            }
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
        string mode = "SCHEDULED", string? replacementTripInstanceId = null,
        string departureLocalTime = "09:00", DateOnly? serviceDate = null)
    {
        var date = serviceDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        var trip = new Dictionary<string, object?>
        {
            ["serviceDate"] = date.ToString("yyyy-MM-dd"),
            ["departureLocalTime"] = departureLocalTime,
            ["capacity"] = capacity,
            ["operationalDurationMinutes"] = 60,
            ["waitMinutes"] = 5,
            ["pricePerSeat"] = new { amountMinor = 1200, currency = "MXN" },
            ["vehicleId"] = vehicleId,
            ["pickupPointIds"] = new[] { pickupId },
            ["mode"] = mode
        };
        if (replacementTripInstanceId is not null)
            trip["replacesTripInstanceId"] = replacementTripInstanceId;
        return JsonSerializer.Serialize(trip);
    }

    private static string NewKey() => "idem_" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];

    private static Task<HttpResponseMessage> PostTripAsync(HttpClient client, string publicationId,
        string json, string key, CancellationToken ct) =>
        PostJsonAsync(client, $"/api/v1/published-routes/{publicationId}/trips", json, key, ct);

    private static async Task<JsonElement> CreateTripResultAsync(HttpClient client, string publicationId,
        string body, CancellationToken ct)
    {
        using var response = await PostTripAsync(client, publicationId, body, NewKey(), ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<JsonElement> GetTripAsync(HttpClient client, string tripId, CancellationToken ct)
    {
        using var response = await client.GetAsync($"/api/v1/trips/{tripId}", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static Task<HttpResponseMessage> PatchTripAsync(HttpClient client, string tripId,
        string json, string key, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/trips/{tripId}")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return client.SendAsync(request, ct);
    }

    private static Task<HttpResponseMessage> CreateBookingAsync(HttpClient client, string tripId,
        string pickupPointId, long acceptedVersion, string key, CancellationToken ct) =>
        PostJsonAsync(client, $"/api/v1/trips/{tripId}/bookings",
            JsonSerializer.Serialize(new { seats = 1, pickupPointId, acceptedConditionsVersion = acceptedVersion }),
            key, ct);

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
