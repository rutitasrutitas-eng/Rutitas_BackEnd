using MongoDB.Driver.Core.Events;
using System.Collections.Concurrent;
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

[Collection("019B commit fault tests")]
public sealed class TransactionalLogoutHttpTests
{
    private const string Password = "Synthetic-test-only-2026!";
    private const string Email = "logout-tx@example.test";
    private sealed class Factory(IMongoDatabase db, IsolatedAuthControls controls, byte[] key, IIsolatedLogoutProbe? probe) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDb:ConnectionString"] = "mongodb://127.0.0.1:1",
                ["MongoDb:DatabaseName"] = db.DatabaseNamespace.DatabaseName,
                ["Jwt:Issuer"] = "Rutitas.LogoutTx.Testing", ["Jwt:Audience"] = "Rutitas.LogoutTx.Client",
                ["Jwt:SigningKey"] = Convert.ToBase64String(key), ["AccountDeletionWorker:Enabled"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IMongoDatabase>(); services.AddSingleton<IMongoDatabase>(db);
                services.RemoveAll<IMongoClient>(); services.AddSingleton<IMongoClient>(db.Client);
                services.RemoveAll<ITokenRevocationRepository>(); services.AddSingleton<ITokenRevocationRepository>(controls);
                if (probe is not null) services.AddSingleton<IIsolatedLogoutProbe>(probe);
                services.AddScoped<IsolatedTransactionalLogout>(); // ONLY this test host
            });
        }
    }

    private static async Task Lab(Func<HttpClient, IMongoDatabase, CancellationToken, Task> run, bool rejectMarker = false, IIsolatedLogoutProbe? probe = null, Action<MongoClientSettings>? configureMongo = null)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_AUTHREV019A_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:27032/\?directConnection=true&replicaSet=rs[a-f0-9]{12}\z"))
            throw new InvalidOperationException("Dedicated synthetic replica set required.");
        var mongoSettings = MongoClientSettings.FromConnectionString(uri);
        configureMongo?.Invoke(mongoSettings);
        using var mongo = new MongoClient(mongoSettings);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (!hello.GetValue("isWritablePrimary", false).AsBoolean || hello.GetValue("setName", "").AsString != mongo.Settings.ReplicaSetName)
            throw new InvalidOperationException("Expected writable primary.");
        var db = mongo.GetDatabase("rutitas_authrev019a_test_" + Guid.NewGuid().ToString("N"));
        var controls = new IsolatedAuthControls(db);
        await controls.InitializeEmailIndexAsync(ct);
        if (rejectMarker)
        {
            // Real MongoDB validation failure AFTER the user CAS, before commit.
            await db.RunCommandAsync<BsonDocument>(new BsonDocument {
                { "create", "revoked_tokens" },
                { "validator", new BsonDocument("$jsonSchema", new BsonDocument("required", new BsonArray { "NeverWrittenInMarker" })) }
            }, cancellationToken: ct);
        }
        else await db.CreateCollectionAsync("revoked_tokens", cancellationToken: ct);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var app = new Factory(db, controls, key, probe);
            using var client = app.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(30);
            using var registered = await client.PostAsJsonAsync("/api/v1/auth/register", new { email = Email, password = Password, displayName = "Synthetic Logout" }, ct);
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

    [Theory][InlineData(false)][InlineData(true)]
    public Task AtomicLogoutPreservesOtherSessionAndLegacyMapping(bool legacy) => Lab(async (client, db, ct) =>
    {
        var first = await Login(client, ct); var second = await Login(client, ct);
        var id = Parse(first).Subject;
        if (legacy) await Users(db).UpdateOneAsync(new BsonDocument("_id", id), new BsonDocument("$unset", new BsonDocument("AuthorizationRevision", 1)), cancellationToken: ct);
        var before = await Row(db, first, ct);
        Assert.Equal(HttpStatusCode.NoContent, await Logout(client, first, ct));
        var after = await Row(db, first, ct);
        Assert.Equal(new BsonInt64(1), after["AuthorizationRevision"]);
        Assert.Equal(before["SessionVersion"], after["SessionVersion"]);
        Assert.Equal(before["Status"], after["Status"]);
        await VerifyMarker(db, first, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, first, ct));
        Assert.Equal(HttpStatusCode.OK, await Profile(client, second, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await Logout(client, first, ct));
        Assert.Equal(after, await Row(db, first, ct));
        Assert.Equal(1L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
    });

    [Fact] public Task ConcurrentSameJtiDoesNotIncrementTwice() => Lab(async (client, db, ct) =>
    {
        var token = await Login(client, ct);
        var results = await Task.WhenAll(Logout(client, token, ct), Logout(client, token, ct));
        Assert.Equal(1, results.Count(x => x == HttpStatusCode.NoContent));
        Assert.Equal(1, results.Count(x => x == HttpStatusCode.Unauthorized));
        Assert.Equal(new BsonInt64(1), (await Row(db, token, ct))["AuthorizationRevision"]);
        await VerifyMarker(db, token, ct);
        Assert.Equal(1L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
    });

    [Fact] public Task ConcurrentDistinctJtisSerializeWithoutRevokingThirdSession() => Lab(async (client, db, ct) =>
    {
        var first = await Login(client, ct); var second = await Login(client, ct); var third = await Login(client, ct);
        var results = await Task.WhenAll(Logout(client, first, ct), Logout(client, second, ct));
        Assert.All(results, x => Assert.Equal(HttpStatusCode.NoContent, x));
        var row = await Row(db, first, ct);
        Assert.Equal(new BsonInt64(2), row["AuthorizationRevision"]);
        Assert.Equal(new BsonInt64(1), row["SessionVersion"]);
        await VerifyMarker(db, first, ct); await VerifyMarker(db, second, ct);
        Assert.Equal(2L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
        Assert.Equal(HttpStatusCode.OK, await Profile(client, third, ct));
    });

    [Fact] public Task RejectedMarkerRollsBackCasAndLeavesSessionValid() => Lab(async (client, db, ct) =>
    {
        var token = await Login(client, ct);
        var before = await Row(db, token, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Logout(client, token, ct));
        Assert.Equal(before, await Row(db, token, ct));
        Assert.Equal(0L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
        Assert.Equal(HttpStatusCode.OK, await Profile(client, token, ct));
    }, rejectMarker: true);

    [Fact] public Task InvalidSignatureCannotModifyAuthority() => Lab(async (client, db, ct) =>
    {
        var token = await Login(client, ct); var before = await Row(db, token, ct);
        var parts = token.Split('.');
        // Change a significant signature character, not a padding bit.
        parts[2] = (parts[2][0] == 'A' ? "B" : "A") + parts[2][1..];
        Assert.Equal(HttpStatusCode.Unauthorized, await Logout(client, string.Join('.', parts), ct));
        Assert.Equal(before, await Row(db, token, ct));
        Assert.Equal(0L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
    });

    // This is a test-only synthetic writer, not a connected recurring endpoint.
    private static readonly TransactionOptions B1Tx = new(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);

    private sealed class B1Barrier : IIsolatedLogoutProbe
    {
        private int attempts;
        private int visits;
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

    // The token originates from real HTTP login. This helper simulates only the
    // persisted-authority part of a protected writer; it is NOT an authenticator.
    private static async Task<bool> B1ProtectedWrite(IMongoDatabase db, string raw,
        B1Barrier? barrier, CancellationToken ct)
    {
        var jwt = Parse(raw);
        var guard = new IsolatedAuthorizationRevisionStore(db);
        var effects = db.GetCollection<BsonDocument>("guarded_test_effects");
        var expectedVersion = long.Parse(jwt.Claims.Single(x => x.Type == "sessionVersion").Value,
            System.Globalization.CultureInfo.InvariantCulture);
        using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
        return await session.WithTransactionAsync(async (s, token) =>
        {
            barrier?.OnAttempt();
            var current = await guard.ReadAsync(s, jwt.Subject, token);
            if (current.Status != "active" || current.SessionVersion != expectedVersion ||
                await Markers(db).Find(s, x => x.Jti == jwt.Id).AnyAsync(token)) return false;
            if (barrier is not null) await barrier.BeforeCasAsync(token);
            await guard.AcquireAsync(s, current, token);
            await effects.InsertOneAsync(s, new BsonDocument("_id", "synthetic-effect"), cancellationToken: token);
            return true;
        }, B1Tx, ct);
    }

    [Fact] public Task B1_ProtectedCommitFirstForcesLogoutRetry()
    {
        var barrier = new B1Barrier();
        return Lab(async (client, db, ct) =>
        {
            var token = await Login(client, ct);
            await db.CreateCollectionAsync("guarded_test_effects", cancellationToken: ct);
            var pending = Logout(client, token, ct);
            try
            {
                await barrier.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(8), ct);
                Assert.True(await B1ProtectedWrite(db, token, null, ct));
            }
            finally { barrier.Release.TrySetResult(true); }
            Assert.Equal(HttpStatusCode.NoContent, await pending);
            Assert.True(barrier.Attempts >= 2, "Logout body must retry after stale snapshot.");
            Assert.Equal(new BsonInt64(2), (await Row(db, token, ct))["AuthorizationRevision"]);
            Assert.Equal(1L, await db.GetCollection<BsonDocument>("guarded_test_effects").CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            await VerifyMarker(db, token, ct);
            Assert.Equal(1L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, token, ct));
        }, probe: barrier);
    }

    [Fact] public Task B1_LogoutCommitFirstDeniesRetriedProtectedWriter() => Lab(async (client, db, ct) =>
    {
        var token = await Login(client, ct);
        await db.CreateCollectionAsync("guarded_test_effects", cancellationToken: ct);
        var barrier = new B1Barrier();
        var pending = B1ProtectedWrite(db, token, barrier, ct);
        try
        {
            await barrier.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(8), ct);
            Assert.Equal(HttpStatusCode.NoContent, await Logout(client, token, ct));
        }
        finally { barrier.Release.TrySetResult(true); }
        Assert.False(await pending);
        Assert.True(barrier.Attempts >= 2, "Protected writer must retry after stale snapshot.");
        Assert.Equal(new BsonInt64(1), (await Row(db, token, ct))["AuthorizationRevision"]);
        Assert.Equal(0L, await db.GetCollection<BsonDocument>("guarded_test_effects").CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
        await VerifyMarker(db, token, ct);
    });

    [Fact] public Task B1_ChangedSessionVersionDeniesRetriedLogout()
    {
        var barrier = new B1Barrier();
        return Lab(async (client, db, ct) =>
        {
            var token = await Login(client, ct);
            var jwt = Parse(token);
            var pending = Logout(client, token, ct);
            try
            {
                await barrier.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(8), ct);
                var guard = new IsolatedAuthorizationRevisionStore(db);
                using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
                session.StartTransaction(B1Tx);
                var current = await guard.ReadAsync(session, jwt.Subject, ct);
                await guard.AcquireAsync(session, current, ct);
                var changed = await Users(db).UpdateOneAsync(session, new BsonDocument("_id", jwt.Subject),
                    new BsonDocument("$inc", new BsonDocument("SessionVersion", new BsonInt64(1))), cancellationToken: ct);
                Assert.Equal(1L, changed.ModifiedCount);
                await session.CommitTransactionAsync(ct);
            }
            finally { barrier.Release.TrySetResult(true); }
            Assert.Equal(HttpStatusCode.Unauthorized, await pending);
            Assert.True(barrier.Attempts >= 2, "Logout must revalidate after stale snapshot.");
            var row = await Row(db, token, ct);
            Assert.Equal(new BsonInt64(1), row["AuthorizationRevision"]);
            Assert.Equal(new BsonInt64(2), row["SessionVersion"]);
            Assert.Equal(0L, await Markers(db).CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, token, ct));
            Assert.Equal(HttpStatusCode.OK, await Profile(client, await Login(client, ct), ct));
        }, probe: barrier);
    }

    // B2: local fault lab only. No changes to the production transaction implementation.
    private sealed class B2Probe : IIsolatedLogoutProbe
    {
        private int attempts;
        public int Attempts => Volatile.Read(ref attempts);
        public void OnAttempt() => Interlocked.Increment(ref attempts);
        public Task BeforeCasAsync(CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class B2Monitor
    {
        public string AppName { get; } = "rutitas-logout-fault-" + Guid.NewGuid().ToString("N");
        public ConcurrentQueue<string> CommitIdentities { get; } = new();
        private int uncertainReplies;
        public int UncertainReplies => Volatile.Read(ref uncertainReplies);
        public void Configure(MongoClientSettings settings)
        {
            var expected = Environment.GetEnvironmentVariable("RUTITAS_LOGOUT_COMMIT_FAULT_LAB");
            if (string.IsNullOrEmpty(expected) || expected != settings.ReplicaSetName)
                throw new InvalidOperationException("Explicit dedicated commit fault lab required.");
            settings.ApplicationName = AppName;
            settings.ClusterConfigurator = cb =>
            {
                cb.Subscribe<CommandStartedEvent>(e =>
                {
                    if (e.CommandName == "commitTransaction")
                        CommitIdentities.Enqueue(e.Command["lsid"].ToJson() + ":" + e.Command["txnNumber"].AsInt64);
                });
                cb.Subscribe<CommandSucceededEvent>(e =>
                {
                    if (e.CommandName == "commitTransaction" &&
                        e.Reply.TryGetValue("writeConcernError", out var wc) && wc.IsBsonDocument &&
                        wc.AsBsonDocument.GetValue("code", -1).ToInt32() == 64)
                        Interlocked.Increment(ref uncertainReplies);
                });
            };
        }
    }

    [Fact] public Task B2_RecoverableCommitUncertainty() => B2_Run(false);
    [Fact] public Task B2_PersistentCommitUncertainty() => B2_Run(true);
    private static Task B2_Run(bool persistent)
    {
        var probe = new B2Probe();
        var monitor = new B2Monitor();
        return Lab(async (client, db, ct) =>
        {
            var first = await Login(client, ct);
            var second = await Login(client, ct);
            var admin = db.Client.GetDatabase("admin");
            // writeConcernError is injected into the commit reply, rather than replacing
            // the execution with an errorCode. No token or session identifier is logged.
            BsonValue mode = persistent ? new BsonString("alwaysOn") : new BsonDocument("times", 1);
            var data = new BsonDocument
            {
                { "failCommands", new BsonArray { "commitTransaction" } },
                { "appName", monitor.AppName },
                { "writeConcernError", new BsonDocument { { "code", 64 }, { "codeName", "WriteConcernFailed" }, { "errmsg", "Synthetic commit acknowledgement uncertainty" } } }
            };
            if (persistent) { data.Add("blockConnection", true); data.Add("blockTimeMS", 250); }
            HttpStatusCode response;
            try
            {
                var enabled = await admin.RunCommandAsync<BsonDocument>(new BsonDocument
                {
                    { "configureFailPoint", "failCommand" }, { "mode", mode }, { "data", data }
                }, cancellationToken: ct);
                Assert.Equal(1.0, enabled["ok"].ToDouble());
                response = await Logout(client, first, ct);
            }
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await admin.RunCommandAsync<BsonDocument>(new BsonDocument
                {
                    { "configureFailPoint", "failCommand" }, { "mode", "off" }
                }, cancellationToken: cleanup.Token);
            }
            Assert.True(monitor.UncertainReplies >= 1, "Must observe a real commit write concern error 64.");
            var commits = monitor.CommitIdentities.ToArray();
            Assert.True(commits.Length >= 2, "Must retry the commit command.");
            Assert.Single(commits.Distinct(StringComparer.Ordinal));
            Assert.Equal(1, probe.Attempts);
            Assert.Equal(persistent ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.NoContent, response);
            var user = await Users(db).WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority)
                .Find(new BsonDocument("_id", Parse(first).Subject)).SingleAsync(ct);
            Assert.Equal(new BsonInt64(1), user["AuthorizationRevision"]);
            Assert.Equal(new BsonInt64(1), user["SessionVersion"]);
            Assert.Equal(1L, await Markers(db).WithReadConcern(ReadConcern.Majority)
                .CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
            await VerifyMarker(db, first, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, first, ct));
            Assert.Equal(HttpStatusCode.OK, await Profile(client, second, ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Logout(client, first, ct));
            Assert.Equal(new BsonInt64(1), (await Row(db, first, ct))["AuthorizationRevision"]);
        }, probe: probe, configureMongo: monitor.Configure);
    }
}
