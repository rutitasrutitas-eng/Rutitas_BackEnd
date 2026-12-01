using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Infrastructure.Repositories;
using Rutitas.Domain.Entities;
using Rutitas.Domain.RecurringTrips;

namespace Rutitas.Api.Controllers;

// Deliberately absent from product MVC discovery and DI.
public sealed record IsolatedTripVehicle(string VehiclePublicId,string Make,string Model,string Color,int EnabledPassengerSeats);
public interface IIsolatedTripAuthority
{
    IsolatedTripVehicle? Vehicle(string actor,string vehicleId);
    (string Id,string Name) Driver(string actor);
}
[NonController]
[Authorize]
public sealed class FunctionalTripsController(IMongoDatabase database, IsolatedC08IntentLedger ledger,
    IPublicationAuthority authority, IIsolatedIssuePolicy policy, IIsolatedTripAuthority tripAuthority, TimeProvider clock, IWebHostEnvironment environment) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private sealed record Outcome(int Status, string? Payload, string? Code);
    private sealed class AuthorityChangedException : Exception { }
    private IsolatedFunctionalPublicationStore Store(IClientSessionHandle? session = null) => new(database, session);
    private string? Actor()
    {
        var ids = User.FindAll("sub").Select(x => x.Value).ToArray();
        return User.Identity?.IsAuthenticated == true && ids.Length == 1 && policy.IsActive(ids[0]) ? ids[0] : null;
    }
    private IActionResult Error(int status, string code)
    {
        var result = new ObjectResult(new { type = "about:blank", title = "Trip request unavailable",
            status, traceId = HttpContext.TraceIdentifier, code }) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
    private IActionResult? CheckAccess(CommandBinding binding) => !policy.IsActive(binding.Account)
        ? Error(401, "UNAUTHENTICATED") : policy.AccessStatus(binding) switch
        { 200 => null, 403 => Error(403, "FORBIDDEN"), 404 => Error(404, "NOT_FOUND"), _ => Error(503, "TEMPORARILY_UNAVAILABLE") };
    private sealed record TripInput(string ServiceDate, string DepartureLocalTime, int Capacity, int OperationalDurationMinutes,
        int WaitMinutes, PublicationMoney PricePerSeat, string VehicleId, string[] PickupPointIds, string Mode, string? ReplacesTripInstanceId);
    private sealed record TripRow(string Id, string Publication, string Owner, string VehicleId, string ServiceDate,
        string DepartureLocalTime, DateTimeOffset Departure, int Capacity, int Duration, int Wait,
        PublicationMoney Price, PublicationLocation Origin, PublicationLocation Destination,
        PublicationPickupPoint[] Pickups, IsolatedTripVehicle Vehicle, string DriverPublicId, string DriverName,
        long Version = 1, long ConditionsVersion = 1, int Occupied = 0, string Status = "SCHEDULED");
    private static TripInput Parse(byte[] body)
    {
        using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement;
        var required = new HashSet<string>(StringComparer.Ordinal) { "serviceDate", "departureLocalTime", "capacity", "operationalDurationMinutes", "waitMinutes", "pricePerSeat", "vehicleId", "pickupPointIds", "mode" };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (root.ValueKind != JsonValueKind.Object) throw new ArgumentException();
        foreach (var p in root.EnumerateObject())
            if (!seen.Add(p.Name) || (!required.Contains(p.Name) && p.Name != "replacesTripInstanceId") || p.Value.ValueKind == JsonValueKind.Null) throw new ArgumentException();
        if (!required.IsSubsetOf(seen)) throw new ArgumentException();
        foreach (var name in new[]{"serviceDate","departureLocalTime","vehicleId","mode"})
            if(root.GetProperty(name).ValueKind!=JsonValueKind.String) throw new ArgumentException();
        foreach (var name in new[]{"capacity","operationalDurationMinutes","waitMinutes"})
            if(root.GetProperty(name).ValueKind!=JsonValueKind.Number || !root.GetProperty(name).TryGetInt32(out _)) throw new ArgumentException();
        if(root.GetProperty("pickupPointIds").ValueKind!=JsonValueKind.Array || root.GetProperty("pickupPointIds").EnumerateArray().Any(x=>x.ValueKind!=JsonValueKind.String)) throw new ArgumentException();
        if(root.TryGetProperty("replacesTripInstanceId",out var replace) && replace.ValueKind!=JsonValueKind.String) throw new ArgumentException();
        var mode = root.GetProperty("mode").GetString();
        if (mode is not ("SCHEDULED" or "PREPARED") || (mode == "PREPARED") != seen.Contains("replacesTripInstanceId")) throw new ArgumentException();
        var money = root.GetProperty("pricePerSeat");
        if (money.ValueKind != JsonValueKind.Object || money.EnumerateObject().Count() != 2 || !money.TryGetProperty("amountMinor", out var amount) || !amount.TryGetInt32(out _) || !money.TryGetProperty("currency", out var currency) || currency.ValueKind != JsonValueKind.String) throw new ArgumentException();
        var x = JsonSerializer.Deserialize<TripInput>(body, JsonOptions) ?? throw new ArgumentException();
        if (!TripScheduleRules.ValidId(x.VehicleId) || x.PickupPointIds is null || x.PickupPointIds.Length is < 1 or > 20 || x.PickupPointIds.Any(p => !TripScheduleRules.ValidId(p)) || x.PickupPointIds.Distinct().Count() != x.PickupPointIds.Length || x.PricePerSeat is null || x.PricePerSeat.Currency != "MXN" || !TripScheduleRules.ValidLimits(x.Capacity, 0, 4, x.PricePerSeat.AmountMinor, x.OperationalDurationMinutes, x.WaitMinutes) || (x.ReplacesTripInstanceId is not null && !TripScheduleRules.ValidId(x.ReplacesTripInstanceId))) throw new ArgumentException();
        _ = TripScheduleRules.ResolveDeparture(x.ServiceDate, x.DepartureLocalTime, TripScheduleRules.PilotZone);
        return x;
    }
    private IMongoCollection<BsonDocument> Trips => database.GetCollection<BsonDocument>("functionalTrips").WithReadConcern(ReadConcern.Majority).WithReadPreference(ReadPreference.Primary).WithWriteConcern(WriteConcern.WMajority);
    private IMongoCollection<BsonDocument> Guards => database.GetCollection<BsonDocument>("functionalTripGuards").WithWriteConcern(WriteConcern.WMajority);
    private IMongoCollection<BsonDocument> Results => database.GetCollection<BsonDocument>("functionalTripResults").WithReadConcern(ReadConcern.Majority).WithReadPreference(ReadPreference.Primary).WithWriteConcern(WriteConcern.WMajority);
    private static TripRow Decode(BsonDocument row)
    {
        var t=JsonSerializer.Deserialize<TripRow>(row["payload"].AsString, JsonOptions) ?? throw new InvalidOperationException("Invalid trip.");
        if(t.Id!=row["_id"].AsString || t.Owner!=row["owner"].AsString || t.VehicleId!=row["vehicleId"].AsString || t.Publication!=row["publication"].AsString || t.Departure.ToUnixTimeSeconds()!=row["departure"].ToInt64() || t.Status!="SCHEDULED" || !TripScheduleRules.ValidLimits(t.Capacity,t.Occupied,t.Vehicle.EnabledPassengerSeats,t.Price.AmountMinor,t.Duration,t.Wait)) throw new InvalidOperationException("Inconsistent synthetic trip.");
        return t;
    }
    private static TripWindow Window(TripRow t) => new(t.Owner,t.VehicleId,t.Departure,t.Duration);
    private object View(TripRow t, string actor)
    {
        var reason = TripScheduleRules.Evaluate(Enum.Parse<CandidateTripState>(t.Status,true), new(t.Capacity,t.Occupied),t.Departure,clock.GetUtcNow(),policy.IsActive(t.Owner) && tripAuthority.Vehicle(t.Owner,t.VehicleId) is not null,true);
        var reasonCode = reason switch { CandidateBookingReason.None => "NONE", CandidateBookingReason.NoSeats => "NO_SEATS", CandidateBookingReason.BookingClosed => "BOOKING_CLOSED", CandidateBookingReason.OutsideHorizon => "OUTSIDE_HORIZON", CandidateBookingReason.HistoricalCapacityUnresolved => "HISTORICAL_CAPACITY_UNRESOLVED", CandidateBookingReason.NotEligible => "NOT_ELIGIBLE", _ => reason.ToString().ToUpperInvariant() };
        return new { tripInstanceId=t.Id,publishedRouteId=t.Publication,serviceDate=t.ServiceDate,departureAtUtc=t.Departure.UtcDateTime,timeZoneId=TripScheduleRules.PilotZone,capacity=t.Capacity,availableSeats=t.Capacity-t.Occupied,status=t.Status,bookingEnabled=reason==CandidateBookingReason.None,version=t.Version,departureLocalTime=t.DepartureLocalTime,operationalDurationMinutes=t.Duration,waitMinutes=t.Wait,pricePerSeat=t.Price,occupiedSeats=t.Occupied,conditionsVersion=t.ConditionsVersion,origin=t.Origin,destination=t.Destination,pickupPoints=t.Pickups,driver=new { driverPublicId=t.DriverPublicId,displayName=t.DriverName },vehicle=t.Vehicle,bookingDisabledReason=reasonCode,projection=t.Owner==actor?"OWNER":"VISIBLE" };
    }
    private async Task<PublishedRoute> Publication(string actor,string id,IClientSessionHandle? session,CancellationToken ct)
    {
        var p = await new IsolatedFunctionalPublicationStore(database,session).FindAsync(id,ct);
        if (p is null || (p.OwnerId != actor && (p.Status != "PUBLISHED" || !await authority.CanViewAsync(actor,p,ct)))) throw new PublicationRuleException("NOT_FOUND",404);
        return p;
    }
    private async Task<object> CreateTrip(string actor,string resource,TripInput input,IClientSessionHandle session,CancellationToken ct)
    {
        // Guards must already exist for the finite synthetic identities. No upsert or global failpoint.
        foreach (var id in new[] { "driver:"+actor,"vehicle:"+input.VehicleId }.OrderBy(x=>x,StringComparer.Ordinal))
        {
            var guard=await Guards.UpdateOneAsync(session,new BsonDocument("_id",id),new BsonDocument("$inc",new BsonDocument("revision",1L)),cancellationToken:ct);
            if (guard.MatchedCount!=1) throw new PublicationRuleException("VEHICLE_NOT_ELIGIBLE",409);
        }
        var pub=await Publication(actor,resource,session,ct);
        if(pub.OwnerId!=actor || pub.Status!="PUBLISHED" || !await authority.CanWriteAsync(actor,pub,ct)) throw new PublicationRuleException("NOT_FOUND",404);
        var vehicle=tripAuthority.Vehicle(actor,input.VehicleId);
        if(vehicle is null || !TripScheduleRules.ValidLimits(input.Capacity,0,vehicle.EnabledPassengerSeats,input.PricePerSeat.AmountMinor,input.OperationalDurationMinutes,input.WaitMinutes)) throw new PublicationRuleException("VEHICLE_NOT_ELIGIBLE",409);
        var departure=TripScheduleRules.ResolveDeparture(input.ServiceDate,input.DepartureLocalTime,TripScheduleRules.PilotZone);
        if(departure<=clock.GetUtcNow() || departure>clock.GetUtcNow().AddDays(30)) throw new PublicationRuleException("TIME_INVALID",400);
        var day=DateOnly.ParseExact(input.ServiceDate,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture).DayOfWeek.ToString()[..3].ToUpperInvariant();
        if(pub.Recurring && !pub.Days.Contains(day)) throw new PublicationRuleException("TIME_INVALID",400);
        var pickups=pub.PickupPoints.Where(p=>input.PickupPointIds.Contains(p.PickupPointId)).OrderBy(p=>p.Order).ToArray();
        if(pickups.Length!=input.PickupPointIds.Length) throw new PublicationRuleException("INVALID_REQUEST",400);
        var driver=tripAuthority.Driver(actor);
        var trip=new TripRow(Guid.NewGuid().ToString("N"),resource,actor,input.VehicleId,input.ServiceDate,input.DepartureLocalTime,departure,input.Capacity,input.OperationalDurationMinutes,input.WaitMinutes,input.PricePerSeat,pub.Origin,pub.Destination,pickups,vehicle,driver.Id,driver.Name);
        var filter=new BsonDocument("$or",new BsonArray{new BsonDocument("owner",actor),new BsonDocument("vehicleId",input.VehicleId),new BsonDocument("publication",resource)});
        var rows=await Trips.Find(session,filter).Limit(1001).ToListAsync(ct);
        if(rows.Count>1000) throw new InvalidOperationException("Bounded synthetic snapshot exceeded.");
        foreach(var row in rows.Select(Decode))
        {
            if(row.Publication==resource && row.Departure==departure) throw new PublicationRuleException("DUPLICATE_TRIP_OCCURRENCE",409);
            if(row.Status=="SCHEDULED" && TripScheduleRules.Incompatible(Window(row),Window(trip))) throw new PublicationRuleException(row.Owner==actor?"DRIVER_SCHEDULE_CONFLICT":"VEHICLE_SCHEDULE_CONFLICT",409);
        }
        await Trips.InsertOneAsync(session,new BsonDocument { {"_id",trip.Id},{"owner",actor},{"vehicleId",trip.VehicleId},{"publication",resource},{"departure",departure.ToUnixTimeSeconds()},{"payload",JsonSerializer.Serialize(trip,JsonOptions)} },cancellationToken:ct);
        return View(trip,actor);
    }
    [HttpGet("api/v1/published-routes/{publishedRouteId}/trips")]
    public Task<IActionResult> List(string publishedRouteId,[FromQuery(Name="from")] string? from,[FromQuery(Name="to")] string? to,int page=1,int pageSize=20,CancellationToken ct=default) => Read(async actor=>
    {
        if(!TripScheduleRules.ValidId(publishedRouteId) || !DateOnly.TryParseExact(from,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var first) || !DateOnly.TryParseExact(to,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var last) || last.DayNumber-first.DayNumber is <0 or >29 || page<1 || pageSize is <1 or >100) throw new PublicationRuleException("INVALID_REQUEST",400);
        await Publication(actor,publishedRouteId,null,ct);
        var rows=await Trips.Find(new BsonDocument("publication",publishedRouteId)).Limit(1001).ToListAsync(ct);
        if(rows.Count>1000) throw new InvalidOperationException("Bounded synthetic snapshot exceeded.");
        var ordered=rows.Select(Decode).Where(t=>string.CompareOrdinal(t.ServiceDate,from)>=0 && string.CompareOrdinal(t.ServiceDate,to)<=0 && (t.Owner==actor || t.Status is not ("PREPARED" or "DISCARDED"))).OrderBy(t=>t.Departure).ThenBy(t=>t.Id,StringComparer.Ordinal).ToArray();
        var skip=(long)(page-1)*pageSize;
        var items=skip>=ordered.Length?Array.Empty<object>():ordered.Skip((int)skip).Take(pageSize).Select(t=>View(t,actor)).ToArray();
        return new {items,page,pageSize,total=ordered.Length,totalPages=(ordered.Length+pageSize-1)/pageSize};
    });
    [HttpGet("api/v1/trips/{tripInstanceId}")]
    public Task<IActionResult> Detail(string tripInstanceId,CancellationToken ct)=>Read(async actor=>
    {
        if(!TripScheduleRules.ValidId(tripInstanceId)) throw new PublicationRuleException("INVALID_REQUEST",400);
        var row=await Trips.Find(new BsonDocument("_id",tripInstanceId)).FirstOrDefaultAsync(ct)??throw new PublicationRuleException("NOT_FOUND",404);
        var t=Decode(row);await Publication(actor,t.Publication,null,ct);
        if(t.Owner!=actor && t.Status is ("PREPARED" or "DISCARDED")) throw new PublicationRuleException("NOT_FOUND",404);
        return View(t,actor);
    });
    [HttpPost("api/v1/published-routes/{publishedRouteId}/trips")]
    public Task<IActionResult> Create(string publishedRouteId,CancellationToken ct)=>Mutate("CREATE_TRIP",publishedRouteId,ct);

    private async Task<IActionResult> Read(Func<string, Task<object>> action)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!environment.IsEnvironment("Testing")) return Error(503, "TEMPORARILY_UNAVAILABLE");
        var actor = Actor(); if (actor is null) return Error(401, "UNAUTHENTICATED");
        if (!ModelState.IsValid || Request.Query.Any(x => x.Value.Count != 1)) return Error(400, "INVALID_REQUEST");
        try
        {
            _ = Store();
            var value = await action(actor);
            return policy.IsActive(actor) ? Ok(value) : Error(401, "UNAUTHENTICATED");
        }
        catch (PublicationRuleException ex) { return Error(ex.Status, ex.Code); }
        catch (Exception ex) when (ex is MongoException or TimeoutException or InvalidOperationException or JsonException)
        { return Error(503, "TEMPORARILY_UNAVAILABLE"); }
    }
    private IActionResult Respond(Outcome outcome, bool replay)
    {
        Response.Headers["Idempotency-Replayed"] = replay ? "true" : "false";
        if (outcome.Code is not null) return Error(outcome.Status, outcome.Code);
        return new ContentResult { StatusCode = outcome.Status, ContentType = "application/json", Content = outcome.Payload };
    }
    private async Task<IActionResult> Mutate(string operation, string? resource, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!environment.IsEnvironment("Testing")) return Error(503, "TEMPORARILY_UNAVAILABLE");
        var actor = Actor(); if (actor is null) return Error(401, "UNAUTHENTICATED");
        if (!policy.TryConsume(actor, clock.GetUtcNow())) return Error(429, "RATE_LIMITED");
        if (Request.Query.Count != 0 || !string.Equals(Request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var keys) || keys.Count != 1 || keys[0] is not { Length: >= 32 and <= 2048 } credential)
            return Error(400, "INVALID_IDEMPOTENCY_KEY");
        if (Request.ContentLength > 65536) return Error(400, "LIMIT_EXCEEDED");
        byte[] body; TripInput input; CommandBinding binding;
        try
        {
            using var bytes = new MemoryStream(); var buffer = new byte[4096];
            while (true)
            {
                int read = await Request.Body.ReadAsync(buffer.AsMemory(), ct); if (read == 0) break;
                if (bytes.Length + read > 65536) return Error(400, "LIMIT_EXCEEDED");
                bytes.Write(buffer, 0, read);
            }
            body = bytes.ToArray();
            _ = StrictUtf8.GetString(body);
            input = Parse(body);
            if (input.Mode == "PREPARED") return Error(503,"TEMPORARILY_UNAVAILABLE");
            binding = new(actor, "testing", operation, resource, CandidateCommandFingerprint.Compute(operation, resource, body));
            if (!CandidateKeyRules.ValidBinding(binding)) return Error(400, "INVALID_REQUEST");
        }
        catch (PublicationRuleException ex) { return Error(ex.Status, ex.Code); }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException) { return Error(400, "INVALID_REQUEST"); }
        try
        {
            // Construct guarded store before using any collection. Scope is local and disposable.
            _ = Store();
            var denied = CheckAccess(binding); if (denied is not null) return denied;
            var initial = CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey, new(EvidenceState.Missing));
            if (initial == KeyDecision.Invalid) return Error(400, "INVALID_IDEMPOTENCY_KEY");
            if (initial == KeyDecision.BindingMismatch) return Error(409, "IDEMPOTENCY_KEY_REUSED");
            var admission = await ledger.AdmitOrRecoverSyntheticAsync(credential, actor, "testing", true, operation, resource,
                body, policy.ResolveKey, clock.GetUtcNow(), ct);
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(credential))).ToLowerInvariant();
            if (admission.State == VerifiedSyntheticState.ReplayReference)
            {
                var row = await Results.Find(new BsonDocument { { "_id", admission.ResultReference! }, { "digest", digest },
                    { "actor", actor }, { "operation", operation }, { "resource", resource is null ? BsonNull.Value : new BsonString(resource) } }).FirstOrDefaultAsync(ct);
                denied = CheckAccess(binding); if (denied is not null) return denied;
                if (row is null || CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey,
                    new(EvidenceState.Missing)) == KeyDecision.Invalid) return Error(503, "RESULT_UNKNOWN");
                return Respond(new(row["status"].AsInt32, row["payload"].IsBsonNull ? null : row["payload"].AsString,
                    row["code"].IsBsonNull ? null : row["code"].AsString), true);
            }
            if (admission.State == VerifiedSyntheticState.ResultUnavailable) return Error(409, "IDEMPOTENCY_RESULT_UNAVAILABLE");
            if (admission.State == VerifiedSyntheticState.InProgress) return Error(409, "OPERATION_IN_PROGRESS");
            if (admission.State != VerifiedSyntheticState.Claimed || admission.Metadata is null || admission.Claim is null)
                return Error(409, "RESULT_UNKNOWN");
            var resultId = Guid.NewGuid();
            using var session = await database.Client.StartSessionAsync(cancellationToken: ct);
            var outcome = await session.WithTransactionAsync(async (s, token) =>
            {
                if (CheckAccess(binding) is not null || CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey,
                    new(EvidenceState.Missing)) != KeyDecision.AdmitCandidate) throw new AuthorityChangedException();
                Outcome value;
                try
                {
                    var view = await CreateTrip(actor,resource!,input,s,token);
                    value = new(201,JsonSerializer.Serialize(view,JsonOptions),null);
                }
                catch (PublicationRuleException ex) when (ex.Status is 400 or 409)
                { value = new(ex.Status, null, ex.Code); }
                // Business result and ledger terminal evidence are committed together.
                if (!policy.IsActive(actor) || !await authority.IsActiveAsync(actor, token) ||
                    CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey,
                        new(EvidenceState.Missing)) != KeyDecision.AdmitCandidate) throw new AuthorityChangedException();
                await Results.InsertOneAsync(s, new BsonDocument { { "_id", resultId.ToString("D") }, { "digest", digest },
                    { "actor", actor }, { "operation", operation }, { "resource", resource is null ? BsonNull.Value : new BsonString(resource) },
                    { "status", value.Status }, { "payload", value.Payload is null ? BsonNull.Value : new BsonString(value.Payload) },
                    { "code", value.Code is null ? BsonNull.Value : new BsonString(value.Code) } }, cancellationToken: token);
                if (!await ledger.CompleteSyntheticInTransactionAsync(s, admission.Metadata!, admission.Claim.Value,
                    resultId, clock.GetUtcNow(), token)) throw new InvalidOperationException("Terminal evidence CAS failed.");
                return value;
            }, new TransactionOptions(readConcern: ReadConcern.Snapshot, readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority), ct);
            denied = CheckAccess(binding); if (denied is not null) return denied;
            if (CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey, new(EvidenceState.Missing)) == KeyDecision.Invalid)
                return Error(503, "RESULT_UNKNOWN");
            return Respond(outcome, false);
        }
        catch (PublicationRuleException ex) { return Error(ex.Status, ex.Code); }
        catch (Exception ex) when (ex is MongoException or TimeoutException or AuthorityChangedException or InvalidOperationException or JsonException)
        { return Error(503, "RESULT_UNKNOWN"); }
    }
}
