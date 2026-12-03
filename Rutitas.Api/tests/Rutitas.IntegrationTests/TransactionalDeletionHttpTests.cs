using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Api.Security;
using Rutitas.Application.Interfaces;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class TransactionalDeletionHttpTests
{
    private const string Password = "Synthetic-test-only-2026!";
    private const string Email = "delete-tx@example.test";
    private sealed class Factory(IMongoDatabase db, IsolatedAuthControls controls, byte[] key, IIsolatedLogoutProbe? logoutProbe, IIsolatedDeletionProbe? deletionProbe, bool admitted) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDb:ConnectionString"] = "mongodb://127.0.0.1:1",
                ["MongoDb:DatabaseName"] = db.DatabaseNamespace.DatabaseName,
                ["Jwt:Issuer"] = "Rutitas.DeleteTx.Testing", ["Jwt:Audience"] = "Rutitas.DeleteTx.Client",
                ["Jwt:SigningKey"] = Convert.ToBase64String(key), ["AccountDeletionWorker:Enabled"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IMongoDatabase>(); services.AddSingleton<IMongoDatabase>(db);
                services.RemoveAll<IMongoClient>(); services.AddSingleton<IMongoClient>(db.Client);
                services.RemoveAll<ITokenRevocationRepository>(); services.AddSingleton<ITokenRevocationRepository>(controls);
                if (logoutProbe is not null) services.AddSingleton<IIsolatedLogoutProbe>(logoutProbe);
                if (deletionProbe is not null) services.AddSingleton<IIsolatedDeletionProbe>(deletionProbe);
                services.RemoveAll<Rutitas.Api.Services.IAccountDeletionAdmission>();
                services.AddSingleton<Rutitas.Api.Services.IAccountDeletionAdmission>(new FakeDeletionAdmission { CanSchedule = admitted });
                services.AddScoped<IsolatedTransactionalDeletion>();
                services.AddScoped<IsolatedTransactionalLogout>(); // ONLY this test host
            });
        }
    }

    private static async Task Lab(Func<HttpClient, IMongoDatabase, CancellationToken, Task> run, IIsolatedLogoutProbe? logoutProbe = null, IIsolatedDeletionProbe? deletionProbe = null, bool admitted = true)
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
        await db.CreateCollectionAsync("revoked_tokens", cancellationToken: ct);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var app = new Factory(db, controls, key, logoutProbe, deletionProbe, admitted);
            using var client = app.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(30);
            using var registered = await client.PostAsJsonAsync("/api/v1/auth/register", new { email = Email, password = Password, displayName = "Synthetic Delete" }, ct);
            Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
            await run(client, db, ct);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static async Task<string> Login(HttpClient client, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = Email, password = Password }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return json.RootElement.GetProperty("accessToken").GetString() ?? throw new InvalidOperationException("JWT missing.");
    }
    private static JwtSecurityToken Parse(string jwt) => new JwtSecurityTokenHandler().ReadJwtToken(jwt);
    private static async Task<HttpStatusCode> Request(HttpClient client, HttpMethod method, string path, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, ct);
        return response.StatusCode;
    }
    private static Task<HttpStatusCode> Logout(HttpClient client, string token, CancellationToken ct) => Request(client, HttpMethod.Post, "/api/v1/auth/logout", token, ct);
    private static Task<HttpStatusCode> Profile(HttpClient client, string token, CancellationToken ct) => Request(client, HttpMethod.Get, "/api/v1/users/me", token, ct);
    private static IMongoCollection<BsonDocument> Users(IMongoDatabase db) => db.GetCollection<BsonDocument>("users");
    private static IMongoCollection<RevokedToken> Markers(IMongoDatabase db) => db.GetCollection<RevokedToken>("revoked_tokens");
    private static Task<BsonDocument> Row(IMongoDatabase db, string token, CancellationToken ct) => Users(db).Find(new BsonDocument("_id", Parse(token).Subject)).SingleAsync(ct);
    private static async Task VerifyMarker(IMongoDatabase db, string token, CancellationToken ct)
    {
        var parsed = Parse(token);
        var marker = await Markers(db).Find(x => x.Jti == parsed.Id).SingleAsync(ct);
        Assert.Equal(parsed.ValidTo.AddSeconds(30), marker.ExpiresAt);
        var indexes = await (await Markers(db).Indexes.ListAsync(ct)).ToListAsync(ct);
        Assert.DoesNotContain(indexes, x => x.Contains("expireAfterSeconds"));
    }

    private static Task<HttpStatusCode> Delete(HttpClient client, string token, CancellationToken ct) => Request(client, HttpMethod.Delete, "/api/v1/users/me", token, ct);

    private sealed class Barrier : IIsolatedLogoutProbe, IIsolatedDeletionProbe
    {
        private int attempts, visits;
        public int Attempts => Volatile.Read(ref attempts);
        public TaskCompletionSource<bool> Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnAttempt() => Interlocked.Increment(ref attempts);
        public async Task BeforeCasAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref visits) != 1) return;
            Arrived.TrySetResult(true);
            await Release.Task.WaitAsync(ct);
        }
    }

    [Theory][InlineData(false)][InlineData(true)]
    public Task SchedulePreservesContractAndInvalidatesAllOldSessions(bool legacy) => Lab(async (client, db, ct) =>
    {
        var first = await Login(client, ct); var second = await Login(client, ct);
        if (legacy) await Users(db).UpdateOneAsync(new BsonDocument("_id", Parse(first).Subject),
            new BsonDocument("$unset", new BsonDocument("AuthorizationRevision", 1)), cancellationToken: ct);
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", first);
        using var response = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = json.RootElement;
        Assert.Equal(4, root.EnumerateObject().Count());
        Assert.Equal("pending_deletion", root.GetProperty("status").GetString());
        Assert.True(root.GetProperty("recoveryAllowed").GetBoolean());
        var requested = root.GetProperty("requestedAtUtc").GetDateTime();
        var deadline = root.GetProperty("deleteAfterUtc").GetDateTime();
        Assert.Equal(TimeSpan.FromDays(7), deadline - requested);
        var row = await Row(db, first, ct);
        Assert.Equal(new BsonInt64(1), row["AuthorizationRevision"]);
        Assert.Equal(new BsonInt64(2), row["SessionVersion"]);
        Assert.Equal("pending_deletion", row["Status"].AsString);
        Assert.Equal(requested, row["DeletionRequestedAtUtc"].AsBsonDateTime.ToUniversalTime());
        Assert.Equal(deadline, row["DeleteAfterUtc"].AsBsonDateTime.ToUniversalTime());
        Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, first, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, second, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await Delete(client, first, ct));
        using var denied = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = Email, password = Password }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal(row, await Row(db, first, ct));
    });

    [Fact] public Task ConcurrentDeletionHasOneTransition() => Lab(async (client, db, ct) =>
    {
        var first = await Login(client, ct); var second = await Login(client, ct);
        var results = await Task.WhenAll(Delete(client, first, ct), Delete(client, second, ct));
        Assert.Equal(1, results.Count(x => x == HttpStatusCode.Accepted));
        Assert.Equal(1, results.Count(x => x == HttpStatusCode.Unauthorized));
        var row = await Row(db, first, ct);
        Assert.Equal(new BsonInt64(1), row["AuthorizationRevision"]);
        Assert.Equal(new BsonInt64(2), row["SessionVersion"]);
        Assert.Equal("pending_deletion", row["Status"].AsString);
    });

    [Fact] public Task RejectedTransitionRollsBackRevision() => Lab(async (client, db, ct) =>
    {
        var token = await Login(client, ct); var before = await Row(db, token, ct);
        // CAS retains active status and passes this validator. The following state update fails.
        await db.RunCommandAsync<BsonDocument>(new BsonDocument {
            { "collMod", "users" }, { "validator", new BsonDocument("Status", "active") },
            { "validationLevel", "strict" }, { "validationAction", "error" }
        }, cancellationToken: ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Delete(client, token, ct));
        Assert.Equal(before, await Row(db, token, ct));
        Assert.Equal(HttpStatusCode.OK, await Profile(client, token, ct));
    });

    [Fact] public Task LogoutFirstDeniesRetriedDeletion()
    {
        var barrier = new Barrier();
        return Lab(async (client, db, ct) =>
        {
            var first = await Login(client, ct); var second = await Login(client, ct);
            var pending = Delete(client, first, ct);
            try
            {
                await barrier.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(8), ct);
                Assert.Equal(HttpStatusCode.NoContent, await Logout(client, first, ct));
            }
            finally { barrier.Release.TrySetResult(true); }
            Assert.Equal(HttpStatusCode.Unauthorized, await pending);
            Assert.True(barrier.Attempts >= 2);
            var row = await Row(db, first, ct);
            Assert.Equal(new BsonInt64(1), row["AuthorizationRevision"]);
            Assert.Equal(new BsonInt64(1), row["SessionVersion"]);
            Assert.Equal("active", row["Status"].AsString);
            await VerifyMarker(db, first, ct);
            Assert.Equal(HttpStatusCode.OK, await Profile(client, second, ct));
        }, deletionProbe: barrier);
    }

    [Fact] public Task DeletionFirstDeniesRetriedLogout()
    {
        var barrier = new Barrier();
        return Lab(async (client, db, ct) =>
        {
            var first = await Login(client, ct); var second = await Login(client, ct);
            var pending = Logout(client, first, ct);
            try
            {
                await barrier.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(8), ct);
                Assert.Equal(HttpStatusCode.Accepted, await Delete(client, first, ct));
            }
            finally { barrier.Release.TrySetResult(true); }
            Assert.Equal(HttpStatusCode.Unauthorized, await pending);
            Assert.True(barrier.Attempts >= 2);
            var row = await Row(db, first, ct);
            Assert.Equal(new BsonInt64(1), row["AuthorizationRevision"]);
            Assert.Equal(new BsonInt64(2), row["SessionVersion"]);
            Assert.Equal("pending_deletion", row["Status"].AsString);
            Assert.Equal(0L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, second, ct));
        }, logoutProbe: barrier);
    }

    [Fact] public Task MissingJwtCannotSchedule() => Lab(async (client, db, ct) =>
    {
        var token = await Login(client, ct); var before = await Row(db, token, ct);
        using var response = await client.DeleteAsync("/api/v1/users/me", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(before, await Row(db, token, ct));
    });

    [Fact] public Task AdmissionDisabledDoesNotMutateAccount() => Lab(async (client, db, ct) =>
    {
        var token = await Login(client, ct); var before = await Row(db, token, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Delete(client, token, ct));
        Assert.Equal(before, await Row(db, token, ct));
    }, admitted: false);
}
