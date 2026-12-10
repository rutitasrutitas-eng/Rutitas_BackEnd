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
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class Functional01IssuerHttpTests
{
    private const string Path = "/api/v1/idempotency/keys";
    private const string Issuer = "rutitas-functional-lab";
    private const string Audience = "rutitas-functional-tests";
    private static readonly string Fingerprint = new('a', 64);
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Policy : IIsolatedIssuePolicy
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
            "UPDATE_PUBLICATION" or "CREATE_TRIP" => b.ResourceId == "pub-a" && b.Account == "actor-a" ? 200 : 404,
            "UPDATE_TRIP" or "CANCEL_TRIP" => b.ResourceId == "trip-a" && b.Account == "actor-a" ? 200 : 404,
            "CREATE_BOOKING" => b.ResourceId == "trip-a" ? 200 : 404,
            "CANCEL_BOOKING" => b.ResourceId == "booking-a" && b.Account == "actor-a" ? 200 : 404,
            _ => 403
        };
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
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature) =>
            feature.Controllers.Add(typeof(IsolatedIdempotencyController).GetTypeInfo());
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
            var policy = new Policy(); var clock = new Clock(); var jwtKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
            var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ApplicationName = typeof(Functional01IssuerHttpTests).Assembly.GetName().Name, Args = [] });
            b.WebHost.UseTestServer();
            b.Services.AddSingleton(ledger); b.Services.AddSingleton<IIsolatedIssuePolicy>(policy); b.Services.AddSingleton<TimeProvider>(clock);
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
    private static string Body(Guid id, string fp = "", string resource = "trip-a", string operation = "CREATE_BOOKING") =>
        JsonSerializer.Serialize(new { intentId = id, operation, resourceId = resource, fingerprint = fp == "" ? Fingerprint : fp });
    private static async Task Problem(HttpResponseMessage r, int status, string code)
    {
        Assert.Equal(status, (int)r.StatusCode); Assert.Equal("no-store", r.Headers.CacheControl?.ToString());
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        Assert.Equal(code, d.RootElement.GetProperty("code").GetString());
        Assert.Equal(status, d.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(d.RootElement.GetProperty("traceId").GetString()));
    }
    private static async Task<string> Credential(HttpResponseMessage r, Guid id)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode); Assert.Equal("no-store", r.Headers.CacheControl?.ToString());
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync()); var o = d.RootElement;
        Assert.Equal(new[]{"admissionExpiresAtUtc","idempotencyKey","intentId","issuedAtUtc"}, o.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal(id, o.GetProperty("intentId").GetGuid());
        var issued = o.GetProperty("issuedAtUtc"); var expires = o.GetProperty("admissionExpiresAtUtc");
        Assert.EndsWith("Z", issued.GetString()!); Assert.EndsWith("Z", expires.GetString()!);
        Assert.Equal(TimeSpan.FromHours(24), expires.GetDateTimeOffset() - issued.GetDateTimeOffset());
        var token = o.GetProperty("idempotencyKey").GetString()!; Assert.InRange(token.Length, 32, 2048); return token;
    }
    private static void Same(string a, string b) => Assert.True(CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b)));
    [Fact] public Task IssueAndRepeatPersistOneCredential() => Run(async l =>
    {
        l.Authenticate(); var id=Guid.NewGuid(); using var a=await l.Post(Body(id)); var first=await Credential(a,id);
        using var b=await l.Post(Body(id)); Same(first,await Credential(b,id)); Assert.Equal(1L,await l.Count());
        var row=await l.Rows.Find(new BsonDocument()).SingleAsync(); Assert.False(row.ToJson().Contains(first,StringComparison.Ordinal));
        Assert.Equal(KeyDecision.AdmitCandidate,CandidateKeyRules.Evaluate(first,new("actor-a","testing","CREATE_BOOKING","trip-a",Fingerprint),l.Time.Now,l.Authority.ResolveKey,new(EvidenceState.Missing)));
    });
    [Fact] public Task ConcurrentRequestsNeverIssueSecondCredential() => Run(async l =>
    {
        l.Authenticate(); var id=Guid.NewGuid(); var responses=await Task.WhenAll(Enumerable.Range(0,6).Select(_=>l.Post(Body(id))));
        try
        {
            var tokens = new List<string>();
            foreach (var response in responses)
            {
                if (response.StatusCode == HttpStatusCode.OK) tokens.Add(await Credential(response,id));
                else await Problem(response,503,"RESULT_UNKNOWN");
            }
            Assert.NotEmpty(tokens);
            using var retry = await l.Post(Body(id)); var original = await Credential(retry,id);
            foreach (var token in tokens) Same(original,token);
            Assert.Equal(1L,await l.Count());
        }
        finally { foreach(var r in responses) r.Dispose(); }
    });
    [Fact] public Task ChangedFingerprintConflicts() => Run(async l =>
    { l.Authenticate(); var id=Guid.NewGuid(); using var a=await l.Post(Body(id)); await Credential(a,id); using var b=await l.Post(Body(id,new string('b',64))); await Problem(b,409,"IDEMPOTENCY_KEY_REUSED"); Assert.Equal(1L,await l.Count()); });
    [Fact] public Task ExpiredIntentDoesNotRenew() => Run(async l =>
    { l.Authenticate(); var id=Guid.NewGuid(); using var a=await l.Post(Body(id)); await Credential(a,id); l.Time.Now=l.Time.Now.AddDays(1); using var b=await l.Post(Body(id)); await Problem(b,409,"IDEMPOTENCY_KEY_EXPIRED"); Assert.Equal(1L,await l.Count()); });
    [Fact] public Task RevokedActorCannotRecover() => Run(async l =>
    { l.Authenticate(); var id=Guid.NewGuid(); using var a=await l.Post(Body(id)); await Credential(a,id); l.Authority.Active=false; using var b=await l.Post(Body(id)); await Problem(b,401,"UNAUTHENTICATED"); Assert.Equal(1L,await l.Count()); });
    [Fact] public Task RevokedKeyCannotRecover() => Run(async l =>
    { l.Authenticate(); var id=Guid.NewGuid(); using var a=await l.Post(Body(id)); await Credential(a,id); l.Authority.KeyActive=false; using var b=await l.Post(Body(id)); await Problem(b,503,"RESULT_UNKNOWN"); Assert.Equal(1L,await l.Count()); });
    [Fact] public Task ForeignResourceAndMissingResourceAreIndistinguishable() => Run(async l =>
    { l.Authenticate("actor-b"); foreach(var id in new[]{"pub-a","missing"}) { using var r=await l.Post(Body(Guid.NewGuid(),resource:id,operation:"UPDATE_PUBLICATION")); await Problem(r,404,"NOT_FOUND"); } Assert.Equal(0L,await l.Count()); });
    [Fact] public Task DifferentAccountsHaveDifferentCredentials() => Run(async l =>
    { var id=Guid.NewGuid(); l.Authenticate(); using var a=await l.Post(Body(id)); var first=await Credential(a,id); l.Authenticate("actor-b"); using var b=await l.Post(Body(id)); var second=await Credential(b,id); Assert.False(CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(first),Encoding.ASCII.GetBytes(second))); Assert.Equal(2L,await l.Count()); });
    [Theory] [InlineData(false)] [InlineData(true)] public Task MissingOrInvalidJwtRejected(bool invalid) => Run(async l =>
    { if(invalid) l.Authenticate(invalid:true); using var r=await l.Post(Body(Guid.NewGuid())); await Problem(r,401,"UNAUTHENTICATED"); Assert.Equal(0L,await l.Count()); });
    [Fact] public Task RateLimitDoesNotIssueEleventhIntent() => Run(async l =>
    { l.Authenticate(); for(int i=0;i<10;i++){var id=Guid.NewGuid(); using var a=await l.Post(Body(id)); await Credential(a,id);} using var r=await l.Post(Body(Guid.NewGuid())); await Problem(r,429,"RATE_LIMITED"); Assert.Equal(10L,await l.Count()); });
    [Theory] [InlineData("{}")] [InlineData("[]")] [InlineData("{\"intentId\":null}")] [InlineData("{\"operation\":\"CREATE_BOOKING\",\"operation\":\"CREATE_BOOKING\"}")] [InlineData("{\"actorId\":\"actor-b\"}")] [InlineData("{")]
    public Task InvalidJsonRejected(string body) => Run(async l =>
    { l.Authenticate(); using var r=await l.Post(body); await Problem(r,400,"INVALID_REQUEST"); Assert.Equal(0L,await l.Count()); });
    [Fact] public Task OversizedBodyRejected() => Run(async l =>
    { l.Authenticate(); using var r=await l.Post(new string('x',4097)); await Problem(r,400,"LIMIT_EXCEEDED"); Assert.Equal(0L,await l.Count()); });
    [Fact] public Task PublicationRequiresOmittedResourceAndServerAuthority() => Run(async l =>
    { var id=Guid.NewGuid(); var body=JsonSerializer.Serialize(new{intentId=id,operation="CREATE_PUBLICATION",fingerprint=Fingerprint}); l.Authenticate("actor-b"); using var denied=await l.Post(body); await Problem(denied,403,"FORBIDDEN"); l.Authenticate(); using var invalid=await l.Post(Body(id,operation:"CREATE_PUBLICATION")); await Problem(invalid,400,"INVALID_REQUEST"); using var ok=await l.Post(body); await Credential(ok,id); Assert.Equal(1L,await l.Count()); });
    [Fact] public void DefaultMvcDiscoveryCannotExposeIssuer()
    {
        var parts = new ApplicationPartManager(); parts.ApplicationParts.Add(new AssemblyPart(typeof(IsolatedIdempotencyController).Assembly)); parts.FeatureProviders.Add(new ControllerFeatureProvider());
        var feature=new ControllerFeature(); parts.PopulateFeature(feature); Assert.DoesNotContain(typeof(IsolatedIdempotencyController).GetTypeInfo(),feature.Controllers);
    }
}
