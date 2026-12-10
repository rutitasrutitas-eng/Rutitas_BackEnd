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
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

// TestServer invokes the actual API pipeline, controllers and JWT validation.
// Only the revocation repository is substituted with the already-tested isolated adapter.
public sealed class IsolatedAuthControlsHttpTests
{
    private const string Password = "Synthetic-test-only-2026!";
    private const string Issuer = "Rutitas.AuthControls03.Testing";
    private const string Audience = "Rutitas.AuthControls03.Client";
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

    [Fact] public Task ConcurrentNormalizedRegistrationCreatesOnePersistedUser() => Lab(async (client, db, _, ct) =>
    {
        var responses = await Task.WhenAll(Register(client, Email, ct), Register(client, "  HTTP-CONTROLS@EXAMPLE.TEST  ", ct));
        try
        {
            Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Conflict);
            var rows = db.GetCollection<User>("users");
            Assert.Equal(1L, await rows.CountDocumentsAsync(Builders<User>.Filter.Empty, cancellationToken: ct));
            Assert.Equal(1L, await rows.CountDocumentsAsync(x => x.Email == Email, cancellationToken: ct));
        }
        finally { foreach (var res in responses) res.Dispose(); }
    });

    [Fact] public Task LoginProfilePatchAndPersistenceUseRealMongoRepository() => Lab(async (client, db, _, ct) =>
    {
        await RegisterOne(client, ct);
        Bearer(client, await Login(client, ct));
        await ExpectProfile(client, HttpStatusCode.OK, ct);
        using var req = new HttpRequestMessage(HttpMethod.Patch, "/api/v1/users/me") { Content = JsonContent.Create(new { displayName = "Synthetic updated" }) };
        using var res = await client.SendAsync(req, ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var user = await new MongoUserRepository(db).GetByEmailAsync(Email, ct);
        Assert.NotNull(user); Assert.Equal("Synthetic updated", user.DisplayName);
        Assert.Equal(1L, user.SessionVersion);
        using var next = await client.GetAsync("/api/v1/users/me", ct);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        using var json = JsonDocument.Parse(await next.Content.ReadAsStringAsync(ct));
        Assert.Equal("Synthetic updated", json.RootElement.GetProperty("displayName").GetString());
    });

    [Fact] public Task RealLogoutPersistsMarkerAndRejectsOnlyRevokedSession() => Lab(async (client, db, _, ct) =>
    {
        await RegisterOne(client, ct);
        var first = await Login(client, ct); var second = await Login(client, ct);
        Assert.True(new JwtSecurityTokenHandler().ReadJwtToken(first).Id != new JwtSecurityTokenHandler().ReadJwtToken(second).Id);
        Bearer(client, first); await ExpectProfile(client, HttpStatusCode.OK, ct);
        await Logout(client, ct); await VerifyMarker(db, first, ct);
        await ExpectProfile(client, HttpStatusCode.Unauthorized, ct);
        Bearer(client, second); await ExpectProfile(client, HttpStatusCode.OK, ct);
    });

    [Fact] public Task JwtInsideClockSkewCanBeRevokedAndOutsideSkewIsRejected() => Lab(async (client, db, key, ct) =>
    {
        await RegisterOne(client, ct);
        var user = await new MongoUserRepository(db).GetByEmailAsync(Email, ct);
        Assert.NotNull(user);
        // The issuer key is ephemeral and restricted to this one synthetic TestServer.
        // Construct time-bound JWTs to exercise the actual middleware without sleeping.
        string Sign(DateTime expires) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            Issuer, Audience, new[] { new Claim("sub", user.Id), new Claim("jti", Guid.NewGuid().ToString("N")),
            new Claim("sessionVersion", "1"), new Claim("role", "user") },
            expires.AddMinutes(-2), expires, new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256)));
        var outside = Sign(DateTime.UtcNow.AddSeconds(-90));
        Bearer(client, outside); await ExpectProfile(client, HttpStatusCode.Unauthorized, ct);
        var inside = Sign(DateTime.UtcNow.AddSeconds(-2));
        Bearer(client, inside); await ExpectProfile(client, HttpStatusCode.OK, ct);
        await Logout(client, ct); await VerifyMarker(db, inside, ct);
        await ExpectProfile(client, HttpStatusCode.Unauthorized, ct);
    });
}
