using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.ML03.Preparation;
using Rutitas.RouteRecommender.Algorithms;
using Rutitas.RouteRecommender.Models;
using Rutitas.RouteRecommender.Services;

namespace Rutitas.Api.Recommendations;

// Explicit synthetic-public fixture source, NOT a recurrent authority provider.
// This route never reads recurrent collections or accepts candidates from the client.
public static class LabRecommendations
{
    public const string Collection = "ml04_public_synthetic_trips";
    public static void Add(IServiceCollection services)
    {
        services.AddSingleton<IRouteRecommendationService>(_ => new RouteRecommendationService());
        services.AddSingleton<RecommendationAdapter>();
    }

    public static void Map(WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("Recommendations:EnablePublicFixtureLab")) return;
        if (!app.Environment.IsEnvironment("Testing") ||
            app.Configuration["MongoDb:ConnectionString"] != "mongodb://127.0.0.1:27030/?directConnection=true" ||
            !Regex.IsMatch(app.Configuration["MongoDb:DatabaseName"] ?? "", "^rutitas_ml04_[a-f0-9]{12}$") ||
            app.Configuration.GetValue<bool>("AccountDeletionWorker:Enabled"))
            throw new InvalidOperationException("ML04 fixture laboratory requires isolated local Testing.");
        app.MapPost("/api/v1/recommendations/routes", Handle)
            .RequireAuthorization().RequireRateLimiting("routes").ExcludeFromDescription();
    }

    private static string? Claim(ClaimsPrincipal user, string name)
    {
        var values = user.FindAll(name).Select(c => c.Value).ToArray();
        return values.Length == 1 && !string.IsNullOrWhiteSpace(values[0]) ? values[0] : null;
    }

    private static async Task<bool> Authorized(HttpContext context, IUserRepository users,
        ITokenRevocationRepository revocations, TimeProvider clock, CancellationToken ct)
    {
        var sub = Claim(context.User, "sub"); var jti = Claim(context.User, "jti");
        if (context.User.Identity?.IsAuthenticated != true || sub is null || jti is null ||
            !long.TryParse(Claim(context.User, "sessionVersion"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1 ||
            !long.TryParse(Claim(context.User, "exp"), NumberStyles.None, CultureInfo.InvariantCulture, out var exp) ||
            exp <= clock.GetUtcNow().ToUnixTimeSeconds()) return false;
        var user = await users.GetByIdAsync(sub, ct);
        return user is not null && user.Status == "active" && user.Role == "user" &&
            user.SessionVersion == version && !await revocations.IsRevokedAsync(jti, ct) &&
            exp > clock.GetUtcNow().ToUnixTimeSeconds();
    }

    private static bool Fields(JsonElement value, params string[] names)
    {
        if (value.ValueKind != JsonValueKind.Object) return false;
        var actual = value.EnumerateObject().Select(x => x.Name).ToArray();
        return actual.Length == names.Length && actual.Distinct(StringComparer.Ordinal).Count() == names.Length &&
            names.All(n => actual.Contains(n, StringComparer.Ordinal));
    }

    private static GeoPoint Point(JsonElement value)
    {
        if (!Fields(value, "latitude", "longitude") ||
            value.GetProperty("latitude").ValueKind != JsonValueKind.Number ||
            value.GetProperty("longitude").ValueKind != JsonValueKind.Number)
            throw new ArgumentException("Invalid coordinate.");
        var p = new GeoPoint(value.GetProperty("latitude").GetDouble(), value.GetProperty("longitude").GetDouble());
        GeoDistance.Validate(p);
        return p;
    }

    private static RecommendationRequest Parse(JsonElement root, DateTimeOffset now)
    {
        if (!Fields(root, "origin", "destination", "desiredDeparture", "requiredSeats") ||
            root.GetProperty("requiredSeats").ValueKind != JsonValueKind.Number ||
            !root.GetProperty("requiredSeats").TryGetInt32(out int seats) || seats is < 1 or > 4 ||
            root.GetProperty("desiredDeparture").ValueKind != JsonValueKind.String)
            throw new ArgumentException("Invalid request.");
        var text = root.GetProperty("desiredDeparture").GetString()!;
        if (!Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$") ||
            !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var desired) ||
            desired <= now || desired > now.AddDays(30)) throw new ArgumentException("Invalid departure.");
        var origin = Point(root.GetProperty("origin")); var destination = Point(root.GetProperty("destination"));
        if (GeoDistance.HaversineKm(origin, destination) < .05) throw new ArgumentException("Invalid route.");
        return new RecommendationRequest(origin, destination, desired, seats);
    }

    private static async Task<List<BsonDocument>> Snapshot(IMongoDatabase database, CancellationToken ct)
    {
        // Require a deliberately seeded namespace. Missing/unavailable is NOT an empty successful result.
        using var collections = await database.ListCollectionNamesAsync(cancellationToken: ct);
        if (!(await collections.ToListAsync(ct)).Contains(Collection, StringComparer.Ordinal))
            throw new InvalidOperationException("Fixture source unavailable.");
        var docs = await database.GetCollection<BsonDocument>(Collection)
            .Find(FilterDefinition<BsonDocument>.Empty).Sort(Builders<BsonDocument>.Sort.Ascending("_id"))
            .Limit(1001).ToListAsync(ct);
        if (docs.Count > 1000) throw new InvalidOperationException("Fixture limit exceeded.");
        return docs;
    }

    private static IReadOnlyCollection<InternalTripProjection> Project(List<BsonDocument> docs, DateTimeOffset now)
    {
        var result = new List<InternalTripProjection>();
        foreach (var d in docs)
        {
            // Explicit persisted fixture authority. No actual account, vehicle or recurrent ID is exposed.
            if (d["source"].AsString != "ML04_PUBLIC_FIXTURE_V1" ||
                !Regex.IsMatch(d["_id"].AsString, "^SYN-ML04-[0-9]{3}$"))
                throw new InvalidOperationException("Non-fixture candidate.");
            var departure = new DateTimeOffset(d["departureUtc"].AsBsonDateTime.ToUniversalTime());
            var origin = new GeoPoint(d["originLat"].ToDouble(), d["originLng"].ToDouble());
            var destination = new GeoPoint(d["destinationLat"].ToDouble(), d["destinationLng"].ToDouble());
            GeoDistance.Validate(origin); GeoDistance.Validate(destination);
            result.Add(new InternalTripProjection(d["_id"].AsString, origin, destination, departure,
                d["capacity"].AsInt32, d["occupied"].AsInt32, d["status"].AsString,
                d["visibility"].AsString == "PUBLIC" && d["publicationActive"].AsBoolean,
                d["fixtureDriverEligible"].AsBoolean, d["fixtureVehicleEligible"].AsBoolean,
                departure > now.AddMinutes(10) && departure <= now.AddDays(30)));
        }
        return result;
    }

    private static IResult Error(int status, string title) => Results.Problem(statusCode: status, title: title);

    private static async Task<IResult> Handle(HttpContext context, IMongoDatabase database,
        IUserRepository users, ITokenRevocationRepository revocations,
        RecommendationAdapter adapter, TimeProvider clock, CancellationToken requestAborted)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Rutitas-Source"] = "synthetic-public-fixtures";
        if (context.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip))
            return Error(403, "Local fixture laboratory only.");
        if (!context.Request.HasJsonContentType() || context.Request.ContentLength is > 4096 || context.Request.Query.Count != 0)
            return Error(400, "Invalid recommendation request.");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        budget.CancelAfter(TimeSpan.FromSeconds(8));
        var ct = budget.Token;
        try
        {
            if (!await Authorized(context, users, revocations, clock, ct)) return Error(401, "Invalid session.");
            RecommendationRequest request;
            try
            {
                using var body = new MemoryStream(); var buffer = new byte[1024];
                int read;
                while ((read = await context.Request.Body.ReadAsync(buffer.AsMemory(), ct)) > 0)
                {
                    if (body.Length + read > 4096) return Error(400, "Invalid recommendation request.");
                    body.Write(buffer, 0, read);
                }
                using var json = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
                request = Parse(json.RootElement, clock.GetUtcNow());
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or OverflowException)
            { return Error(400, "Invalid recommendation request."); }
            var before = await Snapshot(database, ct);
            var result = adapter.Recommend(request, Project(before, clock.GetUtcNow()), clock.GetUtcNow());
            var after = await Snapshot(database, ct);
            if (!before.SequenceEqual(after)) return Error(503, "Recommendation snapshot changed.");
            var current = Project(after, clock.GetUtcNow()).ToDictionary(p => p.TripId);
            if (request.DesiredDeparture <= clock.GetUtcNow() || result.Recommendations.Any(r =>
                !current.TryGetValue(r.TripId, out var p) || !p.BookingWindowOpen || !p.VisibleToActor ||
                !p.DriverEligible || !p.VehicleEligible || p.Status != "SCHEDULED" ||
                p.Capacity - p.Occupied != r.AvailableSeats || r.AvailableSeats < request.RequiredSeats))
                return Error(503, "Recommendation snapshot changed.");
            // Best effort recheck for public synthetic fixtures only. Not the pending shared guard.
            if (!await Authorized(context, users, revocations, clock, ct)) return Error(401, "Invalid session.");
            ct.ThrowIfCancellationRequested();
            return Results.Ok(result);
        }
        catch (OperationCanceledException) when (requestAborted.IsCancellationRequested) { throw; }
        catch (Exception) { return Error(503, "Recommendations temporarily unavailable."); }
    }
}
