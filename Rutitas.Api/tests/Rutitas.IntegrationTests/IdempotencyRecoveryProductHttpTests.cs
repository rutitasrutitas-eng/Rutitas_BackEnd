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

// Product evidence for C08 recovery (R1 credential recovery, R2 durable result query).
// Both surfaces are read-only and default-off: they never create an intent, repeat a
// mutation, alter capacity, reissue a credential or extend admission.
public sealed class IdempotencyRecoveryProductHttpTests
{
    private const string Secret = "synthetic-idempotency-secret-0123456789abcdef";
    private const string Fingerprint =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task RecoverCredentialAndDurableResultWithoutRepeatingTheMutation()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);

        // MongoDB rejects database names longer than 63 bytes.
        var name = $"rt_c08_r1_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(OpenFlags(name, uri))));
            using var owner = configured.CreateClient();
            await SignInAsync(owner);

            var publication = PublicationBody();
            var fingerprint = CandidateCommandFingerprint.Compute("CREATE_PUBLICATION", null,
                Encoding.UTF8.GetBytes(publication));
            var intentId = Guid.NewGuid();
            var body = JsonSerializer.Serialize(new { intentId, operation = "CREATE_PUBLICATION", fingerprint });

            string credential;
            DateTimeOffset admission;
            using (var issued = await PostJsonAsync(owner, "/api/v1/idempotency/keys", body, ct))
            {
                Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
                var root = JsonDocument.Parse(await issued.Content.ReadAsStringAsync()).RootElement;
                credential = root.GetProperty("idempotencyKey").GetString()!;
                admission = DateTimeOffset.Parse(root.GetProperty("admissionExpiresAtUtc").GetString()!);
            }

            // Anonymous callers never reach either read-only surface.
            using (var anonymous = configured.CreateClient())
            {
                using var key = await anonymous.GetAsync($"/api/v1/idempotency/keys/{intentId:D}", ct);
                Assert.Equal(HttpStatusCode.Unauthorized, key.StatusCode);
                using var operation = await anonymous.GetAsync(
                    $"/api/v1/idempotency/operations/{intentId:D}", ct);
                Assert.Equal(HttpStatusCode.Unauthorized, operation.StatusCode);
            }

            // R1 reproduces the exact credential and its original admission window.
            using (var recovered = await GetAsync(owner, $"/api/v1/idempotency/keys/{intentId:D}", ct))
            {
                Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
                Assert.Equal("no-store", Header(recovered, "Cache-Control"));
                var root = JsonDocument.Parse(await recovered.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(intentId.ToString("D"), root.GetProperty("intentId").GetString());
                Assert.Equal(credential, root.GetProperty("idempotencyKey").GetString());
                Assert.Equal(admission, DateTimeOffset.Parse(
                    root.GetProperty("admissionExpiresAtUtc").GetString()!));
            }

            // Recovery is scoped to the authenticated account, never to the intent alone.
            using (var stranger = configured.CreateClient())
            {
                await SignInAsync(stranger);
                using var key = await GetAsync(stranger, $"/api/v1/idempotency/keys/{intentId:D}", ct);
                Assert.Equal(HttpStatusCode.NotFound, key.StatusCode);
                Assert.Equal("NOT_FOUND", await CodeAsync(key));
                using var operation = await GetAsync(stranger,
                    $"/api/v1/idempotency/operations/{intentId:D}", ct);
                Assert.Equal(HttpStatusCode.NotFound, operation.StatusCode);
            }

            // Before the write there is no terminal receipt: R2 must not guess.
            using (var unresolved = await GetAsync(owner,
                $"/api/v1/idempotency/operations/{intentId:D}", ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, unresolved.StatusCode);
                Assert.Equal("IDEMPOTENCY_RESULT_UNRESOLVED", await CodeAsync(unresolved));
            }

            // The issued credential performs exactly one publication creation.
            using (var created = await PostJsonAsync(owner, "/api/v1/published-routes",
                publication, ct, credential))
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            var receipts = db.GetCollection<BsonDocument>("recurringPublicationCreationReceipts");
            Assert.Equal(1, await receipts.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            var receipt = await receipts.Find(new BsonDocument()).FirstAsync(ct);
            var recordedAt = receipt["terminalAtUtc"].AsBsonDateTime.ToUniversalTime();

            // R2 returns the durable terminal result without touching capacity or receipts.
            for (var read = 0; read < 2; read++)
            {
                using var operation = await GetAsync(owner,
                    $"/api/v1/idempotency/operations/{intentId:D}", ct);
                Assert.Equal(HttpStatusCode.OK, operation.StatusCode);
                Assert.Equal("no-store", Header(operation, "Cache-Control"));
                var root = JsonDocument.Parse(await operation.Content.ReadAsStringAsync()).RootElement;
                Assert.Equal(intentId.ToString("D"), root.GetProperty("intentId").GetString());
                Assert.Equal("CREATE_PUBLICATION", root.GetProperty("operation").GetString());
                Assert.Equal("COMPLETED", root.GetProperty("state").GetString());
                Assert.Equal(201, root.GetProperty("status").GetInt32());
                Assert.Equal(JsonValueKind.Null, root.GetProperty("code").ValueKind);
                Assert.False(string.IsNullOrEmpty(root.GetProperty("publicationId").GetString()));
                Assert.Equal(recordedAt, DateTimeOffset.Parse(
                    root.GetProperty("recordedAtUtc").GetString()!).UtcDateTime);
            }

            Assert.Equal(1, await db.GetCollection<BsonDocument>("recurringPublications")
                .CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            Assert.Equal(1, await db.GetCollection<BsonDocument>("recurringPublicationCreationReceipts")
                .CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            Assert.Equal(recordedAt, (await receipts.Find(new BsonDocument()).FirstAsync(ct))
                ["terminalAtUtc"].AsBsonDateTime.ToUniversalTime());

            // Recovery never renews the admission window it reports.
            var credentialDocument = await db.GetCollection<BsonDocument>("recurringIdempotencyCredentials")
                .Find(new BsonDocument("intentId", intentId.ToString("D"))).FirstAsync(ct);
            Assert.Equal(admission.UtcDateTime, credentialDocument["admissionExpiresAtUtc"]
                .AsBsonDateTime.ToUniversalTime());
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task ExpiredAdmissionBlocksCredentialRecoveryAndIssueReplayWithoutChangingStoredDates()
    {
        const string uri = "mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0";
        Assert.Equal(uri, Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + "&serverSelectionTimeoutMS=5000");
        var name = $"rt_c08_v2_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(OpenFlags(name, uri))));
            using var owner = configured.CreateClient();
            await SignInAsync(owner);

            var publication = PublicationBody();
            var fingerprint = CandidateCommandFingerprint.Compute("CREATE_PUBLICATION", null,
                Encoding.UTF8.GetBytes(publication));
            var intent = Guid.NewGuid();
            var body = JsonSerializer.Serialize(new { intentId = intent, operation = "CREATE_PUBLICATION", fingerprint });
            const string issuePath = "/api/v1/idempotency/keys";
            var recoveryPath = $"{issuePath}/{intent:D}";
            using var issued = await PostJsonAsync(owner, issuePath, body, ct);
            Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
            using var issueJson = JsonDocument.Parse(await issued.Content.ReadAsStringAsync(ct));
            var credential = issueJson.RootElement.GetProperty("idempotencyKey").GetString()!;
            using var created = await PostJsonAsync(owner, "/api/v1/published-routes", publication, ct, credential);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            var credentials = db.GetCollection<BsonDocument>("recurringIdempotencyCredentials");
            var filter = new BsonDocument("intentId", intent.ToString("D"));
            var expiry = new BsonDateTime(DateTime.UtcNow.AddMinutes(-1));
            var issuance = new BsonDateTime(expiry.ToUniversalTime() - IdempotencyCredentialRules.Admission);
            await credentials.UpdateOneAsync(filter,
                Builders<BsonDocument>.Update.Set("issuedAtUtc", issuance).Set("admissionExpiresAtUtc", expiry),
                cancellationToken: ct);
            var before = await credentials.Find(filter).SingleAsync(ct);

            using var recovered = await GetAsync(owner, recoveryPath, ct);
            using var replayed = await PostJsonAsync(owner, issuePath, body, ct);
            foreach (var response in new[] { recovered, replayed })
            {
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("no-store", Header(response, "Cache-Control"));
                var responseBody = await response.Content.ReadAsStringAsync(ct);
                using var problem = JsonDocument.Parse(responseBody);
                Assert.Equal("IDEMPOTENCY_ADMISSION_EXPIRED", problem.RootElement.GetProperty("code").GetString());
                Assert.False(problem.RootElement.TryGetProperty("idempotencyKey", out _));
                Assert.DoesNotContain(credential, responseBody);
            }
            Assert.Equal(before, await credentials.Find(filter).SingleAsync(ct));

            using var result = await GetAsync(owner, $"/api/v1/idempotency/operations/{intent:D}", ct);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            using var resultJson = JsonDocument.Parse(await result.Content.ReadAsStringAsync(ct));
            Assert.Equal("COMPLETED", resultJson.RootElement.GetProperty("state").GetString());

            await credentials.UpdateOneAsync(filter,
                Builders<BsonDocument>.Update.Set("admissionExpiresAtUtc", "invalid-date"), cancellationToken: ct);
            using var inconsistent = await GetAsync(owner, recoveryPath, ct);
            Assert.Equal(HttpStatusCode.Conflict, inconsistent.StatusCode);
            Assert.Equal("IDEMPOTENCY_CREDENTIAL_UNAVAILABLE", await CodeAsync(inconsistent));
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task RecoveryFailsClosedForUnresolvedAmbiguousTamperedAndAgedResults()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        var ct = timeout.Token;
        var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?") + "serverSelectionTimeoutMS=5000");
        var name = $"rt_c08_r2_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            using var factory = new TestApiFactory();
            using var configured = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(OpenFlags(name, uri))));
            using var owner = configured.CreateClient();
            await SignInAsync(owner);

            var credentials = db.GetCollection<BsonDocument>("recurringIdempotencyCredentials");

            // A malformed intent identifier never reaches the store.
            using (var invalid = await GetAsync(owner, "/api/v1/idempotency/keys/not-a-guid", ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                Assert.Equal("INVALID_REQUEST", await CodeAsync(invalid));
            }
            using (var invalid = await GetAsync(owner,
                $"/api/v1/idempotency/operations/{Guid.NewGuid():N}", ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                Assert.Equal("INVALID_REQUEST", await CodeAsync(invalid));
            }

            // A credential whose persisted parameters no longer reproduce its digest is not
            // surfaced: rotation or tampering is reported, never repaired by reissuing.
            var tamperedIntent = Guid.NewGuid();
            var tamperedBody = JsonSerializer.Serialize(new
            {
                intentId = tamperedIntent,
                operation = "CREATE_PUBLICATION",
                fingerprint = Fingerprint
            });
            using (var issued = await PostJsonAsync(owner, "/api/v1/idempotency/keys", tamperedBody, ct))
                Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
            await credentials.UpdateOneAsync(new BsonDocument("intentId", tamperedIntent.ToString("D")),
                new BsonDocument("$set", new BsonDocument("fingerprint", new string('c', 64))),
                cancellationToken: ct);
            using (var unavailable = await GetAsync(owner,
                $"/api/v1/idempotency/keys/{tamperedIntent:D}", ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
                Assert.Equal("IDEMPOTENCY_CREDENTIAL_UNAVAILABLE", await CodeAsync(unavailable));
            }
            await credentials.UpdateOneAsync(new BsonDocument("intentId", tamperedIntent.ToString("D")),
                new BsonDocument("$set", new BsonDocument("fingerprint", Fingerprint)),
                cancellationToken: ct);

            // The confirmed contract has no unique index on (account, environment, intentId):
            // a duplicate is ambiguous and both surfaces fail closed.
            var duplicated = (await credentials.Find(
                new BsonDocument("intentId", tamperedIntent.ToString("D"))).FirstAsync(ct)).DeepClone();
            duplicated.AsBsonDocument["_id"] = new string('f', 64);
            await credentials.InsertOneAsync(duplicated.AsBsonDocument, cancellationToken: ct);
            foreach (var surface in new[] { "keys", "operations" })
            using (var ambiguous = await GetAsync(owner,
                $"/api/v1/idempotency/{surface}/{tamperedIntent:D}", ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, ambiguous.StatusCode);
                Assert.Equal("IDEMPOTENCY_INTENT_AMBIGUOUS", await CodeAsync(ambiguous));
            }
            await credentials.DeleteOneAsync(new BsonDocument("_id", new string('f', 64)),
                cancellationToken: ct);

            // A receipt older than the seven-day window is unavailable, not replayed.
            var agedIntent = Guid.NewGuid();
            var publication = PublicationBody();
            var fingerprint = CandidateCommandFingerprint.Compute("CREATE_PUBLICATION", null,
                Encoding.UTF8.GetBytes(publication));
            var agedBody = JsonSerializer.Serialize(new
            {
                intentId = agedIntent,
                operation = "CREATE_PUBLICATION",
                fingerprint
            });
            string agedCredential;
            using (var issued = await PostJsonAsync(owner, "/api/v1/idempotency/keys", agedBody, ct))
            {
                Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
                agedCredential = JsonDocument.Parse(await issued.Content.ReadAsStringAsync()).RootElement
                    .GetProperty("idempotencyKey").GetString()!;
            }
            using (var created = await PostJsonAsync(owner, "/api/v1/published-routes",
                publication, ct, agedCredential))
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            await db.GetCollection<BsonDocument>("recurringPublicationCreationReceipts")
                .UpdateOneAsync(new BsonDocument(),
                    new BsonDocument("$set", new BsonDocument("terminalAtUtc",
                        DateTime.UtcNow.AddDays(-8))), cancellationToken: ct);
            using (var aged = await GetAsync(owner,
                $"/api/v1/idempotency/operations/{agedIntent:D}", ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, aged.StatusCode);
                Assert.Equal("IDEMPOTENCY_RESULT_UNAVAILABLE", await CodeAsync(aged));
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    [Fact]
    public async Task RecoveryFlagsStayClosedByDefault()
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null) throw new InvalidOperationException("Local replica set required; no remote database allowed.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var name = $"rt_c08_rf_{Guid.NewGuid():N}";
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
                        ["Recurring:IdempotencyKeySecret"] = Secret,
                        ["MongoDb:ConnectionString"] = uri,
                        ["MongoDb:DatabaseName"] = name
                    })));
            using var owner = configured.CreateClient();
            await SignInAsync(owner);

            var intentId = Guid.NewGuid();
            foreach (var surface in new[] { "keys", "operations" })
            using (var closed = await GetAsync(owner,
                $"/api/v1/idempotency/{surface}/{intentId:D}", ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, closed.StatusCode);
                Assert.Equal("NOT_FOUND", await CodeAsync(closed));
            }
        }
        finally
        {
            var mongo = new MongoClient(uri + (uri.Contains('?') ? "&" : "?")
                + "serverSelectionTimeoutMS=5000");
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    private static Dictionary<string, string?> OpenFlags(string database, string uri) => new()
    {
        ["Recurring:EnableReads"] = "true",
        ["Recurring:EnableWrites"] = "true",
        ["Recurring:EnableIdempotencyIssue"] = "true",
        ["Recurring:EnableIdempotencyKeyRecovery"] = "true",
        ["Recurring:EnableIdempotencyResultQuery"] = "true",
        ["Recurring:IdempotencyKeySecret"] = Secret,
        ["MongoDb:ConnectionString"] = uri,
        ["MongoDb:DatabaseName"] = database
    };

    private static string PublicationBody() => JsonSerializer.Serialize(new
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

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path,
        CancellationToken ct) => await client.GetAsync(path, ct);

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
        var email = $"recovery-{Guid.NewGuid():N}@example.test";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = SyntheticPassword, displayName = "Synthetic recovery test" });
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
