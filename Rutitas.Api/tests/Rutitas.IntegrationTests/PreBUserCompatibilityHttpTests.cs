using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

// TestServer invokes the actual API pipeline, controllers and JWT validation.
// Uses centralized BSON mapping. No shared guard is wired.
// Only the revocation repository is substituted with the already-tested isolated adapter.
public sealed class PreBUserCompatibilityHttpTests
{
    private const string Password = "Synthetic-test-only-2026!";
    private const string Issuer = "Rutitas.PreBHttp.Testing";
    private const string Audience = "Rutitas.PreBHttp.Client";
    private const string Email = "http-controls@example.test";

    private sealed class Factory(IMongoDatabase database, IsolatedAuthControls controls, byte[] key) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDb:ConnectionString"] = "mongodb://127.0.0.1:1",
                ["MongoDb:DatabaseName"] = database.DatabaseNamespace.DatabaseName,
                ["Jwt:Issuer"] = Issuer, ["Jwt:Audience"] = Audience,
                ["Jwt:SigningKey"] = Convert.ToBase64String(key),
                ["AccountDeletionWorker:Enabled"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IMongoDatabase>();
                services.AddSingleton<IMongoDatabase>(database);
                services.RemoveAll<IMongoClient>();
                services.AddSingleton<IMongoClient>(database.Client);
                services.RemoveAll<ITokenRevocationRepository>();
                services.AddSingleton<ITokenRevocationRepository>(controls);
            });
        }
    }

    private static async Task Lab(Func<HttpClient, IMongoDatabase, byte[], CancellationToken, Task> run)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_AUTHREV019A_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:27032/\?directConnection=true&replicaSet=rs[a-f0-9]{12}\z"))
            throw new InvalidOperationException("Dedicated synthetic replica set required.");
        using var mongo = new MongoClient(uri);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (!hello.GetValue("isWritablePrimary", false).AsBoolean || hello.GetValue("setName", "").AsString != mongo.Settings.ReplicaSetName)
            throw new InvalidOperationException("Expected writable primary.");
        var db = mongo.GetDatabase("rutitas_authrev019a_test_" + Guid.NewGuid().ToString("N"));
        var controls = new IsolatedAuthControls(db);
        await controls.InitializeEmailIndexAsync(ct);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var app = new Factory(db, controls, key);
            using var client = app.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(30);
            await run(client, db, key, ct);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        // No drop or TTL; synthetic fixture remains in its dedicated container.
    }

    private static Task<HttpResponseMessage> Register(HttpClient client, string email, CancellationToken ct) =>
        client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = Password, displayName = "Synthetic HTTP" }, ct);
    private static async Task RegisterOne(HttpClient client, CancellationToken ct)
    {
        using var res = await Register(client, Email, ct);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
    }
    private static async Task<string> Login(HttpClient client, CancellationToken ct)
    {
        using var res = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = Email, password = Password }, ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var token = json.RootElement.GetProperty("accessToken").GetString();
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Missing JWT.");
        return token;
    }
    private static void Bearer(HttpClient client, string token) => client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    private static async Task ExpectProfile(HttpClient client, HttpStatusCode code, CancellationToken ct)
    {
        using var res = await client.GetAsync("/api/v1/users/me", ct);
        Assert.Equal(code, res.StatusCode);
    }
    private static async Task Logout(HttpClient client, CancellationToken ct)
    {
        using var res = await client.PostAsync("/api/v1/auth/logout", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
    }
    private static async Task VerifyMarker(IMongoDatabase db, string token, CancellationToken ct)
    {
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var row = await db.GetCollection<RevokedToken>("revoked_tokens").Find(x => x.Jti == parsed.Id).SingleAsync(ct);
        Assert.Equal(parsed.ValidTo.AddSeconds(30), row.ExpiresAt);
        var indexes = await (await db.GetCollection<RevokedToken>("revoked_tokens").Indexes.ListAsync(ct)).ToListAsync(ct);
        Assert.DoesNotContain(indexes, x => x.Contains("expireAfterSeconds"));
    }

    private static IMongoCollection<BsonDocument> Rows(IMongoDatabase db) => db.GetCollection<BsonDocument>("users");
    private static async Task<BsonDocument> Read(IMongoDatabase db, string id, CancellationToken ct) =>
        await Rows(db).Find(new BsonDocument("_id", id)).SingleAsync(ct);

    [Theory][InlineData(false)][InlineData(true)]
    public Task LoginAndProfileAcceptNewOrHistoricalRevision(bool legacy) => Lab(async (client, db, _, ct) =>
    {
        await RegisterOne(client, ct);
        var user = await new MongoUserRepository(db).GetByEmailAsync(Email, ct);
        Assert.NotNull(user);
        Assert.Equal(new BsonInt64(0), (await Read(db, user.Id, ct))["AuthorizationRevision"]);
        if (legacy)
            await Rows(db).UpdateOneAsync(new BsonDocument("_id", user.Id), new BsonDocument("$unset", new BsonDocument("AuthorizationRevision", 1)), cancellationToken: ct);
        Bearer(client, await Login(client, ct));
        using var profile = await client.GetAsync("/api/v1/users/me", ct);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var json = JsonDocument.Parse(await profile.Content.ReadAsStringAsync(ct));
        Assert.Equal(user.Id, json.RootElement.GetProperty("id").GetString());
        Assert.DoesNotContain(json.RootElement.EnumerateObject(), x => string.Equals(x.Name, "AuthorizationRevision", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(!legacy, (await Read(db, user.Id, ct)).Contains("AuthorizationRevision"));
    });

    [Fact] public Task MaterializedRevisionPreservesJwtAndProfileAndLogout() => Lab(async (client, db, _, ct) =>
    {
        await RegisterOne(client, ct);
        var user = await new MongoUserRepository(db).GetByEmailAsync(Email, ct);
        Assert.NotNull(user);
        var first = await Login(client, ct);
        var second = await Login(client, ct);
        var guard = new IsolatedAuthorizationRevisionStore(db);
        using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
        session.StartTransaction(new TransactionOptions(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority));
        var before = await guard.ReadAsync(session, user.Id, ct);
        Assert.Equal(1L, (await guard.AcquireAsync(session, before, ct)).Value);
        await session.CommitTransactionAsync(ct);
        Bearer(client, first);
        await ExpectProfile(client, HttpStatusCode.OK, ct);
        using var req = new HttpRequestMessage(HttpMethod.Patch, "/api/v1/users/me") { Content = JsonContent.Create(new { displayName = "Synthetic PreB updated" }) };
        using var updated = await client.SendAsync(req, ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var persisted = await Read(db, user.Id, ct);
        Assert.Equal(new BsonInt64(1), persisted["AuthorizationRevision"]);
        Assert.Equal(new BsonInt64(1), persisted["SessionVersion"]);
        Assert.Equal("Synthetic PreB updated", persisted["DisplayName"].AsString);
        await Logout(client, ct);
        await VerifyMarker(db, first, ct);
        await ExpectProfile(client, HttpStatusCode.Unauthorized, ct);
        Bearer(client, second);
        await ExpectProfile(client, HttpStatusCode.OK, ct);
        Assert.Equal(new BsonInt64(1), (await Read(db, user.Id, ct))["AuthorizationRevision"]);
        // Legacy logout intentionally does NOT acquire the shared guard here.
    });

    [Fact] public Task InvalidPersistedRevisionFailsJwtClosed() => Lab(async (client, db, _, ct) =>
    {
        await RegisterOne(client, ct);
        var user = await new MongoUserRepository(db).GetByEmailAsync(Email, ct);
        Assert.NotNull(user);
        Bearer(client, await Login(client, ct));
        await ExpectProfile(client, HttpStatusCode.OK, ct);
        await Rows(db).UpdateOneAsync(new BsonDocument("_id", user.Id), new BsonDocument("$set", new BsonDocument("AuthorizationRevision", new BsonInt32(1))), cancellationToken: ct);
        await ExpectProfile(client, HttpStatusCode.Unauthorized, ct);
        Assert.Equal(new BsonInt32(1), (await Read(db, user.Id, ct))["AuthorizationRevision"]);
    });

    [Fact] public Task ChangedSessionVersionStillRejectsOldJwtWithValidRevision() => Lab(async (client, db, _, ct) =>
    {
        await RegisterOne(client, ct);
        var user = await new MongoUserRepository(db).GetByEmailAsync(Email, ct);
        Assert.NotNull(user);
        Bearer(client, await Login(client, ct));
        await ExpectProfile(client, HttpStatusCode.OK, ct);
        await Rows(db).UpdateOneAsync(new BsonDocument("_id", user.Id), new BsonDocument("$set", new BsonDocument { { "AuthorizationRevision", new BsonInt64(9) }, { "SessionVersion", new BsonInt64(2) } }), cancellationToken: ct);
        await ExpectProfile(client, HttpStatusCode.Unauthorized, ct);
        Bearer(client, await Login(client, ct));
        await ExpectProfile(client, HttpStatusCode.OK, ct);
    });
}