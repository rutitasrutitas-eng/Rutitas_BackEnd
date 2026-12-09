using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Xunit;

namespace Rutitas.IntegrationTests;

// Product evidence for C08 issuance: deterministic reissue during admission, intent
// conflict, binding enforcement on writes and terminal replay after admission expires.
public sealed class IdempotencyKeysProductHttpTests
{
    private const string Secret = "synthetic-idempotency-secret-0123456789abcdef";

    [Fact]
    public async Task IssueDeduplicateExpireAndReplayWithoutRepeatingTheMutation()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);

        var name = $"rutitas_idempotency_keys_test_{Guid.NewGuid():N}";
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
                        ["Recurring:EnableIdempotencyIssue"] = "true",
                        ["Recurring:EnableBookingCancel"] = "true",
                        ["Recurring:IdempotencyKeySecret"] = Secret,
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var owner = configured.CreateClient();
            await SignInAsync(owner);

            var publication = JsonSerializer.Serialize(new
            {
                catalogRouteId = (string?)null,
                origin = new { name = "Origen QA", lat = 19.0, lng = -99.0 },
                destination = new { name = "Destino QA", lat = 20.0, lng = -99.0 },
                recurring = false,
                days = Array.Empty<string>(),
                departureLocalTime = "08:00",
                timeZoneId = "America/Mexico_City",
                defaultCapacity = 2,
                defaultPricePerSeat = new { amountMinor = 1200, currency = "MXN" },
                defaultOperationalDurationMinutes = 60,
                defaultWaitMinutes = 5,
                pickupPoints = new[] { new { location = new { name = "Origen QA", lat = 19.0, lng = -99.0 }, order = 0 } }
            });
            var fingerprint = CandidateCommandFingerprint.Compute("CREATE_PUBLICATION", null,
                Encoding.UTF8.GetBytes(publication));
            var intentId = Guid.NewGuid();
            var body = JsonSerializer.Serialize(new { intentId, operation = "CREATE_PUBLICATION", fingerprint });

            using (var anonymous = configured.CreateClient())
            using (var unauthorized = await anonymous.PostAsync("/api/v1/idempotency/keys",
                JsonContent(body), ct))
                Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

            string credential;
            DateTimeOffset admission;
            using (var issued = await PostJsonAsync(owner, "/api/v1/idempotency/keys", body, ct))
            {
                Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
                var root = JsonDocument.Parse(await issued.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(intentId.ToString("D"), root.GetProperty("intentId").GetString());
                credential = root.GetProperty("idempotencyKey").GetString()!;
                Assert.Matches(@"^[A-Za-z0-9._~-]{32,2048}$", credential);
                var issuedAt = DateTimeOffset.Parse(root.GetProperty("issuedAtUtc").GetString()!);
                admission = DateTimeOffset.Parse(root.GetProperty("admissionExpiresAtUtc").GetString()!);
                Assert.Equal(TimeSpan.FromHours(24), admission - issuedAt);
            }
            using (var again = await PostJsonAsync(owner, "/api/v1/idempotency/keys", body, ct))
            {
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
                var root = JsonDocument.Parse(await again.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(credential, root.GetProperty("idempotencyKey").GetString());
                Assert.Equal(admission, DateTimeOffset.Parse(
                    root.GetProperty("admissionExpiresAtUtc").GetString()!));
            }

            var conflicting = JsonSerializer.Serialize(new
            {
                intentId,
                operation = "CREATE_PUBLICATION",
                fingerprint = new string('b', 64)
            });
            using (var conflict = await PostJsonAsync(owner, "/api/v1/idempotency/keys",
                conflicting, ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
                Assert.Equal("IDEMPOTENCY_INTENT_CONFLICT", await CodeAsync(conflict));
            }

            using (var other = configured.CreateClient())
            {
                await SignInAsync(other);
                using var blocked = await PostJsonAsync(other, "/api/v1/published-routes",
                    publication, ct, credential);
                Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
                Assert.Equal("IDEMPOTENCY_KEY_REUSED", await CodeAsync(blocked));
            }

            Assert.Equal(0, await db.GetCollection<BsonDocument>("recurringPublications")
                .CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));

            // The issued key performs one publication creation and replays its stored result.
            using (var created = await PostJsonAsync(owner, "/api/v1/published-routes",
                publication, ct, credential))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
                Assert.Equal("false", Header(created, "Idempotency-Replayed"));
            }

            // After admission, a terminal replay is still authorized and never mutates again.
            await db.GetCollection<BsonDocument>("recurringIdempotencyCredentials")
                .UpdateOneAsync(new BsonDocument("intentId", intentId.ToString("D")),
                    new BsonDocument("$set", new BsonDocument("admissionExpiresAtUtc",
                        DateTime.UtcNow.AddMinutes(-1))), cancellationToken: ct);
            using (var replayed = await PostJsonAsync(owner, "/api/v1/published-routes",
                publication, ct, credential))
            {
                Assert.Equal(HttpStatusCode.Created, replayed.StatusCode);
                Assert.Equal("true", Header(replayed, "Idempotency-Replayed"));
            }
            var publications = await db.GetCollection<BsonDocument>("recurringPublications")
                .CountDocumentsAsync(new BsonDocument(), cancellationToken: ct);
            Assert.Equal(1, publications);

            // A new intent cannot mutate after its admission expires.
            var expiredIntent = Guid.NewGuid();
            var expiredBody = JsonSerializer.Serialize(new
            {
                intentId = expiredIntent,
                operation = "CREATE_PUBLICATION",
                fingerprint
            });
            string expiredKey;
            using (var issued = await PostJsonAsync(owner, "/api/v1/idempotency/keys", expiredBody, ct))
            {
                Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
                expiredKey = JsonDocument.Parse(await issued.Content.ReadAsStringAsync()).RootElement
                    .GetProperty("idempotencyKey").GetString()!;
            }
            await db.GetCollection<BsonDocument>("recurringIdempotencyCredentials")
                .UpdateOneAsync(new BsonDocument("intentId", expiredIntent.ToString("D")),
                    new BsonDocument("$set", new BsonDocument("admissionExpiresAtUtc",
                        DateTime.UtcNow.AddMinutes(-1))), cancellationToken: ct);
            using (var blocked = await PostJsonAsync(owner, "/api/v1/published-routes",
                publication, ct, expiredKey))
            {
                Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
                Assert.Equal("IDEMPOTENCY_ADMISSION_EXPIRED", await CodeAsync(blocked));
            }
            Assert.Equal(1, await db.GetCollection<BsonDocument>("recurringPublications")
                .CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));

            // An issued credential is bound to its operation and cannot be reused elsewhere.
            using (var mismatch = await PostJsonAsync(owner, "/api/v1/bookings/booking1/cancel",
                null, ct, credential))
            {
                Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
                Assert.Equal("IDEMPOTENCY_KEY_REUSED", await CodeAsync(mismatch));
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task IssuanceFlagAndPayloadValidationStayClosedByDefault()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rutitas_idempotency_flags_test_{Guid.NewGuid():N}";
        try
        {
            using var factory = new TestApiFactory();
            using var closed = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using (var client = closed.CreateClient())
            {
                await SignInAsync(client);
                using var disabled = await PostJsonAsync(client, "/api/v1/idempotency/keys",
                    """{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
                    ct);
                Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
            }

            using var enabled = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Recurring:EnableIdempotencyIssue"] = "true",
                        ["Recurring:IdempotencyKeySecret"] = Secret,
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var open = enabled.CreateClient();
            await SignInAsync(open);
            foreach (var invalid in new[]
            {
                """{}""",
                """{"intentId":"not-a-guid","operation":"CREATE_PUBLICATION","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
                """{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"UNKNOWN","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
                """{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","fingerprint":"ABC"}""",
                """{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","resourceId":"route1","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
                """{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_TRIP","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
                """{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_BOOKING","resourceId":"trip1","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","extra":true}"""
            })
            {
                using var response = await PostJsonAsync(open, "/api/v1/idempotency/keys", invalid, ct);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    private static HttpContent JsonContent(string body) =>
        new StringContent(body, Encoding.UTF8, "application/json");

    private static async Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path,
        string? json, CancellationToken ct, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (json is not null) request.Content = JsonContent(json);
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return await client.SendAsync(request, ct);
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
            .TryGetProperty("code", out var code) ? code.GetString() : null;

    private static async Task<string> SignInAsync(HttpClient client)
    {
        var email = $"keys-{Guid.NewGuid():N}@example.test";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = SyntheticPassword, displayName = "Synthetic key test" });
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
