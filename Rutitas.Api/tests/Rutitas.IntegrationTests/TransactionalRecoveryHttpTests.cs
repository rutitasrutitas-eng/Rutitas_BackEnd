using System.Collections.Concurrent;
using MongoDB.Driver.Core.Events;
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

[CollectionDefinition("019B commit fault tests", DisableParallelization = true)]
public sealed class TransitionCommitFaultCollection { }

[Collection("019B commit fault tests")]
public sealed class TransactionalRecoveryHttpTests
{
    private const string Password = "Synthetic-test-only-2026!";
    private const string Email = "recovery-tx@example.test";
    private sealed class Factory(IMongoDatabase db, IsolatedAuthControls controls, byte[] key, IIsolatedLogoutProbe? logoutProbe, IIsolatedDeletionProbe? deletionProbe, bool admitted) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDb:ConnectionString"] = "mongodb://127.0.0.1:1",
                ["MongoDb:DatabaseName"] = db.DatabaseNamespace.DatabaseName,
                ["Jwt:Issuer"] = "Rutitas.RecoveryTx.Testing", ["Jwt:Audience"] = "Rutitas.RecoveryTx.Client",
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
                services.RemoveAll<IRecoveryTokenRepository>();
                services.AddScoped<IRecoveryTokenRepository, IsolatedTransactionalRecovery>();
                services.AddScoped<IsolatedTransactionalLogout>(); // ONLY this test host
            });
        }
    }

    private static async Task Lab(Func<HttpClient, IMongoDatabase, CancellationToken, Task> run, IIsolatedLogoutProbe? logoutProbe = null, IIsolatedDeletionProbe? deletionProbe = null, bool admitted = true, Action<MongoClientSettings>? configureMongo = null)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_AUTHREV019A_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:27032/\?directConnection=true&replicaSet=rs[a-f0-9]{12}\z"))
            throw new InvalidOperationException("Dedicated synthetic replica set required.");
        var settings = MongoClientSettings.FromConnectionString(uri);
        configureMongo?.Invoke(settings);
        using var mongo = new MongoClient(settings);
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
            using var registered = await client.PostAsJsonAsync("/api/v1/auth/register", new { email = Email, password = Password, displayName = "Synthetic Recovery" }, ct);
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

    private static async Task<string> Issue(HttpClient client, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/auth/deletion/recovery", new { email = Email, password = Password }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal(300, json.RootElement.GetProperty("expiresIn").GetInt32());
        var value = json.RootElement.GetProperty("recoveryToken").GetString()!;
        Assert.True(value.Length == 64 && value.All(Uri.IsHexDigit));
        return value;
    }
    private static Task<HttpStatusCode> Cancel(HttpClient client, string token, CancellationToken ct) =>
        Request(client, HttpMethod.Post, "/api/v1/users/me/deletion/cancel", token, ct);
    private static Task<HttpStatusCode> Status(HttpClient client, string token, CancellationToken ct) =>
        Request(client, HttpMethod.Get, "/api/v1/users/me/deletion", token, ct);
    private static async Task<string> Pending(HttpClient client, CancellationToken ct)
    {
        var jwt = await Login(client, ct);
        Assert.Equal(HttpStatusCode.Accepted, await Delete(client, jwt, ct));
        return jwt;
    }
    private static void Authority(BsonDocument row, long revision, long version, string status)
    {
        Assert.Equal(new BsonInt64(revision), row["AuthorizationRevision"]);
        Assert.Equal(new BsonInt64(version), row["SessionVersion"]);
        Assert.Equal(status, row["Status"].AsString);
    }
    [Fact] public Task RecoveryConsumesTokenAndInvalidatesOldJwt() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct);
        var recovery = await Issue(client, ct);
        var issued = await Row(db, old, ct);
        Authority(issued, 2, 2, "pending_deletion");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(recovery))), issued["RecoveryTokenHash"].AsString);
        Assert.Equal(HttpStatusCode.OK, await Status(client, recovery, ct));
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users/me/deletion/cancel");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", recovery);
        using var response = await client.SendAsync(req, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.True(json.RootElement.GetProperty("requiresLogin").GetBoolean());
        Assert.True(json.RootElement.GetProperty("deletionCancelled").GetBoolean());
        var restored = await Row(db, old, ct);
        Authority(restored, 3, 3, "active");
        Assert.False(restored.Contains("RecoveryTokenHash"));
        Assert.False(restored.Contains("RecoveryTokenExpiresAtUtc"));
        Assert.False(restored.Contains("DeleteAfterUtc"));
        Assert.False(restored.Contains("DeletionRequestedAtUtc"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, recovery, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, old, ct));
        Assert.Equal(HttpStatusCode.OK, await Profile(client, await Login(client, ct), ct));
    });
    [Fact] public Task RotationInvalidatesPriorRecoveryToken() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct); var a = await Issue(client, ct); var b = await Issue(client, ct);
        Assert.NotEqual(a, b); Authority(await Row(db, old, ct), 3, 2, "pending_deletion");
        Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, a, ct));
        Assert.Equal(HttpStatusCode.OK, await Cancel(client, b, ct));
        Authority(await Row(db, old, ct), 4, 3, "active");
    });
    [Fact] public Task ExpiredRecoveryTokenDoesNotRestore() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct); var recovery = await Issue(client, ct);
        await Users(db).UpdateOneAsync(new BsonDocument("_id", Parse(old).Subject), new BsonDocument("$set", new BsonDocument("RecoveryTokenExpiresAtUtc", DateTime.UtcNow.AddMinutes(-1))), cancellationToken: ct);
        var before = await Row(db, old, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, recovery, ct));
        Assert.Equal(before, await Row(db, old, ct));
    });
    [Fact] public Task PassedDeletionDeadlineDoesNotRestore() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct); var recovery = await Issue(client, ct);
        await Users(db).UpdateOneAsync(new BsonDocument("_id", Parse(old).Subject), new BsonDocument("$set", new BsonDocument("DeleteAfterUtc", DateTime.UtcNow.AddMinutes(-1))), cancellationToken: ct);
        var before = await Row(db, old, ct);
        Assert.Equal(HttpStatusCode.Gone, await Cancel(client, recovery, ct));
        Assert.Equal(before, await Row(db, old, ct));
    });
    [Fact] public Task ConcurrentRecoveryConsumesOnlyOnce() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct); var recovery = await Issue(client, ct);
        var responses = await Task.WhenAll(Cancel(client, recovery, ct), Cancel(client, recovery, ct));
        Assert.Equal(1, responses.Count(x => x == HttpStatusCode.OK));
        Assert.All(responses.Where(x => x != HttpStatusCode.OK), x => Assert.True(x == HttpStatusCode.Conflict || x == HttpStatusCode.Unauthorized));
        Authority(await Row(db, old, ct), 3, 3, "active");
    });
    [Fact] public Task RecoveryRollbackRetainsCredentialAndRevision() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct); var recovery = await Issue(client, ct); var before = await Row(db, old, ct);
        await db.RunCommandAsync<BsonDocument>(new BsonDocument { { "collMod", "users" }, { "validator", new BsonDocument("Status", "pending_deletion") }, { "validationLevel", "strict" }, { "validationAction", "error" } }, cancellationToken: ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Cancel(client, recovery, ct));
        Assert.Equal(before, await Row(db, old, ct));
        Assert.Equal(HttpStatusCode.OK, await Status(client, recovery, ct));
    });
    [Fact] public Task WrongPasswordCannotIssueRecoveryToken() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct); var before = await Row(db, old, ct);
        using var response = await client.PostAsJsonAsync("/api/v1/auth/deletion/recovery", new { email = Email, password = "IncorrectSyntheticPassword!" }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(before, await Row(db, old, ct));
    });
    [Fact] public Task OrdinaryJwtCannotActAsRecoveryCredential() => Lab(async (client, db, ct) =>
    {
        var old = await Pending(client, ct); var before = await Row(db, old, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, old, ct));
        Assert.Equal(before, await Row(db, old, ct));
    });

    // The fault window is armed only after prerequisite HTTP calls finish.
    private sealed class TransitionCommitMonitor
    {
        public string AppName { get; } = "rutitas-transition-fault-" + Guid.NewGuid().ToString("N");
        private int armed, uncertain, writes;
        public int Uncertain => Volatile.Read(ref uncertain);
        public int Writes => Volatile.Read(ref writes);
        public ConcurrentQueue<string> Commits { get; } = new();
        public void Arm() => Volatile.Write(ref armed, 1);
        public void Disarm() => Volatile.Write(ref armed, 0);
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
                    if (Volatile.Read(ref armed) == 0) return;
                    if (e.CommandName == "commitTransaction")
                        Commits.Enqueue(e.Command["lsid"].ToJson() + ":" + e.Command["txnNumber"].AsInt64);
                    if ((e.CommandName == "update" || e.CommandName == "findAndModify") &&
                        e.Command.TryGetValue("autocommit", out var auto) && auto.IsBoolean && !auto.AsBoolean)
                        Interlocked.Increment(ref writes);
                });
                cb.Subscribe<CommandSucceededEvent>(e =>
                {
                    if (Volatile.Read(ref armed) != 0 && e.CommandName == "commitTransaction" &&
                        e.Reply.TryGetValue("writeConcernError", out var wc) && wc.IsBsonDocument &&
                        wc.AsBsonDocument.GetValue("code", -1).ToInt32() == 64)
                        Interlocked.Increment(ref uncertain);
                });
            };
        }
        public async Task<T> Run<T>(IMongoDatabase db, bool persistent, Func<Task<T>> action, CancellationToken ct)
        {
            var admin = db.Client.GetDatabase("admin");
            BsonValue mode = persistent ? new BsonString("alwaysOn") : new BsonDocument("times", 1);
            var data = new BsonDocument {
                { "failCommands", new BsonArray { "commitTransaction" } }, { "appName", AppName },
                { "writeConcernError", new BsonDocument { { "code", 64 }, { "codeName", "WriteConcernFailed" }, { "errmsg", "Synthetic commit acknowledgement uncertainty" } } }
            };
            if (persistent) { data.Add("blockConnection", true); data.Add("blockTimeMS", 250); }
            T result;
            try
            {
                var enabled = await admin.RunCommandAsync<BsonDocument>(new BsonDocument {
                    { "configureFailPoint", "failCommand" }, { "mode", mode }, { "data", data }
                }, cancellationToken: ct);
                Assert.Equal(1.0, enabled["ok"].ToDouble());
                Arm();
                result = await action();
            }
            finally
            {
                Disarm();
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await admin.RunCommandAsync<BsonDocument>(new BsonDocument {
                    { "configureFailPoint", "failCommand" }, { "mode", "off" }
                }, cancellationToken: cleanup.Token);
            }
            Assert.True(Uncertain >= 1, "Must observe commit write concern error 64.");
            var commits = Commits.ToArray();
            Assert.True(commits.Length >= 2, "Must retry commit.");
            Assert.Single(commits.Distinct(StringComparer.Ordinal));
            Assert.Equal(2, Writes); // CAS and one state/token mutation; no replay of the body.
            return result;
        }
    }

    private static Task<BsonDocument> MajorityRow(IMongoDatabase db, string jwt, CancellationToken ct) =>
        Users(db).WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority)
            .Find(new BsonDocument("_id", Parse(jwt).Subject)).SingleAsync(ct);

    [Fact] public Task C05_DeleteRecoverable() => C05_Delete(false);
    [Fact] public Task C05_DeletePersistent() => C05_Delete(true);
    private static Task C05_Delete(bool persistent)
    {
        var monitor = new TransitionCommitMonitor();
        return Lab(async (client, db, ct) =>
        {
            var a = await Login(client, ct); var b = await Login(client, ct);
            var response = await monitor.Run(db, persistent, () => Delete(client, a, ct), ct);
            Assert.Equal(persistent ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Accepted, response);
            var row = await MajorityRow(db, a, ct);
            Authority(row, 1, 2, "pending_deletion");
            Assert.Equal(TimeSpan.FromDays(7), row["DeleteAfterUtc"].AsBsonDateTime.ToUniversalTime() - row["DeletionRequestedAtUtc"].AsBsonDateTime.ToUniversalTime());
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, a, ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, b, ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Delete(client, a, ct));
            Assert.Equal(row, await MajorityRow(db, a, ct));
        }, configureMongo: monitor.Configure);
    }
    [Fact] public Task C05_IssueRecoverable() => C05_Issue(false);
    [Fact] public Task C05_IssuePersistent() => C05_Issue(true);
    private static Task C05_Issue(bool persistent)
    {
        var monitor = new TransitionCommitMonitor();
        return Lab(async (client, db, ct) =>
        {
            var old = await Pending(client, ct);
            using var response = await monitor.Run(db, persistent, () => client.PostAsJsonAsync("/api/v1/auth/deletion/recovery", new { email = Email, password = Password }, ct), ct);
            Assert.Equal(persistent ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var row = await MajorityRow(db, old, ct);
            Authority(row, 2, 2, "pending_deletion");
            var hash = row["RecoveryTokenHash"].AsString;
            Assert.True(hash.Length == 64 && hash.All(Uri.IsHexDigit));
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, old, ct));
            if (persistent)
            {
                Assert.False(json.RootElement.TryGetProperty("recoveryToken", out _));
                // A NEW explicit authenticated issuance is allowed; never replay the old response.
                var fresh = await Issue(client, ct);
                var freshRow = await MajorityRow(db, old, ct);
                Authority(freshRow, 3, 2, "pending_deletion");
                Assert.NotEqual(hash, freshRow["RecoveryTokenHash"].AsString);
                Assert.Equal(Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fresh))), freshRow["RecoveryTokenHash"].AsString);
                Assert.Equal(HttpStatusCode.OK, await Status(client, fresh, ct));
            }
            else
            {
                var recovery = json.RootElement.GetProperty("recoveryToken").GetString()!;
                Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(recovery))));
                Assert.Equal(HttpStatusCode.OK, await Status(client, recovery, ct));
                Assert.Equal(row, await MajorityRow(db, old, ct));
            }
        }, configureMongo: monitor.Configure);
    }
    [Fact] public Task C05_CancelRecoverable() => C05_Cancel(false);
    [Fact] public Task C05_CancelPersistent() => C05_Cancel(true);
    private static Task C05_Cancel(bool persistent)
    {
        var monitor = new TransitionCommitMonitor();
        return Lab(async (client, db, ct) =>
        {
            var old = await Pending(client, ct); var recovery = await Issue(client, ct);
            var response = await monitor.Run(db, persistent, () => Cancel(client, recovery, ct), ct);
            Assert.Equal(persistent ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, response);
            var row = await MajorityRow(db, old, ct);
            Authority(row, 3, 3, "active");
            foreach (var field in new[] { "RecoveryTokenHash", "RecoveryTokenExpiresAtUtc", "DeleteAfterUtc", "DeletionRequestedAtUtc" })
                Assert.False(row.Contains(field));
            Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, recovery, ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, old, ct));
            var after = await MajorityRow(db, old, ct);
            Assert.Equal(row, after);
            Assert.Equal(HttpStatusCode.OK, await Profile(client, await Login(client, ct), ct));
            Authority(await MajorityRow(db, old, ct), 3, 3, "active");
        }, configureMongo: monitor.Configure);
    }

    // Full lifecycle through the actual HTTP API in the existing isolated fixture.
    // Two cycles deliberately reuse historical credentials, never real user data.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task B05_CompleteAuthorizationLifecycle(bool legacy) => Lab(async (client, db, ct) =>
    {
        var a = await Login(client, ct);
        var b = await Login(client, ct);
        var id = Parse(a).Subject;
        Assert.Equal(id, Parse(b).Subject);
        if (legacy)
        {
            var changed = await Users(db).UpdateOneAsync(new BsonDocument("_id", id),
                new BsonDocument("$unset", new BsonDocument("AuthorizationRevision", 1)), cancellationToken: ct);
            Assert.Equal(1L, changed.ModifiedCount);
            Assert.False((await MajorityRow(db, a, ct)).Contains("AuthorizationRevision"));
        }
        else Authority(await MajorityRow(db, a, ct), 0, 1, "active");

        Assert.Equal(HttpStatusCode.NoContent, await Logout(client, a, ct));
        Authority(await MajorityRow(db, a, ct), 1, 1, "active");
        await VerifyMarker(db, a, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, a, ct));
        Assert.Equal(HttpStatusCode.OK, await Profile(client, b, ct));

        Assert.Equal(HttpStatusCode.Accepted, await Delete(client, b, ct));
        Authority(await MajorityRow(db, b, ct), 2, 2, "pending_deletion");
        var rotated = await Issue(client, ct);
        Authority(await MajorityRow(db, b, ct), 3, 2, "pending_deletion");
        var first = await Issue(client, ct);
        Authority(await MajorityRow(db, b, ct), 4, 2, "pending_deletion");
        Assert.False(string.Equals(rotated, first, StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, rotated, ct));
        Assert.Equal(HttpStatusCode.OK, await Cancel(client, first, ct));
        Authority(await MajorityRow(db, b, ct), 5, 3, "active");

        var c = await Login(client, ct);
        Assert.Equal(id, Parse(c).Subject);
        Assert.Equal(HttpStatusCode.OK, await Profile(client, c, ct));
        foreach (var historical in new[] { a, b })
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, historical, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(client, first, ct));

        Assert.Equal(HttpStatusCode.Accepted, await Delete(client, c, ct));
        Authority(await MajorityRow(db, c, ct), 6, 4, "pending_deletion");
        var second = await Issue(client, ct);
        var pending = await MajorityRow(db, c, ct);
        Authority(pending, 7, 4, "pending_deletion");
        Assert.False(string.Equals(first, second, StringComparison.Ordinal));
        foreach (var historical in new[] { rotated, first })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(client, historical, ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, historical, ct));
        }
        foreach (var historical in new[] { a, b, c })
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, historical, ct));
        Assert.Equal(pending, await MajorityRow(db, c, ct));
        Assert.Equal(HttpStatusCode.OK, await Status(client, second, ct));
        Assert.Equal(HttpStatusCode.OK, await Cancel(client, second, ct));
        var restored = await MajorityRow(db, c, ct);
        Authority(restored, 8, 5, "active");
        foreach (var field in new[] { "RecoveryTokenHash", "RecoveryTokenExpiresAtUtc", "DeleteAfterUtc", "DeletionRequestedAtUtc" })
            Assert.False(restored.Contains(field));
        foreach (var historical in new[] { rotated, first, second })
            Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(client, historical, ct));
        foreach (var historical in new[] { a, b, c })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await Profile(client, historical, ct));
            Assert.Equal(HttpStatusCode.Unauthorized, await Logout(client, historical, ct));
        }
        Assert.Equal(restored, await MajorityRow(db, c, ct));
        var fresh = await Login(client, ct);
        Assert.Equal(id, Parse(fresh).Subject);
        Assert.Equal(HttpStatusCode.OK, await Profile(client, fresh, ct));
        Authority(await MajorityRow(db, fresh, ct), 8, 5, "active");
        await VerifyMarker(db, a, ct);
        Assert.Equal(1L, await Markers(db).WithReadConcern(ReadConcern.Majority)
            .CountDocumentsAsync(FilterDefinition<RevokedToken>.Empty, cancellationToken: ct));
    });
}
