using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class PublishedRoutesRuntimeHttpTests
{
    [Theory]
    [InlineData(false, HttpStatusCode.NotFound)]
    [InlineData(true, HttpStatusCode.BadRequest)]
    public async Task ReadsUseProductAuthenticationAndFlagWithoutEnablingWrites(
        bool enabled, HttpStatusCode authenticatedReadStatus)
    {
        const string path = "/api/v1/published-routes";
        using var factory = new TestApiFactory();
        using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Recurring:EnableReads"] = enabled.ToString()
                })));
        using var client = configured.CreateClient();

        string[] invalidReads =
        [
            path + "?page=0",
            path + "/invalid!",
            path + "/publication/trips?from=2026-12-08&to=2026-12-07",
            "/api/v1/trips/invalid!",
            "/api/v1/trips/trip/bookings?pageSize=0",
            "/api/v1/bookings/me?page=0"
        ];
        foreach (var route in invalidReads)
        {
            using var anonymous = await client.GetAsync(route);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        // The write route exists but is authenticated and disabled by default.
        using (var anonymousCreate = await client.PostAsJsonAsync(path, new { }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousCreate.StatusCode);
        }
        using (var anonymousUpdate = await client.PatchAsJsonAsync(path + "/publication", new { }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousUpdate.StatusCode);
        }

        await SignInAsync(client);

        foreach (var route in invalidReads)
        {
            using var invalid = await client.GetAsync(route);
            Assert.Equal(authenticatedReadStatus, invalid.StatusCode);
        }

        // Registered but disabled: authenticated create resolves to 404, never a mutation.
        using (var disabledCreate = await client.PostAsJsonAsync(path, new { }))
        {
            Assert.Equal(HttpStatusCode.NotFound, disabledCreate.StatusCode);
        }
        using (var disabledUpdate = await client.PatchAsJsonAsync(path + "/publication", new { }))
        {
            Assert.Equal(HttpStatusCode.NotFound, disabledUpdate.StatusCode);
        }
        // Trip creation is registered in the product runtime but gated by the same write
        // flag, so it resolves to 404 rather than a mutation while writes stay disabled.
        using (var disabledTripCreate = await client.PostAsJsonAsync(path + "/publication/trips", new { }))
        {
            Assert.Equal(HttpStatusCode.NotFound, disabledTripCreate.StatusCode);
        }
        // Booking and trip-write routes are registered but their own flags stay closed, so
        // they resolve to 404 and never reach a mutation.
        using (var bookingCreate = await client.PostAsJsonAsync("/api/v1/trips/trip/bookings", new { }))
        {
            Assert.Equal(HttpStatusCode.NotFound, bookingCreate.StatusCode);
        }
        using var cancel = await client.PostAsJsonAsync("/api/v1/bookings/booking/cancel", new { });
        Assert.Equal(HttpStatusCode.NotFound, cancel.StatusCode);
    }

    [Fact]
    public async Task SixReadsReturnScopedProjectionsFromLocalMongo()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        Assert.Equal("mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0", uri);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + "&serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);
        Assert.True(hello["isWritablePrimary"].AsBoolean);
        var name = $"rutitas_recurring_reads_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Recurring:EnableReads"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var driver = configured.CreateClient();
            using var passenger = configured.CreateClient();
            var owner = await SignInAsync(driver);
            var rider = await SignInAsync(passenger);
            var now = DateTimeOffset.UtcNow;
            var upcoming = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1).AddHours(14), TimeSpan.Zero);
            var past = upcoming.AddDays(-2);
            var publicationId = await SeedAsync(db, owner, rider, upcoming, past, ct);

            Assert.Single((await passenger.GetFromJsonAsync<JsonElement>("/api/v1/published-routes", ct)).GetProperty("items").EnumerateArray());
            var publication = await passenger.GetFromJsonAsync<JsonElement>($"/api/v1/published-routes/{publicationId}", ct);
            Assert.Equal("VISIBLE", publication.GetProperty("projection").GetString());
            Assert.Single((await passenger.GetFromJsonAsync<JsonElement>(
                $"/api/v1/published-routes/{publicationId}/trips?from={upcoming:yyyy-MM-dd}&to={upcoming:yyyy-MM-dd}", ct))
                .GetProperty("items").EnumerateArray());
            var trip = await passenger.GetFromJsonAsync<JsonElement>("/api/v1/trips/trip", ct);
            Assert.False(trip.GetProperty("bookingEnabled").GetBoolean());
            var own = await passenger.GetFromJsonAsync<JsonElement>("/api/v1/bookings/me", ct);
            var ownBookings = own.GetProperty("items").EnumerateArray()
                .ToDictionary(item => item.GetProperty("bookingId").GetString()!);
            Assert.Equal(2, ownBookings.Count);
            Assert.Equal("trip", ownBookings["booking"].GetProperty("tripInstanceId").GetString());
            Assert.Equal("trip-past", ownBookings["booking-past"].GetProperty("tripInstanceId").GetString());
            Assert.Equal(upcoming, ownBookings["booking"].GetProperty("acceptedConditions")
                .GetProperty("departureAtUtc").GetDateTimeOffset());
            Assert.Equal(past, ownBookings["booking-past"].GetProperty("acceptedConditions")
                .GetProperty("departureAtUtc").GetDateTimeOffset());
            using var denied = await passenger.GetAsync("/api/v1/trips/trip/bookings", ct);
            Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
            var manifest = await driver.GetFromJsonAsync<JsonElement>("/api/v1/trips/trip/bookings", ct);
            Assert.Equal(rider, manifest.GetProperty("items")[0].GetProperty("passengerId").GetString());
            Assert.Empty((await driver.GetFromJsonAsync<JsonElement>("/api/v1/bookings/me", ct)).GetProperty("items").EnumerateArray());
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    private static async Task<string> SignInAsync(HttpClient client)
    {
        var email = $"recurring-{Guid.NewGuid():N}@example.test";
        const string password = "SyntheticTestPassword123!";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password, displayName = "Synthetic publications test" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var response = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", response.RootElement.GetProperty("accessToken").GetString());
        return response.RootElement.GetProperty("user").GetProperty("id").GetString()!;
    }

    private static async Task<string> SeedAsync(IMongoDatabase db, string owner, string passenger,
        DateTimeOffset departure, DateTimeOffset pastDeparture, CancellationToken ct)
    {
        var origin = new PublicationLocation("Origen QA", 19, -99);
        var destination = new PublicationLocation("Destino QA", 20, -99);
        var price = new PublicationMoney(1200, "MXN");
        var vehicle = new { vehiclePublicId = "vehicle", make = "QA", model = "QA", color = "Azul", enabledPassengerSeats = 3 };
        var created = departure.AddDays(-1).UtcDateTime;
        var pastCreated = pastDeparture.AddDays(-1).UtcDateTime;
        var publication = PublicationService.PrepareCreation(owner, new CreatePublication(
            null, origin, destination, false, [], "08:00", "America/Mexico_City",
            3, price, 60, 5, [new PublicationPickupInput(origin, 0)]));
        var store = new MongoPublicationQueries(db);
        var intent = Guid.NewGuid();
        var binding = new CommandBinding(owner, "testing", "CREATE_PUBLICATION", null, new string('a', 64));
        var now = DateTimeOffset.UtcNow;
        var options = new TransactionOptions(writeConcern: WriteConcern.WMajority);
        using (var session = await db.Client.StartSessionAsync(cancellationToken: ct))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => store.RecordCreationInTransactionAsync(session, intent, binding, publication, now, ct));

            var createdReceipt = await session.WithTransactionAsync((transaction, token) =>
                store.RecordCreationInTransactionAsync(transaction, intent, binding, publication, now, token), options, ct);
            Assert.Equal(new PublicationCreationReceipt(publication.PublishedRouteId, false), createdReceipt);

            var retry = publication with { PublishedRouteId = Guid.NewGuid().ToString("N") };
            var replay = await session.WithTransactionAsync((transaction, token) =>
                store.RecordCreationInTransactionAsync(transaction, intent, binding, retry, now, token), options, ct);
            Assert.Equal(new PublicationCreationReceipt(publication.PublishedRouteId, true), replay);

            var differentBody = binding with { Fingerprint = new string('b', 64) };
            var conflict = await Assert.ThrowsAsync<PublicationRuleException>(() =>
                session.WithTransactionAsync((transaction, token) =>
                    store.RecordCreationInTransactionAsync(transaction, intent, differentBody, retry, now, token), options, ct));
            Assert.Equal("IDEMPOTENCY_KEY_REUSED", conflict.Code);

            session.StartTransaction(options);
            var abortedIntent = Guid.NewGuid();
            await store.RecordCreationInTransactionAsync(session, abortedIntent, binding, retry, now, ct);
            await session.AbortTransactionAsync(ct);
            Assert.Null(await store.FindAsync(owner, retry.PublishedRouteId, ct));
            var receiptFilter = new BsonDocument("_id", $"{owner}:testing:{abortedIntent:D}");
            Assert.Equal(0L, await db.GetCollection<BsonDocument>("recurringPublicationCreationReceipts")
                .CountDocumentsAsync(receiptFilter, cancellationToken: ct));
        }
        var pickup = publication.PickupPoints[0];
        var trip = new
        {
            id = "trip", publication = publication.PublishedRouteId, owner, vehicleId = "vehicle", serviceDate = $"{departure:yyyy-MM-dd}",
            departureLocalTime = "08:00", departure, capacity = 3, duration = 60, wait = 5, price, origin, destination,
            pickups = new[] { pickup }, vehicle, driverPublicId = "driver", driverName = "Conductor QA",
            version = 1, conditionsVersion = 1, occupied = 1, status = "SCHEDULED"
        };
        var pastTrip = trip with { id = "trip-past", serviceDate = $"{pastDeparture:yyyy-MM-dd}",
            departure = pastDeparture, status = "COMPLETED" };
        var booking = new
        {
            id = "booking", trip = "trip", passenger, seats = 1, status = "CONFIRMED", createdAtUtc = created,
            cancelledAtUtc = (DateTime?)null,
            acceptedConditions = new
            {
                conditionsVersion = 1, departureAtUtc = departure.UtcDateTime, origin, destination, pickupPoint = pickup,
                pricePerSeat = price, total = price, seats = 1, driver = new { driverPublicId = "driver", displayName = "Conductor QA" },
                vehicle, acceptedAtUtc = created
            }
        };
        var pastBooking = booking with { id = "booking-past", trip = pastTrip.id, createdAtUtc = pastCreated,
            acceptedConditions = booking.acceptedConditions with { departureAtUtc = pastDeparture.UtcDateTime, acceptedAtUtc = pastCreated } };
        await db.GetCollection<BsonDocument>("recurringTrips").InsertManyAsync(new[] { trip, pastTrip }.Select(item =>
            new BsonDocument
            {
                { "_id", item.id }, { "publication", item.publication }, { "owner", item.owner }, { "vehicleId", item.vehicleId },
                { "serviceDate", item.serviceDate }, { "status", item.status }, { "departure", item.departure.ToUnixTimeSeconds() },
                { "payload", JsonSerializer.Serialize(item) }
            }), cancellationToken: ct);
        await db.GetCollection<BsonDocument>("recurringBookings").InsertManyAsync(new[] { booking, pastBooking }.Select(item =>
            new BsonDocument
            {
                { "_id", item.id }, { "trip", item.trip }, { "passenger", item.passenger }, { "status", item.status },
                { "createdAtUtc", item.createdAtUtc }, { "payload", JsonSerializer.Serialize(item) }
            }), cancellationToken: ct);
        return publication.PublishedRouteId;
    }
}
