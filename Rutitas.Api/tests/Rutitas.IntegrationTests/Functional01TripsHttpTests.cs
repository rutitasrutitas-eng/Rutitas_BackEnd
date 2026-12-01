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

public sealed class Functional01TripsHttpTests
{
    private const string PubPath = "/api/v1/published-routes";
    private const string Path = "/api/v1/idempotency/keys";
    private const string Issuer = "rutitas-functional-lab";
    private const string Audience = "rutitas-functional-tests";
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026,12,1,0,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Policy(IMongoDatabase db) : IIsolatedIssuePolicy, IPublicationAuthority, IIsolatedTripAuthority
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        private readonly Dictionary<string, (long Minute, int Count)> counts = new();
        public bool Active = true;
        public bool KeyActive = true;
        public string ActiveKid => "lab-key";
        public byte[]? ResolveKey(string kid) => KeyActive && kid == ActiveKid ? key : null;
        public bool IsActive(string actor) => Active && (actor is "actor-a" or "actor-b" or "actor-c");
        public int AccessStatus(CommandBinding b) => b.Operation switch
        {
            "CREATE_PUBLICATION" => IsActive(b.Account) ? 200 : 403,
            "UPDATE_PUBLICATION" or "CREATE_TRIP" => db.GetCollection<BsonDocument>("functionalPublications")
                .Find(new BsonDocument { { "_id", b.ResourceId! }, { "ownerId", b.Account } }).Limit(1).FirstOrDefault() is not null ? 200 : 404,
            "UPDATE_TRIP" or "CANCEL_TRIP" => db.GetCollection<BsonDocument>("functionalTrips").Find(new BsonDocument{{"_id",b.ResourceId!},{"owner",b.Account}}).Limit(1).FirstOrDefault() is not null?200:404,
            "CREATE_BOOKING" => BookingScope(b.Account,b.ResourceId!) ? 200:404,
            "CANCEL_BOOKING" => db.GetCollection<BsonDocument>("functionalBookings").Find(new BsonDocument{{"_id",b.ResourceId!},{"passenger",b.Account}}).Limit(1).FirstOrDefault() is not null?200:404,
            _ => 403
        };
        private bool BookingScope(string actor,string id)
        {
            var row=db.GetCollection<BsonDocument>("functionalTrips").Find(new BsonDocument("_id",id)).Limit(1).FirstOrDefault();
            if(row is null)return false;using var doc=JsonDocument.Parse(row["payload"].AsString);
            return row["owner"].AsString==actor||doc.RootElement.GetProperty("status").GetString() is not ("PREPARED" or "DISCARDED");
        }
        public Task<bool> IsActiveAsync(string actor, CancellationToken ct) => Task.FromResult(IsActive(actor));
        public Task<bool> CanViewAsync(string actor, PublishedRoute publication, CancellationToken ct) => Task.FromResult(IsActive(actor));
        public Task<bool> CanWriteAsync(string actor, PublishedRoute publication, CancellationToken ct) => Task.FromResult(IsActive(actor) && publication.OwnerId == actor);
        public IsolatedTripVehicle? Vehicle(string actor,string vehicleId)=>IsActive(actor) && vehicleId is ("v1" or "v2") ? new("public-"+vehicleId,"Synthetic make","Synthetic model","Blue",4):null;
        public (string Id,string Name) Driver(string actor)=>("public-"+actor,"Synthetic driver");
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
            feature.Controllers.Add(typeof(FunctionalTripsController).GetTypeInfo());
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
        public IMongoCollection<BsonDocument> Trips => db.GetCollection<BsonDocument>("functionalTrips");
        public IMongoCollection<BsonDocument> TripResults => db.GetCollection<BsonDocument>("functionalTripResults");
        public Task<HttpResponseMessage> TripWrite(string pub,string body,string key,AuthenticationHeaderValue? auth=null) => SendTrip(pub,body,key,auth ?? client.DefaultRequestHeaders.Authorization!);
        private async Task<HttpResponseMessage> SendTrip(string pub,string body,string key,AuthenticationHeaderValue auth)
        {
            using var req=new HttpRequestMessage(HttpMethod.Post,PubPath+"/"+pub+"/trips");req.Headers.Authorization=auth;req.Headers.Add("Idempotency-Key",key);req.Content=new StringContent(body,Encoding.UTF8,"application/json");return await client.SendAsync(req);
        }
        public async Task<HttpResponseMessage> Change(string trip,string body,string key,bool cancel=false)
        { using var req=new HttpRequestMessage(cancel?HttpMethod.Post:HttpMethod.Patch,"/api/v1/trips/"+trip+(cancel?"/cancel":""));req.Headers.Add("Idempotency-Key",key);req.Content=new StringContent(body,Encoding.UTF8,"application/json");return await client.SendAsync(req); }
        public IMongoCollection<BsonDocument> Bookings => db.GetCollection<BsonDocument>("functionalBookings");
        public IMongoCollection<BsonDocument> Events => db.GetCollection<BsonDocument>("functionalBookingEvents");
        public async Task<HttpResponseMessage> BookingWrite(string id,string? body,string key,bool cancel=false,AuthenticationHeaderValue? auth=null)
        {
            using var req=new HttpRequestMessage(HttpMethod.Post,cancel?"/api/v1/bookings/"+id+"/cancel":"/api/v1/trips/"+id+"/bookings");
            req.Headers.Authorization=auth??client.DefaultRequestHeaders.Authorization;req.Headers.Add("Idempotency-Key",key);
            if(body is not null)req.Content=new StringContent(body,Encoding.UTF8,"application/json");return await client.SendAsync(req);
        }
        public Task<long> PublicationCount() => Publications.CountDocumentsAsync(new BsonDocument());
        public Task<long> ResultCount() => Results.CountDocumentsAsync(new BsonDocument());
        public async Task<string> Issue(string operation, string? resource, string? body, Guid? intent = null)
        {
            var request = new Dictionary<string, object> { ["intentId"] = intent ?? Guid.NewGuid(), ["operation"] = operation,
                ["fingerprint"] = CandidateCommandFingerprint.Compute(operation, resource, body is null?null:Encoding.UTF8.GetBytes(body)) };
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
            await db.CreateCollectionAsync("functionalTrips", cancellationToken:ct);
            await db.CreateCollectionAsync("functionalTripResults", cancellationToken:ct);
            await db.CreateCollectionAsync("functionalTripGuards", cancellationToken:ct);
            await db.CreateCollectionAsync("functionalBookings", cancellationToken:ct);
            await db.CreateCollectionAsync("functionalBookingEvents", cancellationToken:ct);
            await db.GetCollection<BsonDocument>("functionalBookings").Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("trip").Ascending("passenger"),new CreateIndexOptions<BsonDocument>{Unique=true,PartialFilterExpression=new BsonDocument("status","CONFIRMED"),Name="unique_active_passenger_trip"}),cancellationToken:ct);
            await db.GetCollection<BsonDocument>("functionalTripGuards").InsertManyAsync(new[]{"driver:actor-a","driver:actor-b","vehicle:v1","vehicle:v2"}.Select(id=>new BsonDocument{{"_id",id},{"revision",0L}}),cancellationToken:ct);
            await db.GetCollection<BsonDocument>("functionalTrips").Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("publication").Ascending("departure"),new CreateIndexOptions{Unique=true}),cancellationToken:ct);
            var policy = new Policy(db); var clock = new Clock(); var jwtKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
            var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ApplicationName = typeof(Functional01TripsHttpTests).Assembly.GetName().Name, Args = [] });
            b.WebHost.UseTestServer();
            b.Services.AddSingleton<IMongoDatabase>(db); b.Services.AddSingleton<IPublicationAuthority>(policy); b.Services.AddSingleton<IIsolatedTripAuthority>(policy); b.Services.AddSingleton(ledger); b.Services.AddSingleton<IIsolatedIssuePolicy>(policy); b.Services.AddSingleton<TimeProvider>(clock);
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
        "destination":{"name":"Synthetic B","lat":20,"lng":-99},"recurring":false,"days":[],
        "departureLocalTime":"08:00","timeZoneId":"America/Mexico_City","defaultCapacity":3,
        "defaultPricePerSeat":{"amountMinor":1200,"currency":"MXN"},"defaultOperationalDurationMinutes":60,
        "defaultWaitMinutes":5,"pickupPoints":[{"location":{"name":"Synthetic meeting","lat":19,"lng":-99},"order":0}]}
        """;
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
    private static string Body(string pickup,string time="08:00",string vehicle="v1",int capacity=3,string mode="SCHEDULED")
    {
        var fields=new Dictionary<string,object> { ["serviceDate"]="2026-12-02",["departureLocalTime"]=time,["capacity"]=capacity,["operationalDurationMinutes"]=60,["waitMinutes"]=5,["pricePerSeat"]=new {amountMinor=1200,currency="MXN"},["vehicleId"]=vehicle,["pickupPointIds"]=new[]{pickup},["mode"]=mode };
        if(mode=="PREPARED") fields["replacesTripInstanceId"]="original";
        return JsonSerializer.Serialize(fields);
    }
    private static async Task<(string Id,string Pickup)> Pub(Lab lab,string actor="actor-a")
    {
        lab.Authenticate(actor);var key=await lab.Issue("CREATE_PUBLICATION",null,CreateBody);
        using var response=await lab.Write(CreateBody,key);using var doc=await Read(response,201);
        return (doc.RootElement.GetProperty("publishedRouteId").GetString()!,doc.RootElement.GetProperty("pickupPoints")[0].GetProperty("pickupPointId").GetString()!);
    }
    private static async Task<(string Id,string Key)> Trip(Lab lab,string pub,string body)
    {
        var key=await lab.Issue("CREATE_TRIP",pub,body);
        using var response=await lab.TripWrite(pub,body,key);using var doc=await Read(response,201);
        Assert.Equal("false",response.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal("SCHEDULED",doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(1,doc.RootElement.GetProperty("conditionsVersion").GetInt64());
        Assert.Equal("OWNER",doc.RootElement.GetProperty("projection").GetString());
        Assert.Equal("2026-12-02T14:00:00Z",doc.RootElement.GetProperty("departureAtUtc").GetString());
        return (doc.RootElement.GetProperty("tripInstanceId").GetString()!,key);
    }
    [Fact] public Task CreateReplayAndReadProjection()=>Run(async lab=>
    {
        var pub=await Pub(lab);var body=Body(pub.Pickup);var trip=await Trip(lab,pub.Id,body);
        using var replay=await lab.TripWrite(pub.Id,body,trip.Key);using var r=await Read(replay,201);
        Assert.Equal("true",replay.Headers.GetValues("Idempotency-Replayed").Single());Assert.Equal(trip.Id,r.RootElement.GetProperty("tripInstanceId").GetString());
        Assert.Equal(1L,await lab.Trips.CountDocumentsAsync(new BsonDocument()));Assert.Equal(1L,await lab.TripResults.CountDocumentsAsync(new BsonDocument()));
        lab.Authenticate("actor-b");using var detail=await lab.Client.GetAsync("/api/v1/trips/"+trip.Id);using var d=await Read(detail,200);
        Assert.Equal("VISIBLE",d.RootElement.GetProperty("projection").GetString());Assert.False(d.RootElement.TryGetProperty("owner",out _));Assert.False(d.RootElement.GetProperty("vehicle").TryGetProperty("plate",out _));Assert.True(d.RootElement.GetProperty("bookingEnabled").GetBoolean());
        using var list=await lab.Client.GetAsync(PubPath+"/"+pub.Id+"/trips?from=2026-12-02&to=2026-12-02");using var l=await Read(list,200);Assert.Equal(1,l.RootElement.GetProperty("total").GetInt32());
    });
    [Fact] public Task DuplicateOccurrenceWithNewKeyRejected()=>Run(async lab=>
    {
        var pub=await Pub(lab);var body=Body(pub.Pickup);await Trip(lab,pub.Id,body);var second=await lab.Issue("CREATE_TRIP",pub.Id,body);
        using var response=await lab.TripWrite(pub.Id,body,second);await Problem(response,409,"DUPLICATE_TRIP_OCCURRENCE");Assert.Equal(1L,await lab.Trips.CountDocumentsAsync(new BsonDocument()));
    });
    [Theory] [InlineData(false,"DRIVER_SCHEDULE_CONFLICT")] [InlineData(true,"VEHICLE_SCHEDULE_CONFLICT")]
    public Task ConcurrentResourceOverlap(bool sharedVehicle,string code)=>Run(async lab=>
    {
        var a=await Pub(lab);var b=await Pub(lab,sharedVehicle?"actor-b":"actor-a");
        var bodyA=Body(a.Pickup);var bodyB=Body(b.Pickup,"08:05",sharedVehicle?"v1":"v2");
        lab.Authenticate("actor-a");var keyA=await lab.Issue("CREATE_TRIP",a.Id,bodyA);
        lab.Authenticate(sharedVehicle?"actor-b":"actor-a");var keyB=await lab.Issue("CREATE_TRIP",b.Id,bodyB);
        var authB=lab.Client.DefaultRequestHeaders.Authorization!;lab.Authenticate("actor-a");var authA=lab.Client.DefaultRequestHeaders.Authorization!;
        var pendingB=lab.TripWrite(b.Id,bodyB,keyB,authB);var pendingA=lab.TripWrite(a.Id,bodyA,keyA,authA);
        var results=await Task.WhenAll(pendingA,pendingB);
        try { Assert.Single(results,x=>(int)x.StatusCode==201);var reject=Assert.Single(results,x=>(int)x.StatusCode==409);await Problem(reject,409,code);Assert.Equal(1L,await lab.Trips.CountDocumentsAsync(new BsonDocument())); }
        finally { foreach(var response in results) response.Dispose(); }
    });
    [Fact] public Task MarginEqualityIsAllowed()=>Run(async lab=>
    {
        var pub=await Pub(lab);await Trip(lab,pub.Id,Body(pub.Pickup));var body=Body(pub.Pickup,"09:15");var key=await lab.Issue("CREATE_TRIP",pub.Id,body);using var response=await lab.TripWrite(pub.Id,body,key);using var doc=await Read(response,201);Assert.Equal(2L,await lab.Trips.CountDocumentsAsync(new BsonDocument()));
    });
    [Fact] public Task BodyBindingPreventsChangedCapacity()=>Run(async lab=>
    {
        var pub=await Pub(lab);var body=Body(pub.Pickup);var key=await lab.Issue("CREATE_TRIP",pub.Id,body);using var response=await lab.TripWrite(pub.Id,Body(pub.Pickup,capacity:2),key);await Problem(response,409,"IDEMPOTENCY_KEY_REUSED");Assert.Equal(0L,await lab.Trips.CountDocumentsAsync(new BsonDocument()));
    });
    [Fact] public Task UnrecognizedPickupFailsWithoutTrip()=>Run(async lab=>
    {
        var pub=await Pub(lab);var body=Body("unknown");var key=await lab.Issue("CREATE_TRIP",pub.Id,body);using var response=await lab.TripWrite(pub.Id,body,key);await Problem(response,400,"INVALID_REQUEST");Assert.Equal(0L,await lab.Trips.CountDocumentsAsync(new BsonDocument()));
    });
    [Fact] public Task PreparedMissingOriginalWithoutClaim()=>Run(async lab=>
    {
        var pub=await Pub(lab);var body=Body(pub.Pickup,mode:"PREPARED");var key=await lab.Issue("CREATE_TRIP",pub.Id,body);using var response=await lab.TripWrite(pub.Id,body,key);await Problem(response,404,"NOT_FOUND");Assert.Equal(0L,await lab.Trips.CountDocumentsAsync(new BsonDocument()));Assert.Equal(1L,await lab.Rows.CountDocumentsAsync(new BsonDocument("state","ISSUED")));
    });
    private static async Task<string> Prepared(Lab lab,string pub,string pickup,string original,string time="08:15",string vehicle="v2")
    {
        var body=Body(pickup,time,vehicle,mode:"PREPARED").Replace("\"original\"",JsonSerializer.Serialize(original));
        var key=await lab.Issue("CREATE_TRIP",pub,body);using var response=await lab.TripWrite(pub,body,key);using var doc=await Read(response,201);
        Assert.Equal("PREPARED",doc.RootElement.GetProperty("status").GetString());Assert.False(doc.RootElement.GetProperty("bookingEnabled").GetBoolean());Assert.Equal(original,doc.RootElement.GetProperty("replacesTripInstanceId").GetString());return doc.RootElement.GetProperty("tripInstanceId").GetString()!;
    }
    private static async Task<HttpResponseMessage> Change(Lab lab,string trip,object input,bool cancel=false)
    {
        lab.Time.Now=lab.Time.Now.AddMinutes(1);var body=JsonSerializer.Serialize(input);var key=await lab.Issue(cancel?"CANCEL_TRIP":"UPDATE_TRIP",trip,body);return await lab.Change(trip,body,key,cancel);
    }
    [Fact] public Task EditVersionAndHistoricalReplay()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var body="{\"command\":\"EDIT\",\"expectedVersion\":1,\"capacity\":2}";var key=await lab.Issue("UPDATE_TRIP",tr.Id,body);
        using var first=await lab.Change(tr.Id,body,key);using var doc=await Read(first,200);Assert.Equal(2,doc.RootElement.GetProperty("version").GetInt64());Assert.Equal(2,doc.RootElement.GetProperty("conditionsVersion").GetInt64());
        using var replay=await lab.Change(tr.Id,body,key);using var r=await Read(replay,200);Assert.Equal("true",replay.Headers.GetValues("Idempotency-Replayed").Single());Assert.Equal(2,r.RootElement.GetProperty("version").GetInt64());
        using var stale=await Change(lab,tr.Id,new{command="EDIT",expectedVersion=1,capacity=1});await Problem(stale,409,"VERSION_CONFLICT");
    });
    [Fact] public Task CancelUnoccupiedAndRejectReactivation()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var body="{\"expectedVersion\":1,\"reasonCode\":\"OTHER\"}";var key=await lab.Issue("CANCEL_TRIP",tr.Id,body);
        using var first=await lab.Change(tr.Id,body,key,true);using var doc=await Read(first,200);Assert.Equal("CANCELLED",doc.RootElement.GetProperty("status").GetString());Assert.Equal(0,doc.RootElement.GetProperty("cancelledBookings").GetInt32());
        using var replay=await lab.Change(tr.Id,body,key,true);using var r=await Read(replay,200);Assert.Equal("true",replay.Headers.GetValues("Idempotency-Replayed").Single());
        using var retry=await Change(lab,tr.Id,new{command="ACTIVATE",expectedVersion=2});await Problem(retry,409,"REPLACEMENT_NOT_ACTIVATABLE");
    });
    [Fact] public Task PreparedThenCancelThenActivate()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var next=await Prepared(lab,p.Id,p.Pickup,tr.Id);
        lab.Authenticate("actor-b");using var hidden=await lab.Client.GetAsync("/api/v1/trips/"+next);await Problem(hidden,404,"NOT_FOUND");lab.Authenticate();
        using var early=await Change(lab,next,new{command="ACTIVATE",expectedVersion=1});await Problem(early,409,"REPLACEMENT_NOT_ACTIVATABLE");
        using var cancel=await Change(lab,tr.Id,new{expectedVersion=1,reasonCode="RESCHEDULE",replacementTripInstanceId=next},true);using var d=await Read(cancel,200);
        using var activate=await Change(lab,next,new{command="ACTIVATE",expectedVersion=1});using var a=await Read(activate,200);Assert.Equal("SCHEDULED",a.RootElement.GetProperty("status").GetString());Assert.True(a.RootElement.GetProperty("bookingEnabled").GetBoolean());
        using var original=await lab.Client.GetAsync("/api/v1/trips/"+tr.Id);using var o=await Read(original,200);Assert.Equal("CANCELLED",o.RootElement.GetProperty("status").GetString());Assert.False(o.RootElement.GetProperty("bookingEnabled").GetBoolean());
    });
    [Fact] public Task DiscardPreparedKeepsOriginalScheduled()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var next=await Prepared(lab,p.Id,p.Pickup,tr.Id);
        using var discard=await Change(lab,next,new{command="DISCARD",expectedVersion=1});using var d=await Read(discard,200);Assert.Equal("DISCARDED",d.RootElement.GetProperty("status").GetString());
        using var original=await lab.Client.GetAsync("/api/v1/trips/"+tr.Id);using var o=await Read(original,200);Assert.Equal("SCHEDULED",o.RootElement.GetProperty("status").GetString());
    });
    [Fact] public Task PreparedDoesNotExemptUnrelatedOverlap()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var other=await Pub(lab,"actor-b");var bodyOther=Body(other.Pickup,"08:15","v2");var k=await lab.Issue("CREATE_TRIP",other.Id,bodyOther);using var created=await lab.TripWrite(other.Id,bodyOther,k);using var d=await Read(created,201);
        lab.Authenticate();lab.Time.Now=lab.Time.Now.AddMinutes(1);var body=Body(p.Pickup,"08:15","v2",mode:"PREPARED").Replace("\"original\"",JsonSerializer.Serialize(tr.Id));var key=await lab.Issue("CREATE_TRIP",p.Id,body);using var result=await lab.TripWrite(p.Id,body,key);await Problem(result,409,"VEHICLE_SCHEDULE_CONFLICT");
    });
    [Fact] public Task InconsistentOccupiedSeatsBlockCancelAndEdit()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var row=await lab.Trips.Find(new BsonDocument("_id",tr.Id)).SingleAsync();var payload=System.Text.Json.Nodes.JsonNode.Parse(row["payload"].AsString)!.AsObject();payload["occupied"]=1;await lab.Trips.UpdateOneAsync(new BsonDocument("_id",tr.Id),new BsonDocument("$set",new BsonDocument("payload",payload.ToJsonString())));
        using var reject=await Change(lab,tr.Id,new{expectedVersion=1,reasonCode="OTHER"},true);await Problem(reject,409,"HISTORICAL_CAPACITY_UNRESOLVED");
        using var edit=await Change(lab,tr.Id,new{command="EDIT",expectedVersion=1,capacity=2});await Problem(edit,409,"TRIP_HAS_ACTIVE_BOOKINGS");
    });

    private static string BookingBody(string pickup,int seats=1,long conditions=1)=>JsonSerializer.Serialize(new{seats,pickupPointId=pickup,acceptedConditionsVersion=conditions});
    private static async Task<string> Book(Lab lab,string trip,string pickup,string actor="actor-b",int seats=1)
    {
        lab.Authenticate(actor);lab.Time.Now=lab.Time.Now.AddMinutes(1);var body=BookingBody(pickup,seats);var key=await lab.Issue("CREATE_BOOKING",trip,body);
        using var response=await lab.BookingWrite(trip,body,key);using var doc=await Read(response,201);return doc.RootElement.GetProperty("bookingId").GetString()!;
    }
    private static async Task VerifyBalance(Lab lab,string trip,int occupied,long version)
    {
        var row=await lab.Trips.Find(new BsonDocument("_id",trip)).SingleAsync();using var d=JsonDocument.Parse(row["payload"].AsString);Assert.Equal(occupied,d.RootElement.GetProperty("occupied").GetInt32());Assert.Equal(version,d.RootElement.GetProperty("version").GetInt64());Assert.Equal(1,d.RootElement.GetProperty("conditionsVersion").GetInt64());
    }
    [Fact] public Task BookingCreateReplayAndScopedRead()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));lab.Authenticate("actor-b");var body=BookingBody(p.Pickup,2);var key=await lab.Issue("CREATE_BOOKING",tr.Id,body);
        using var first=await lab.BookingWrite(tr.Id,body,key);using var d=await Read(first,201);var id=d.RootElement.GetProperty("bookingId").GetString();var accepted=d.RootElement.GetProperty("acceptedConditions");Assert.Equal(2400,accepted.GetProperty("total").GetProperty("amountMinor").GetInt32());Assert.Equal(JsonValueKind.Null,d.RootElement.GetProperty("cancelledAtUtc").ValueKind);
        using var replay=await lab.BookingWrite(tr.Id,body,key);using var r=await Read(replay,201);Assert.Equal("true",replay.Headers.GetValues("Idempotency-Replayed").Single());Assert.Equal(id,r.RootElement.GetProperty("bookingId").GetString());await VerifyBalance(lab,tr.Id,2,2);
        using var mine=await lab.Client.GetAsync("/api/v1/bookings/me");using var m=await Read(mine,200);Assert.Equal(1,m.RootElement.GetProperty("total").GetInt32());
        using var denied=await lab.Client.GetAsync("/api/v1/trips/"+tr.Id+"/bookings");await Problem(denied,404,"NOT_FOUND");lab.Authenticate("actor-a");using var driver=await lab.Client.GetAsync("/api/v1/trips/"+tr.Id+"/bookings");using var list=await Read(driver,200);Assert.Equal("actor-b",list.RootElement.GetProperty("items")[0].GetProperty("passengerId").GetString());
        using var own=await lab.Client.GetAsync("/api/v1/bookings/me");using var o=await Read(own,200);Assert.Equal(0,o.RootElement.GetProperty("total").GetInt32());
    });
    [Fact] public Task DuplicateActiveBookingRejectedAndCancelledCanRebook()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var booking=await Book(lab,tr.Id,p.Pickup);var body=BookingBody(p.Pickup);var key=await lab.Issue("CREATE_BOOKING",tr.Id,body);
        using var duplicate=await lab.BookingWrite(tr.Id,body,key);await Problem(duplicate,409,"DUPLICATE_ACTIVE_BOOKING");
        var cancelKey=await lab.Issue("CANCEL_BOOKING",booking,null);using var cancel=await lab.BookingWrite(booking,null,cancelKey,true);Assert.Equal(HttpStatusCode.NoContent,cancel.StatusCode);Assert.Empty(await cancel.Content.ReadAsByteArrayAsync());await VerifyBalance(lab,tr.Id,0,3);
        using var repeat=await lab.BookingWrite(booking,null,cancelKey,true);Assert.Equal(HttpStatusCode.NoContent,repeat.StatusCode);Assert.Equal("true",repeat.Headers.GetValues("Idempotency-Replayed").Single());
        var another=await Book(lab,tr.Id,p.Pickup);Assert.NotEqual(booking,another);await VerifyBalance(lab,tr.Id,1,4);Assert.Equal(2L,await lab.Bookings.CountDocumentsAsync(new BsonDocument()));Assert.Equal(1L,await lab.Events.CountDocumentsAsync(new BsonDocument()));
    });
    [Fact] public Task ConcurrentPassengersCannotOversell()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var body=BookingBody(p.Pickup,2);
        lab.Authenticate("actor-b");var a=await lab.Issue("CREATE_BOOKING",tr.Id,body);var authA=lab.Client.DefaultRequestHeaders.Authorization!;
        lab.Authenticate("actor-c");var b=await lab.Issue("CREATE_BOOKING",tr.Id,body);var authB=lab.Client.DefaultRequestHeaders.Authorization!;
        var results=await Task.WhenAll(lab.BookingWrite(tr.Id,body,a,auth:authA),lab.BookingWrite(tr.Id,body,b,auth:authB));
        try{Assert.Single(results,x=>(int)x.StatusCode==201);await Problem(Assert.Single(results,x=>(int)x.StatusCode==409),409,"INSUFFICIENT_SEATS");await VerifyBalance(lab,tr.Id,2,2);Assert.Equal(1L,await lab.Bookings.CountDocumentsAsync(new BsonDocument()));}finally{foreach(var r in results)r.Dispose();}
    });
    [Fact] public Task StaleConditionsAndCutoffRejectWithoutDebit()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));lab.Authenticate("actor-b");var body=BookingBody(p.Pickup,conditions:2);var key=await lab.Issue("CREATE_BOOKING",tr.Id,body);using var stale=await lab.BookingWrite(tr.Id,body,key);await Problem(stale,409,"CONDITIONS_CHANGED");
        lab.Time.Now=new DateTimeOffset(2026,12,2,13,50,0,TimeSpan.Zero);body=BookingBody(p.Pickup);key=await lab.Issue("CREATE_BOOKING",tr.Id,body);using var cutoff=await lab.BookingWrite(tr.Id,body,key);await Problem(cutoff,409,"BOOKING_CLOSED");await VerifyBalance(lab,tr.Id,0,1);
    });
    [Fact] public Task FullCancellationRestoresCapacityAndHidesPassengerFields()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));await Book(lab,tr.Id,p.Pickup,"actor-b",2);await Book(lab,tr.Id,p.Pickup,"actor-c");lab.Authenticate();
        var body="{\"expectedVersion\":3,\"reasonCode\":\"OTHER\"}";var key=await lab.Issue("CANCEL_TRIP",tr.Id,body);using var first=await lab.Change(tr.Id,body,key,true);using var d=await Read(first,200);Assert.Equal(2,d.RootElement.GetProperty("cancelledBookings").GetInt32());Assert.Equal(2,d.RootElement.GetProperty("eventsRecorded").GetInt32());await VerifyBalance(lab,tr.Id,0,4);
        using var repeat=await lab.Change(tr.Id,body,key,true);using var r=await Read(repeat,200);Assert.Equal("true",repeat.Headers.GetValues("Idempotency-Replayed").Single());Assert.Equal(2L,await lab.Events.CountDocumentsAsync(new BsonDocument()));
        using var driver=await lab.Client.GetAsync("/api/v1/trips/"+tr.Id+"/bookings");using var list=await Read(driver,200);foreach(var item in list.RootElement.GetProperty("items").EnumerateArray()){Assert.Equal("CANCELLED",item.GetProperty("status").GetString());Assert.False(item.TryGetProperty("passengerId",out _));Assert.False(item.TryGetProperty("pickupPointId",out _));}
        lab.Authenticate("actor-b");using var mine=await lab.Client.GetAsync("/api/v1/bookings/me");using var m=await Read(mine,200);Assert.Equal(2400,m.RootElement.GetProperty("items")[0].GetProperty("acceptedConditions").GetProperty("total").GetProperty("amountMinor").GetInt32());
    });
    [Fact] public Task FullCancellationRollbackOnEventFailure()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));var booking=await Book(lab,tr.Id,p.Pickup);await lab.Events.InsertOneAsync(new BsonDocument("_id",booking+":cancelled"));lab.Authenticate();var body="{\"expectedVersion\":2,\"reasonCode\":\"OTHER\"}";var key=await lab.Issue("CANCEL_TRIP",tr.Id,body);
        using var first=await lab.Change(tr.Id,body,key,true);await Problem(first,503,"RESULT_UNKNOWN");await VerifyBalance(lab,tr.Id,1,2);Assert.Equal(1L,await lab.Bookings.CountDocumentsAsync(new BsonDocument("status","CONFIRMED")));Assert.Equal(1L,await lab.Events.CountDocumentsAsync(new BsonDocument()));using var retry=await lab.Change(tr.Id,body,key,true);await Problem(retry,409,"OPERATION_IN_PROGRESS");
    });
    [Fact] public Task ReprogramWithPassengerRequiresNewVoluntaryBooking()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));await Book(lab,tr.Id,p.Pickup);lab.Authenticate();var next=await Prepared(lab,p.Id,p.Pickup,tr.Id);
        using var cancel=await Change(lab,tr.Id,new{expectedVersion=2,reasonCode="RESCHEDULE",replacementTripInstanceId=next},true);using var d=await Read(cancel,200);Assert.Equal(1,d.RootElement.GetProperty("cancelledBookings").GetInt32());using var activate=await Change(lab,next,new{command="ACTIVATE",expectedVersion=1});using var a=await Read(activate,200);Assert.Equal(0,a.RootElement.GetProperty("occupiedSeats").GetInt32());Assert.Equal(0L,await lab.Bookings.CountDocumentsAsync(new BsonDocument("trip",next)));Assert.Equal(1L,await lab.Bookings.CountDocumentsAsync(new BsonDocument("status","CANCELLED")));
    });
    [Fact] public Task ConcurrentCancelAndReserveRemainConsistent()=>Run(async lab=>
    {
        var p=await Pub(lab);var tr=await Trip(lab,p.Id,Body(p.Pickup));await Book(lab,tr.Id,p.Pickup);lab.Authenticate("actor-c");var body=BookingBody(p.Pickup);var bookKey=await lab.Issue("CREATE_BOOKING",tr.Id,body);var bookAuth=lab.Client.DefaultRequestHeaders.Authorization!;
        lab.Authenticate();var cancelBody="{\"expectedVersion\":2,\"reasonCode\":\"OTHER\"}";var cancelKey=await lab.Issue("CANCEL_TRIP",tr.Id,cancelBody);var a=lab.BookingWrite(tr.Id,body,bookKey,auth:bookAuth);var b=lab.Change(tr.Id,cancelBody,cancelKey,true);using var booked=await a;using var cancelled=await b;
        if(cancelled.StatusCode==HttpStatusCode.OK){await Problem(booked,409,"TRIP_NOT_BOOKABLE");await VerifyBalance(lab,tr.Id,0,3);Assert.Equal(0L,await lab.Bookings.CountDocumentsAsync(new BsonDocument("status","CONFIRMED")));}
        else{await Problem(cancelled,409,"VERSION_CONFLICT");using var d=await Read(booked,201);await VerifyBalance(lab,tr.Id,2,3);Assert.Equal(2L,await lab.Bookings.CountDocumentsAsync(new BsonDocument("status","CONFIRMED")));}
    });

    [Fact] public void NotDiscoveredByProductMvc()
    {
        var manager=new ApplicationPartManager();manager.ApplicationParts.Add(new AssemblyPart(typeof(FunctionalTripsController).Assembly));manager.FeatureProviders.Add(new ControllerFeatureProvider());var feature=new ControllerFeature();manager.PopulateFeature(feature);Assert.DoesNotContain(feature.Controllers,t=>t.AsType()==typeof(FunctionalTripsController));
    }
}
