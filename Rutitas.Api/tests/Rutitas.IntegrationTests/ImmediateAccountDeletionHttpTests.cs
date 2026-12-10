using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Api.Services;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ImmediateAccountDeletionHttpTests
{
    [Theory]
    [InlineData("none")]
    [InlineData("owned")]
    [InlineData("passenger")]
    [InlineData("external")]
    [InlineData("other-passenger")]
    public async Task Delete_RequiresConfirmationAndOnlySucceedsAfterPhysicalDeletion(string fixture)
    {
        var connection = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        Assert.True(ImmediateAccountDeletion.IsIsolatedMongoConnection(connection));
        var databaseName = ImmediateAccountDeletion.DatabasePrefix + Guid.NewGuid().ToString("N");
        var mongo = new MongoClient(connection);
        var database = mongo.GetDatabase(databaseName);

        try
        {
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, config) =>
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MongoDb:ConnectionString"] = connection,
                        ["MongoDb:DatabaseName"] = databaseName,
                        ["Jwt:Issuer"] = "Rutitas.Api",
                        ["Jwt:Audience"] = "Rutitas.Mobile",
                        ["Jwt:SigningKey"] = Convert.ToBase64String(new byte[32]),
                        [ImmediateAccountDeletion.EnabledKey] = "true"
                    }));
            });
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            var credentials = new
            {
                email = $"delete-{Guid.NewGuid():N}@example.test",
                password = "SyntheticPassword123!",
                displayName = "Synthetic account"
            };

            using var registration = await client.PostAsJsonAsync("/api/v1/auth/register", credentials);
            Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
            var loginCredentials = new { credentials.email, credentials.password };
            using var login = await client.PostAsJsonAsync("/api/v1/auth/login", loginCredentials);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", loginBody.RootElement.GetProperty("accessToken").GetString());

            using var unconfirmed = await client.DeleteAsync("/api/v1/users/me");
            Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
            var users = database.GetCollection<BsonDocument>("users");
            Assert.Equal(1, await users.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));

            var userId = loginBody.RootElement.GetProperty("user").GetProperty("id").GetString();
            var publications = database.GetCollection<BsonDocument>("recurringPublications");
            var vehicles = database.GetCollection<BsonDocument>("vehicles");
            var trips = database.GetCollection<BsonDocument>("recurringTrips");
            var bookings = database.GetCollection<BsonDocument>("recurringBookings");
            if (fixture is "owned" or "other-passenger")
            {
                await publications.InsertManyAsync(
                [
                    new BsonDocument { { "_id", "own-publication" }, { "ownerId", userId } },
                    new BsonDocument { { "_id", "other-publication" }, { "ownerId", "another-account" } }
                ]);
                await vehicles.InsertOneAsync(new BsonDocument { { "_id", "vehicle" }, { "ownerUserId", userId } });
                await trips.InsertOneAsync(new BsonDocument
                {
                    { "_id", "trip" }, { "owner", userId }, { "publication", "own-publication" }, { "vehicleId", "vehicle" }
                });
            }

            if (fixture == "external")
            {
                await database.GetCollection<BsonDocument>("profilePhotoMetadata")
                    .InsertOneAsync(new BsonDocument("account", userId));
            }

            if (fixture == "other-passenger")
            {
                await bookings.InsertOneAsync(new BsonDocument { { "trip", "trip" }, { "passenger", "another-account" } });
            }

            if (fixture == "passenger")
            {
                var departure = new DateTimeOffset(2026, 12, 16, 14, 0, 0, TimeSpan.Zero);
                var location = new { name = "Sintético", lat = 20.0, lng = -99.0 };
                var money = new { amountMinor = 100, currency = "MXN" };
                var vehicle = new { vehiclePublicId = "other-vehicle", make = "Synthetic", model = "A", color = "blue", enabledPassengerSeats = 4 };
                var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
                var payload = new
                {
                    id = "shared-trip", publication = "other-publication", owner = "another-account",
                    vehicleId = "other-vehicle", serviceDate = "2026-12-16", departureLocalTime = "08:00",
                    departure, capacity = 4, duration = 30, wait = 5, price = money,
                    origin = location, destination = location, pickups = Array.Empty<string>(),
                    vehicle, driverPublicId = "other-driver", driverName = "Synthetic driver",
                    version = 1L, conditionsVersion = 1L, occupied = 3, status = "SCHEDULED", replaces = (string?)null, replacement = (string?)null,
                    preparedAt = (DateTimeOffset?)null, cancelledAt = (DateTimeOffset?)null, cancelReason = (string?)null
                };
                await trips.InsertOneAsync(new BsonDocument
                {
                    { "_id", payload.id }, { "publication", payload.publication }, { "owner", payload.owner },
                    { "vehicleId", payload.vehicleId }, { "departure", departure.ToUnixTimeSeconds() },
                    { "status", payload.status }, { "payload", JsonSerializer.Serialize(payload, json) }
                });
                var booking = new
                {
                    id = "own-booking", trip = payload.id, passenger = userId,
                    seats = 2, status = "CONFIRMED", createdAtUtc = departure.UtcDateTime.AddDays(-1),
                    cancelledAtUtc = (DateTime?)null,
                    acceptedConditions = new
                    {
                        conditionsVersion = 1L, departureAtUtc = departure.UtcDateTime, origin = location,
                        destination = location, pickupPoint = new { pickupPointId = "pickup", location, order = 1 },
                        pricePerSeat = money, total = new { amountMinor = 200, currency = "MXN" },
                        seats = 2, driver = new { driverPublicId = "other-driver", displayName = "Synthetic driver" },
                        vehicle, acceptedAtUtc = departure.UtcDateTime.AddDays(-1)
                    }
                };
                await bookings.InsertOneAsync(new BsonDocument
                {
                    { "_id", booking.id }, { "trip", booking.trip }, { "passenger", userId },
                    { "status", booking.status }, { "payload", JsonSerializer.Serialize(booking, json) }
                });
            }

            var blocked = fixture is "external" or "other-passenger";

            using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/users/me");
            request.Headers.Add("X-Confirm-Account-Deletion", "true");
            using var result = await client.SendAsync(request);
            Assert.True(result.Headers.CacheControl?.NoStore);
            Assert.Equal(blocked ? HttpStatusCode.Conflict : HttpStatusCode.NoContent, result.StatusCode);
            Assert.Equal(blocked ? 1 : 0, await users.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));

            if (fixture is "owned" or "other-passenger")
            {
                Assert.Equal(blocked ? 2 : 1, await publications.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
                Assert.Equal(blocked ? 1 : 0, await vehicles.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
                Assert.Equal(blocked ? 1 : 0, await trips.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
            }

            if (fixture == "passenger")
            {
                var sharedTrip = await trips.Find(new BsonDocument("_id", "shared-trip")).SingleAsync();
                using var remaining = JsonDocument.Parse(sharedTrip["payload"].AsString);
                Assert.Equal(1, remaining.RootElement.GetProperty("occupied").GetInt32());
                Assert.Equal(2, remaining.RootElement.GetProperty("version").GetInt64());
                Assert.Equal(0, await bookings.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
            }

            if (!blocked)
            {
                using var profile = await client.GetAsync("/api/v1/users/me");
                Assert.Equal(HttpStatusCode.Unauthorized, profile.StatusCode);
                client.DefaultRequestHeaders.Authorization = null;
                using var retryLogin = await client.PostAsJsonAsync("/api/v1/auth/login", loginCredentials);
                Assert.Equal(HttpStatusCode.Unauthorized, retryLogin.StatusCode);
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(databaseName);
        }
    }
}
