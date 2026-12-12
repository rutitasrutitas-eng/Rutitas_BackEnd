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

// Product vehicle registry: driver registration, authorized accreditation, the Ame selector,
// trip creation against the accredited source and immediate loss of eligibility on revoke.
public sealed class VehicleRegistryProductHttpTests
{
    private const string VehiclesPath = "/api/v1/vehicles";
    private const string AdminPath = "/api/v1/admin/vehicles";

    [Fact]
    public async Task SelectorFeedsTripCreationAndRevocationBlocksNewSchedules()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);

        var name = $"rutitas_vehicle_registry_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Vehicles:EnableReads"] = "true",
                        ["Vehicles:EnableWrites"] = "true",
                        ["Vehicles:EnableAccreditation"] = "true",
                        ["Recurring:EnableReads"] = "true",
                        ["Recurring:EnableWrites"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var driver = configured.CreateClient();
            using var admin = configured.CreateClient();
            using var stranger = configured.CreateClient();

            var driverId = await SignInAsync(driver);
            await SignInAsAdminAsync(admin, factory.Users);
            await SignInAsync(stranger);

            // A driver declares only make/model/color/declared seats; status and accredited
            // seats are not accepted from the body.
            using (var selfAccredited = await PostJsonAsync(driver, VehiclesPath, """
                {"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3,
                 "enabledPassengerSeats":4,"status":"verified"}
                """, ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, selfAccredited.StatusCode);
                Assert.Equal("INVALID_REQUEST", await CodeAsync(selfAccredited));
            }

            var created = await RegisterVehicleAsync(driver, """{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3}""", ct);
            var vehicleId = created.GetProperty("vehicleId").GetString()!;
            Assert.Equal("pending_review", created.GetProperty("status").GetString());
            Assert.Equal(0, created.GetProperty("enabledPassengerSeats").GetInt32());
            Assert.Equal(1, created.GetProperty("version").GetInt64());

            // Pending vehicles are not offered to Ame even with `scope=eligible`.
            Assert.Empty(await ItemsAsync(driver, VehiclesPath + "/me?scope=eligible", ct));
            Assert.Empty(await ItemsAsync(driver, VehiclesPath + "/me", ct));
            var owned = await ItemsAsync(driver, VehiclesPath + "/me?scope=all", ct);
            Assert.Single(owned);
            Assert.Equal(vehicleId, owned[0].GetProperty("vehicleId").GetString());
            Assert.Equal("pending_review", owned[0].GetProperty("status").GetString());

            // Owner edit is versioned; a stale version is rejected.
            using (var edited = await PatchJsonAsync(driver, $"{VehiclesPath}/{vehicleId}",
                """{"expectedVersion":1,"color":"Azul"}""", ct))
            {
                Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
                var body = JsonDocument.Parse(await edited.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal("Azul", body.GetProperty("color").GetString());
                Assert.Equal(2, body.GetProperty("version").GetInt64());
            }
            using (var stale = await PatchJsonAsync(driver, $"{VehiclesPath}/{vehicleId}",
                """{"expectedVersion":1,"color":"Rojo"}""", ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                Assert.Equal("VERSION_CONFLICT", await CodeAsync(stale));
            }

            // Only the authorized reviewer can accredit; the driver is rejected.
            using (var driverAccreditation = await PatchJsonAsync(driver,
                $"{AdminPath}/{vehicleId}/accreditation",
                """{"expectedVersion":2,"status":"verified","enabledPassengerSeats":3}""", ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, driverAccreditation.StatusCode);
                Assert.Equal("FORBIDDEN", await CodeAsync(driverAccreditation));
            }

            var pending = await ItemsAsync(admin, AdminPath + "?status=pending_review", ct);
            Assert.Contains(pending, item => item.GetProperty("vehicleId").GetString() == vehicleId);
            Assert.Contains(pending, item => item.GetProperty("ownerUserId").GetString() == driverId);

            var accredited = await AccreditAsync(admin, vehicleId,
                """{"expectedVersion":2,"status":"verified","enabledPassengerSeats":3}""", ct);
            Assert.Equal("verified", accredited.GetProperty("status").GetString());
            Assert.Equal(3, accredited.GetProperty("enabledPassengerSeats").GetInt32());
            Assert.Equal(3, accredited.GetProperty("version").GetInt64());

            var eligible = await ItemsAsync(driver, VehiclesPath + "/me?scope=eligible", ct);
            var selected = Assert.Single(eligible);
            Assert.Equal(vehicleId, selected.GetProperty("vehicleId").GetString());
            Assert.Equal("Nissan", selected.GetProperty("make").GetString());
            Assert.Equal("Versa", selected.GetProperty("model").GetString());
            Assert.Equal("Azul", selected.GetProperty("color").GetString());
            Assert.Equal(3, selected.GetProperty("enabledPassengerSeats").GetInt32());
            Assert.Equal(new[] { "color", "enabledPassengerSeats", "make", "model", "vehicleId" },
                selected.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

            // The selector id is enough to create a trip; the server resolves the rest.
            var publication = await CreatePublicationAsync(driver);
            var publicationId = publication.GetProperty("publishedRouteId").GetString()!;
            var pickupId = publication.GetProperty("pickupPoints")[0].GetProperty("pickupPointId").GetString()!;
            using (var trip = await PostJsonAsync(driver,
                $"/api/v1/published-routes/{publicationId}/trips",
                TripJson(pickupId, vehicleId, DateTime.UtcNow.AddDays(2), "09:00"), ct, NewKey()))
            {
                Assert.Equal(HttpStatusCode.Created, trip.StatusCode);
                var body = JsonDocument.Parse(await trip.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(vehicleId, body.GetProperty("vehicle").GetProperty("vehiclePublicId").GetString());
                Assert.Equal(3, body.GetProperty("capacity").GetInt32());
            }

            // Owner revocation is immediate: the selector empties and a new schedule is
            // rejected with the same code the trip write already uses.
            using (var revoked = await DeleteAsync(driver, $"{VehiclesPath}/{vehicleId}", ct))
            {
                Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
                var body = JsonDocument.Parse(await revoked.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal("inactive", body.GetProperty("status").GetString());
                Assert.Equal(4, body.GetProperty("version").GetInt64());
            }
            Assert.Empty(await ItemsAsync(driver, VehiclesPath + "/me?scope=eligible", ct));
            using (var blocked = await PostJsonAsync(driver,
                $"/api/v1/published-routes/{publicationId}/trips",
                TripJson(pickupId, vehicleId, DateTime.UtcNow.AddDays(3), "10:00"), ct, NewKey()))
            {
                Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
                Assert.Equal("VEHICLE_NOT_ELIGIBLE", await CodeAsync(blocked));
            }

            // A different owner cannot read, edit or revoke the vehicle.
            Assert.Empty(await ItemsAsync(stranger, VehiclesPath + "/me?scope=all", ct));
            using (var foreignEdit = await PatchJsonAsync(stranger, $"{VehiclesPath}/{vehicleId}",
                """{"expectedVersion":4,"color":"Negro"}""", ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, foreignEdit.StatusCode);
                Assert.Equal("NOT_FOUND", await CodeAsync(foreignEdit));
            }
            using (var foreignDelete = await DeleteAsync(stranger, $"{VehiclesPath}/{vehicleId}", ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, foreignDelete.StatusCode);
            }

            // An inactive vehicle cannot be re-accredited by the reviewer.
            using (var reaccredit = await PatchJsonAsync(admin,
                $"{AdminPath}/{vehicleId}/accreditation",
                """{"expectedVersion":4,"status":"verified","enabledPassengerSeats":3}""", ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, reaccredit.StatusCode);
                Assert.Equal("VEHICLE_NOT_EDITABLE", await CodeAsync(reaccredit));
            }

            // Query and scope validation stays explicit.
            using (var badScope = await driver.GetAsync(VehiclesPath + "/me?scope=other", ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, badScope.StatusCode);
                Assert.Equal("INVALID_REQUEST", await CodeAsync(badScope));
            }
            using (var badQuery = await driver.GetAsync(VehiclesPath + "/me?scope=eligible&owner=other", ct))
                Assert.Equal(HttpStatusCode.BadRequest, badQuery.StatusCode);
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task RegistryFlagsAndRoleStayClosedByDefault()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rutitas_vehicle_flags_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using (var factory = new TestApiFactory())
            using (var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    }))))
            using (var client = configured.CreateClient())
            {
                await SignInAsync(client);
                using var read = await client.GetAsync(VehiclesPath + "/me?scope=eligible", ct);
                Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
                using var create = await PostJsonAsync(client, VehiclesPath,
                    """{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3}""", ct);
                Assert.Equal(HttpStatusCode.NotFound, create.StatusCode);
                using var revoke = await DeleteAsync(client, VehiclesPath + "/v1", ct);
                Assert.Equal(HttpStatusCode.NotFound, revoke.StatusCode);
                using var admin = await client.GetAsync(AdminPath, ct);
                Assert.Equal(HttpStatusCode.NotFound, admin.StatusCode);
            }

            using (var factory = new TestApiFactory())
            using (var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Vehicles:EnableAccreditation"] = "true",
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    }))))
            using (var client = configured.CreateClient())
            {
                await SignInAsync(client);
                using var admin = await client.GetAsync(AdminPath, ct);
                Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
                Assert.Equal("FORBIDDEN", await CodeAsync(admin));
                using var patch = await PatchJsonAsync(client, AdminPath + "/v1/accreditation",
                    """{"expectedVersion":1,"status":"verified","enabledPassengerSeats":3}""", ct);
                Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    private static async Task<JsonElement> RegisterVehicleAsync(HttpClient client, string json,
        CancellationToken ct)
    {
        using var response = await PostJsonAsync(client, VehiclesPath, json, ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", Header(response, "Cache-Control"));
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<JsonElement> AccreditAsync(HttpClient client, string vehicleId,
        string json, CancellationToken ct)
    {
        using var response = await PatchJsonAsync(client, $"{AdminPath}/{vehicleId}/accreditation", json, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string path,
        CancellationToken ct)
    {
        using var response = await client.GetAsync(path, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
            .GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToArray();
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
        using var response = await PostJsonAsync(client, "/api/v1/published-routes", json,
            CancellationToken.None, NewKey());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static string TripJson(string pickupId, string vehicleId, DateTime date, string time) =>
        JsonSerializer.Serialize(new
        {
            serviceDate = date.ToString("yyyy-MM-dd"),
            departureLocalTime = time,
            capacity = 3,
            operationalDurationMinutes = 60,
            waitMinutes = 5,
            pricePerSeat = new { amountMinor = 1200, currency = "MXN" },
            vehicleId,
            pickupPointIds = new[] { pickupId },
            mode = "SCHEDULED"
        });

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path, string json,
        CancellationToken ct, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return client.SendAsync(request, ct);
    }

    private static Task<HttpResponseMessage> PatchJsonAsync(HttpClient client, string path, string json,
        CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        return client.SendAsync(request, ct);
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, string path,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        return await client.SendAsync(request, ct);
    }

    private static string NewKey() => "idem_" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        return root.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<string> SignInAsync(HttpClient client) =>
        (await RegisterAndLoginAsync(client, $"driver-{Guid.NewGuid():N}@example.test")).UserId;

    private static async Task SignInAsAdminAsync(HttpClient client, FakeUsers users)
    {
        var email = $"reviewer-{Guid.NewGuid():N}@example.test";
        await RegisterAndLoginAsync(client, email, role: "user");
        Assert.True(users.SetRole(email, "admin"));
        // Re-login so the token carries the administrative role.
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = SyntheticPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal("admin", body.RootElement.GetProperty("user").GetProperty("role").GetString());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", body.RootElement.GetProperty("accessToken").GetString());
    }

    private static async Task<(string UserId, string Email)> RegisterAndLoginAsync(HttpClient client,
        string email, string role = "user")
    {
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = SyntheticPassword, displayName = "Synthetic vehicle test" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = SyntheticPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", body.RootElement.GetProperty("accessToken").GetString());
        Assert.Equal(role, body.RootElement.GetProperty("user").GetProperty("role").GetString());
        return (body.RootElement.GetProperty("user").GetProperty("id").GetString()!, email);
    }

    private const string SyntheticPassword = "SyntheticTestPassword123!";
}
