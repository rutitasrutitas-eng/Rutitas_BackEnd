using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Api.Controllers;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class Functional01PublicationsHttpTests
{
    private const string PubPath = "/api/v1/published-routes";
    private const string Path = "/api/v1/idempotency/keys";
    private const string Issuer = "rutitas-functional-lab";
    private const string Audience = "rutitas-functional-tests";
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Policy(IMongoDatabase db) : IIsolatedIssuePolicy, IPublicationAuthority
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        private readonly Dictionary<string, (long Minute, int Count)> counts = new();
        public bool Active = true;
        public bool KeyActive = true;
        public string ActiveKid => "lab-key";
        public byte[]? ResolveKey(string kid) => KeyActive && kid == ActiveKid ? key : null;
        public bool IsActive(string actor) => Active && (actor is "actor-a" or "actor-b");
        public int AccessStatus(CommandBinding b) => b.Operation switch
        {
            "CREATE_PUBLICATION" => b.Account == "actor-a" ? 200 : 403,
            "UPDATE_PUBLICATION" or "CREATE_TRIP" => db.GetCollection<BsonDocument>("functionalPublications")
                .Find(new BsonDocument { { "_id", b.ResourceId! }, { "ownerId", b.Account } }).Limit(1).FirstOrDefault() is not null ? 200 : 404,
            "UPDATE_TRIP" or "CANCEL_TRIP" => b.ResourceId == "trip-a" && b.Account == "actor-a" ? 200 : 404,
            "CREATE_BOOKING" => b.ResourceId == "trip-a" ? 200 : 404,
            "CANCEL_BOOKING" => b.ResourceId == "booking-a" && b.Account == "actor-a" ? 200 : 404,
            _ => 403
        };
        public Task<bool> IsActiveAsync(string actor, CancellationToken ct) => Task.FromResult(IsActive(actor));
        public Task<bool> CanViewAsync(string actor, PublishedRoute publication, CancellationToken ct) => Task.FromResult(IsActive(actor));
        public Task<bool> CanWriteAsync(string actor, PublishedRoute publication, CancellationToken ct) => Task.FromResult(IsActive(actor) && actor == "actor-a" && publication.OwnerId == actor);
        // Local candidate limit only, finite actor set, no distributed guarantees.
        public bool TryConsume(string actor, DateTimeOffset now)
        {
            lock (counts)
            {
                var minute = now.ToUnixTimeSeconds() / 60;
                var previous = counts.GetValueOrDefault(actor);
                var count = previous.Minute == minute ? previous.Count : 0;
                if (count >= 10) return false;
                counts[actor] = (minute, count + 1); return true;
            }
        }
    }
    private sealed class Feature : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Add(typeof(IsolatedIdempotencyController).GetTypeInfo());
            feature.Controllers.Add(typeof(FunctionalPublicationsController).GetTypeInfo());
        }
    }
    private sealed class Lab(IMongoDatabase db, HttpClient client, Policy policy, Clock clock, SymmetricSecurityKey jwtKey)
    {
        public Policy Authority => policy;
        public Clock Time => clock;
        public IMongoCollection<BsonDocument> Rows => db.GetCollection<BsonDocument>("intentEvidence");
        public HttpClient Client => client;
        public void Authenticate(string actor = "actor-a", bool invalid = false)
        {
            var now = DateTime.UtcNow;
            var key = invalid ? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) : jwtKey;
            var token = new JwtSecurityToken(Issuer, Audience, [new Claim("sub", actor)], now.AddMinutes(-1), now.AddMinutes(5),
                new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        public Task<HttpResponseMessage> Post(string body) => client.PostAsync(Path, new StringContent(body, Encoding.UTF8, "application/json"));
        public Task<long> Count() => Rows.CountDocumentsAsync(new BsonDocument());
        public IMongoCollection<BsonDocument> Publications => db.GetCollection<BsonDocument>("functionalPublications");
        public IMongoCollection<BsonDocument> Results => db.GetCollection<BsonDocument>("functionalPublicationResults");
        public Task<long> PublicationCount() => Publications.CountDocumentsAsync(new BsonDocument());
        public Task<long> ResultCount() => Results.CountDocumentsAsync(new BsonDocument());
        public async Task<string> Issue(string operation, string? resource, string body, Guid? intent = null)
        {
            var request = new Dictionary<string, object> { ["intentId"] = intent ?? Guid.NewGuid(), ["operation"] = operation,
                ["fingerprint"] = CandidateCommandFingerprint.Compute(operation, resource, Encoding.UTF8.GetBytes(body)) };
            if (resource is not null) request["resourceId"] = resource;
            using var response = await Post(JsonSerializer.Serialize(request));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("idempotencyKey").GetString()!;
        }
        public async Task<HttpResponseMessage> Write(string body, string? key, string? resource = null)
        {
            using var req = new HttpRequestMessage(resource is null ? HttpMethod.Post : HttpMethod.Patch,
                PubPath + (resource is null ? "" : "/" + resource));
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            if (key is not null) req.Headers.Add("Idempotency-Key", key);
            return await client.SendAsync(req);
        }
    }
    private static async Task Run(Func<Lab, Task> test)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri != "mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0") throw new InvalidOperationException("Local replica set required.");
        using var mongo = new MongoClient(uri);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (hello.GetValue("setName", "").AsString != "rs0" || !hello.GetValue("isWritablePrimary", false).AsBoolean) throw new InvalidOperationException("Writable rs0 required.");
        var name = "rutitas_c0803_test_" + Guid.NewGuid().ToString("N");
        var names = await (await mongo.ListDatabaseNamesAsync(cancellationToken: ct)).ToListAsync(ct);
        if (names.Contains(name)) throw new InvalidOperationException("Unexpected database collision.");
        var db = mongo.GetDatabase(name);
        try
        {
            var ledger = new IsolatedC08IntentLedger(db); await ledger.InitializeAsync(ct);
            await db.CreateCollectionAsync("functionalPublications", cancellationToken: ct);
            await db.CreateCollectionAsync("functionalPublicationResults", cancellationToken: ct);
            var policy = new Policy(db); var clock = new Clock(); var jwtKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
            var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ApplicationName = typeof(Functional01PublicationsHttpTests).Assembly.GetName().Name, Args = [] });
            b.WebHost.UseTestServer();
            b.Services.AddSingleton<IMongoDatabase>(db); b.Services.AddSingleton<IPublicationAuthority>(policy); b.Services.AddSingleton(ledger); b.Services.AddSingleton<IIsolatedIssuePolicy>(policy); b.Services.AddSingleton<TimeProvider>(clock);
            b.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters { ValidateIssuerSigningKey = true, IssuerSigningKey = jwtKey,
                    ValidateIssuer = true, ValidIssuer = Issuer, ValidateAudience = true, ValidAudience = Audience,
                    ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true, ClockSkew = TimeSpan.Zero,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256] };
                o.Events = new JwtBearerEvents { OnChallenge = async context =>
                {
                    context.HandleResponse(); context.Response.StatusCode = 401;
                    context.Response.Headers["WWW-Authenticate"] = "Bearer";
                    context.Response.ContentType = "application/problem+json";
                    await context.Response.WriteAsync(JsonSerializer.Serialize(new { type = "about:blank", title = "Authentication required", status = 401,
                        traceId = context.HttpContext.TraceIdentifier, code = "UNAUTHENTICATED" }));
                }};
            });
            b.Services.AddAuthorization();
            b.Services.AddControllers().ConfigureApplicationPartManager(parts =>
            {
                parts.ApplicationParts.Clear(); parts.ApplicationParts.Add(new AssemblyPart(typeof(IsolatedIdempotencyController).Assembly));
                foreach (var provider in parts.FeatureProviders.OfType<ControllerFeatureProvider>().ToArray()) parts.FeatureProviders.Remove(provider);
                parts.FeatureProviders.Add(new Feature());
            });
            await using var app = b.Build();
            app.Use(async (context, next) => { context.Response.Headers["Cache-Control"] = "no-store"; await next(context); });
            app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
            await app.StartAsync(ct);
            using var client = app.GetTestClient(); client.Timeout = TimeSpan.FromSeconds(20);
            try { await test(new Lab(db, client, policy, clock, jwtKey)); }
            finally { await app.StopAsync(); }
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await mongo.DropDatabaseAsync(name, cleanup.Token);
        }
    }
    private const string CreateBody = """
        {"catalogRouteId":null,"origin":{"name":"Synthetic A","lat":19,"lng":-99},
        "destination":{"name":"Synthetic B","lat":20,"lng":-99},"recurring":true,"days":["MON"],
        "departureLocalTime":"08:00","timeZoneId":"America/Mexico_City","defaultCapacity":3,
        "defaultPricePerSeat":{"amountMinor":1200,"currency":"MXN"},"defaultOperationalDurationMinutes":60,
        "defaultWaitMinutes":5,"pickupPoints":[{"location":{"name":"Synthetic meeting","lat":19,"lng":-99},"order":0}]}
        """;
    private static string Patch(int capacity, long version = 1) => JsonSerializer.Serialize(new { expectedVersion = version, defaultCapacity = capacity });
    private static async Task<JsonDocument> Read(HttpResponseMessage response, int expected)
    {
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
    private static async Task Problem(HttpResponseMessage response, int status, string code)
    {
        using var doc = await Read(response, status);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, doc.RootElement.GetProperty("code").GetString());
        Assert.Equal(status, doc.RootElement.GetProperty("status").GetInt32());
    }
    private static async Task<(string Id, string Key)> Create(Lab lab)
    {
        var key = await lab.Issue("CREATE_PUBLICATION", null, CreateBody);
        using var response = await lab.Write(CreateBody, key);
        using var doc = await Read(response, 201);
        Assert.Equal("false", response.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal("OWNER", doc.RootElement.GetProperty("projection").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt64());
        Assert.False(doc.RootElement.TryGetProperty("ownerId", out _));
        return (doc.RootElement.GetProperty("publishedRouteId").GetString()!, key);
    }
    [Fact] public Task CreateAndReplayOneAtomicPublication() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab);
        using var response = await lab.Write(CreateBody, created.Key);
        using var doc = await Read(response, 201);
        Assert.Equal("true", response.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(created.Id, doc.RootElement.GetProperty("publishedRouteId").GetString());
        Assert.Equal(1L, await lab.PublicationCount()); Assert.Equal(1L, await lab.ResultCount());
        var row = await lab.Rows.Find(new BsonDocument()).SingleAsync();
        Assert.Equal("TERMINAL", row["state"].AsString);
        Assert.False(row.ToJson().Contains(created.Key, StringComparison.Ordinal));
    });
    [Fact] public Task ListAndDetailUseCurrentActorProjection() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab);
        using var own = await lab.Client.GetAsync(PubPath+"?scope=mine"); using var ownDoc = await Read(own, 200);
        var item = Assert.Single(ownDoc.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("OWNER", item.GetProperty("projection").GetString()); Assert.True(item.TryGetProperty("editableFields", out _));
        lab.Authenticate("actor-b");
        using var visible = await lab.Client.GetAsync(PubPath+"?scope=visible"); using var visibleDoc = await Read(visible, 200);
        var other = Assert.Single(visibleDoc.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("VISIBLE", other.GetProperty("projection").GetString()); Assert.False(other.TryGetProperty("editableFields", out _));
        using var detail = await lab.Client.GetAsync(PubPath+"/"+created.Id); using var detailDoc = await Read(detail, 200);
        Assert.Equal("VISIBLE", detailDoc.RootElement.GetProperty("projection").GetString()); Assert.False(detailDoc.RootElement.TryGetProperty("ownerId", out _));
    });
    [Fact] public Task PatchAndReplayDoNotIncrementTwice() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab); var body = Patch(4);
        var key = await lab.Issue("UPDATE_PUBLICATION", created.Id, body);
        using var first = await lab.Write(body, key, created.Id); using var a = await Read(first, 200);
        Assert.Equal(2L, a.RootElement.GetProperty("version").GetInt64()); Assert.Equal(4, a.RootElement.GetProperty("defaultCapacity").GetInt32());
        using var second = await lab.Write(body, key, created.Id); using var b = await Read(second, 200);
        Assert.Equal("true", second.Headers.GetValues("Idempotency-Replayed").Single()); Assert.Equal(2L, b.RootElement.GetProperty("version").GetInt64());
        Assert.Equal(1L, await lab.PublicationCount()); Assert.Equal(2L, await lab.ResultCount());
        Assert.Equal(2L, (await lab.Publications.Find(new BsonDocument()).SingleAsync())["version"].ToInt64());
    });
    [Fact] public Task ChangedPayloadCannotUseIssuedCredential() => Run(async lab =>
    {
        lab.Authenticate(); var key = await lab.Issue("CREATE_PUBLICATION", null, CreateBody);
        using var response = await lab.Write(CreateBody.Replace("\"defaultCapacity\":3", "\"defaultCapacity\":4"), key);
        await Problem(response, 409, "IDEMPOTENCY_KEY_REUSED"); Assert.Equal(0L, await lab.PublicationCount());
        using var original = await lab.Write(CreateBody, key); using var doc = await Read(original, 201);
    });
    [Fact] public Task MalformedPayloadRejectedBeforeClaim() => Run(async lab =>
    {
        lab.Authenticate(); var key = await lab.Issue("CREATE_PUBLICATION", null, CreateBody);
        using var response = await lab.Write(CreateBody.Replace("\"defaultCapacity\":3", "\"defaultCapacity\":3,\"defaultCapacity\":4"), key);
        await Problem(response, 400, "INVALID_REQUEST"); Assert.Equal(0L, await lab.PublicationCount());
        Assert.Equal("ISSUED", (await lab.Rows.Find(new BsonDocument()).SingleAsync())["state"].AsString);
    });
    [Fact] public Task MissingKeyAndUnauthenticatedCannotWrite() => Run(async lab =>
    {
        using var unauthorized = await lab.Write(CreateBody, null); await Problem(unauthorized, 401, "UNAUTHENTICATED");
        lab.Authenticate(); using var missing = await lab.Write(CreateBody, null); await Problem(missing, 400, "INVALID_IDEMPOTENCY_KEY");
        Assert.Equal(0L, await lab.Count()); Assert.Equal(0L, await lab.PublicationCount());
    });
    [Fact] public Task ConcurrentSameKeyOnlyOneCreate() => Run(async lab =>
    {
        lab.Authenticate(); var key = await lab.Issue("CREATE_PUBLICATION", null, CreateBody);
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => lab.Write(CreateBody, key)));
        try
        {
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.All(responses, r => Assert.True((int)r.StatusCode is 201 or 409));
            Assert.Equal(1L, await lab.PublicationCount()); Assert.Equal(1L, await lab.ResultCount());
            using var replay = await lab.Write(CreateBody, key); using var doc = await Read(replay, 201);
            Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        }
        finally { foreach(var response in responses) response.Dispose(); }
    });
    [Fact] public Task ConcurrentDistinctEditsRespectExpectedVersion() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab); var a = Patch(4); var b = Patch(2);
        var keyA = await lab.Issue("UPDATE_PUBLICATION", created.Id, a); var keyB = await lab.Issue("UPDATE_PUBLICATION", created.Id, b);
        var responses = await Task.WhenAll(lab.Write(a, keyA, created.Id), lab.Write(b, keyB, created.Id));
        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            await Problem(Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict), 409, "VERSION_CONFLICT");
            Assert.Equal(2L, (await lab.Publications.Find(new BsonDocument()).SingleAsync())["version"].ToInt64());
            Assert.Equal(3L, await lab.ResultCount());
        }
        finally { foreach(var response in responses) response.Dispose(); }
    });
    [Fact] public Task ForeignActorCannotIssueOrReplayOwnerMutation() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab); var body = Patch(4);
        var key = await lab.Issue("UPDATE_PUBLICATION", created.Id, body);
        using var updated = await lab.Write(body, key, created.Id); using var doc = await Read(updated, 200);
        lab.Authenticate("actor-b");
        using var foreign = await lab.Write(body, key, created.Id); await Problem(foreign, 404, "NOT_FOUND");
        using var create = await lab.Write(CreateBody, created.Key); await Problem(create, 403, "FORBIDDEN");
        Assert.Equal(2L, await lab.ResultCount());
    });
    [Fact] public Task RevocationBlocksHistoricalReplay() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab); lab.Authority.Active = false;
        using var response = await lab.Write(CreateBody, created.Key); await Problem(response, 401, "UNAUTHENTICATED");
        Assert.Equal(1L, await lab.PublicationCount()); Assert.Equal(1L, await lab.ResultCount());
    });
    [Fact] public Task ExpiredAdmissionCanReplayButCannotStartNewMutation() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab); var unused = await lab.Issue("CREATE_PUBLICATION", null, CreateBody);
        lab.Time.Now = lab.Time.Now.AddDays(2);
        using var replay = await lab.Write(CreateBody, created.Key); using var doc = await Read(replay, 201);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        using var expired = await lab.Write(CreateBody, unused); await Problem(expired, 409, "RESULT_UNKNOWN");
        Assert.Equal(1L, await lab.PublicationCount()); Assert.Equal(1L, await lab.ResultCount());
    });
    [Fact] public Task InvalidBusinessInputPersistsRejectionWithoutMutation() => Run(async lab =>
    {
        lab.Authenticate(); var body = CreateBody.Replace("\"defaultCapacity\":3", "\"defaultCapacity\":9");
        var key = await lab.Issue("CREATE_PUBLICATION", null, body);
        using var rejected = await lab.Write(body, key); await Problem(rejected, 400, "INVALID_REQUEST");
        using var replay = await lab.Write(body, key); await Problem(replay, 400, "INVALID_REQUEST");
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(0L, await lab.PublicationCount()); Assert.Equal(1L, await lab.ResultCount());
    });
    [Fact] public Task MissingTerminalPayloadDoesNotReexecute() => Run(async lab =>
    {
        lab.Authenticate(); var created = await Create(lab);
        await lab.Results.DeleteOneAsync(new BsonDocument());
        using var replay = await lab.Write(CreateBody, created.Key); await Problem(replay, 503, "RESULT_UNKNOWN");
        Assert.Equal(1L, await lab.PublicationCount()); Assert.Equal(0L, await lab.ResultCount());
    });
    [Fact] public void DefaultMvcDiscoveryCannotExposePublications()
    {
        var parts = new ApplicationPartManager(); parts.ApplicationParts.Add(new AssemblyPart(typeof(FunctionalPublicationsController).Assembly)); parts.FeatureProviders.Add(new ControllerFeatureProvider());
        var feature = new ControllerFeature(); parts.PopulateFeature(feature);
        Assert.DoesNotContain(typeof(FunctionalPublicationsController).GetTypeInfo(), feature.Controllers);
    }
}
