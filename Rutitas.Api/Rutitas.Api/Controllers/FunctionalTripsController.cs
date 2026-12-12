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
using Rutitas.Domain.RecurringBookings;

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
    internal sealed record TripRow(string Id, string Publication, string Owner, string VehicleId, string ServiceDate,
        string DepartureLocalTime, DateTimeOffset Departure, int Capacity, int Duration, int Wait,
        PublicationMoney Price, PublicationLocation Origin, PublicationLocation Destination,
        PublicationPickupPoint[] Pickups, IsolatedTripVehicle Vehicle, string DriverPublicId, string DriverName,
        long Version = 1, long ConditionsVersion = 1, int Occupied = 0, string Status = "SCHEDULED", string? Replaces = null, string? Replacement = null,
        DateTimeOffset? PreparedAt = null, DateTimeOffset? CancelledAt = null, string? CancelReason = null);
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
    internal static TripRow Decode(BsonDocument row)
    {
        var t=JsonSerializer.Deserialize<TripRow>(row["payload"].AsString, JsonOptions) ?? throw new InvalidOperationException("Invalid trip.");
        if(t.Id!=row["_id"].AsString || t.Owner!=row["owner"].AsString || t.VehicleId!=row["vehicleId"].AsString || t.Publication!=row["publication"].AsString || t.Departure.ToUnixTimeSeconds()!=row["departure"].ToInt64() || t.Status is not ("SCHEDULED" or "PREPARED" or "DISCARDED" or "CANCELLED" or "COMPLETED") || (t.Status=="PREPARED" && (t.Replaces is null || t.PreparedAt is null || t.Occupied!=0)) || !TripScheduleRules.ValidLimits(t.Capacity,t.Occupied,t.Vehicle.EnabledPassengerSeats,t.Price.AmountMinor,t.Duration,t.Wait)) throw new InvalidOperationException("Inconsistent synthetic trip.");
        return t;
    }
    private static TripWindow Window(TripRow t) => new(t.Owner,t.VehicleId,t.Departure,t.Duration);
    private object View(TripRow t, string actor)
    {
        var reason = TripScheduleRules.Evaluate(Enum.Parse<CandidateTripState>(t.Status,true), new(t.Capacity,t.Occupied),t.Departure,clock.GetUtcNow(),policy.IsActive(t.Owner) && tripAuthority.Vehicle(t.Owner,t.VehicleId) is not null,true);
        return ProjectTrip(t, actor, reason);
    }

    internal static object ProjectTrip(TripRow t, string actor, CandidateBookingReason reason)
    {
        var reasonCode = reason switch { CandidateBookingReason.None => "NONE", CandidateBookingReason.NoSeats => "NO_SEATS", CandidateBookingReason.BookingClosed => "BOOKING_CLOSED", CandidateBookingReason.OutsideHorizon => "OUTSIDE_HORIZON", CandidateBookingReason.HistoricalCapacityUnresolved => "HISTORICAL_CAPACITY_UNRESOLVED", CandidateBookingReason.NotEligible => "NOT_ELIGIBLE", _ => reason.ToString().ToUpperInvariant() };
        var result = new { tripInstanceId=t.Id,publishedRouteId=t.Publication,serviceDate=t.ServiceDate,departureAtUtc=t.Departure.UtcDateTime,timeZoneId=TripScheduleRules.PilotZone,capacity=t.Capacity,availableSeats=t.Capacity-t.Occupied,status=t.Status,bookingEnabled=reason==CandidateBookingReason.None,version=t.Version,departureLocalTime=t.DepartureLocalTime,operationalDurationMinutes=t.Duration,waitMinutes=t.Wait,pricePerSeat=t.Price,occupiedSeats=t.Occupied,conditionsVersion=t.ConditionsVersion,origin=t.Origin,destination=t.Destination,pickupPoints=t.Pickups,driver=new { driverPublicId=t.DriverPublicId,displayName=t.DriverName },vehicle=t.Vehicle,bookingDisabledReason=reasonCode,projection=t.Owner==actor?"OWNER":"VISIBLE" };
        if(t.Owner!=actor || t.Replaces is null) return result;
        var fields=JsonSerializer.SerializeToElement(result,JsonOptions).EnumerateObject().ToDictionary(p=>p.Name,p=>(object)p.Value);
        fields["replacesTripInstanceId"]=t.Replaces; return fields;
    }
    private async Task<PublishedRoute> Publication(string actor,string id,IClientSessionHandle? session,CancellationToken ct)
    {
        var p = await new IsolatedFunctionalPublicationStore(database,session).FindAsync(id,ct);
        if (p is null || (p.OwnerId != actor && (p.Status != "PUBLISHED" || !await authority.CanViewAsync(actor,p,ct)))) throw new PublicationRuleException("NOT_FOUND",404);
        return p;
    }
    private async Task<object> CreateTrip(string actor,string resource,TripInput input,IClientSessionHandle session,CancellationToken ct)
    {
        await LockGuards(session,actor,[input.VehicleId],ct);
        TripRow? original=null;
        if(input.Mode=="PREPARED")
        {
            original=await OwnedTrip(actor,input.ReplacesTripInstanceId!,session,ct);
            if(original.Publication!=resource || original.Status!="SCHEDULED" || original.Departure<=clock.GetUtcNow()) throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE",409);
            await RequireNoOpenReplacement(original,session,ct);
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
        var trip=new TripRow(Guid.NewGuid().ToString("N"),resource,actor,input.VehicleId,input.ServiceDate,input.DepartureLocalTime,departure,input.Capacity,input.OperationalDurationMinutes,input.WaitMinutes,input.PricePerSeat,pub.Origin,pub.Destination,pickups,vehicle,driver.Id,driver.Name,Status:input.Mode,Replaces:original?.Id,PreparedAt:original is null?null:clock.GetUtcNow());
        var filter=new BsonDocument("$or",new BsonArray{new BsonDocument("owner",actor),new BsonDocument("vehicleId",input.VehicleId),new BsonDocument("publication",resource)});
        var rows=await Trips.Find(session,filter).Limit(1001).ToListAsync(ct);
        if(rows.Count>1000) throw new InvalidOperationException("Bounded synthetic snapshot exceeded.");
        foreach(var row in rows.Select(Decode))
        {
            if(row.Publication==resource && row.Departure==departure) throw new PublicationRuleException("DUPLICATE_TRIP_OCCURRENCE",409);
            if(row.Id!=original?.Id && row.Status=="SCHEDULED" && TripScheduleRules.Incompatible(Window(row),Window(trip))) throw new PublicationRuleException(row.Owner==actor?"DRIVER_SCHEDULE_CONFLICT":"VEHICLE_SCHEDULE_CONFLICT",409);
        }
        await Trips.InsertOneAsync(session,Encode(trip),cancellationToken:ct);
        return View(trip,actor);
    }
    private const long MaxVersion=9007199254740991L;
    internal static BsonDocument Encode(TripRow t)=>new(){{"_id",t.Id},{"owner",t.Owner},{"vehicleId",t.VehicleId},{"publication",t.Publication},{"departure",t.Departure.ToUnixTimeSeconds()},{"payload",JsonSerializer.Serialize(t,JsonOptions)}};
    private async Task LockGuards(IClientSessionHandle session,string actor,IEnumerable<string> vehicles,CancellationToken ct)
    {
        foreach(var id in vehicles.Select(x=>"vehicle:"+x).Append("driver:"+actor).Distinct().OrderBy(x=>x,StringComparer.Ordinal))
        {
            var guard=await Guards.UpdateOneAsync(session,new BsonDocument("_id",id),new BsonDocument("$inc",new BsonDocument("revision",1L)),cancellationToken:ct);
            if(guard.MatchedCount!=1) throw new PublicationRuleException("VEHICLE_NOT_ELIGIBLE",409);
        }
    }
    private async Task<TripRow> OwnedTrip(string actor,string id,IClientSessionHandle session,CancellationToken ct)
    {
        var row=await Trips.Find(session,new BsonDocument{{"_id",id},{"owner",actor}}).FirstOrDefaultAsync(ct)??throw new PublicationRuleException("NOT_FOUND",404);
        return Decode(row);
    }
    private async Task RequireNoOpenReplacement(TripRow t,IClientSessionHandle session,CancellationToken ct)
    {
        var rows=await Trips.Find(session,new BsonDocument("owner",t.Owner)).Limit(1001).ToListAsync(ct);
        if(rows.Count>1000) throw new InvalidOperationException("Bounded synthetic snapshot exceeded.");
        if(rows.Select(Decode).Any(x=>x.Replaces==t.Id && x.Status=="PREPARED")) throw new PublicationRuleException("REPLACEMENT_ALREADY_OPEN",409);
    }
    private async Task CheckSchedule(TripRow t,IClientSessionHandle session,CancellationToken ct,string? except=null)
    {
        var rows=await Trips.Find(session,new BsonDocument("$or",new BsonArray{new BsonDocument("owner",t.Owner),new BsonDocument("vehicleId",t.VehicleId),new BsonDocument("publication",t.Publication)})).Limit(1001).ToListAsync(ct);
        if(rows.Count>1000) throw new InvalidOperationException("Bounded synthetic snapshot exceeded.");
        foreach(var row in rows.Select(Decode).Where(x=>x.Id!=t.Id))
        {
            if(row.Publication==t.Publication && row.Departure==t.Departure) throw new PublicationRuleException("DUPLICATE_TRIP_OCCURRENCE",409);
            if(row.Id!=except && row.Status=="SCHEDULED" && TripScheduleRules.Incompatible(Window(row),Window(t))) throw new PublicationRuleException(row.Owner==t.Owner?"DRIVER_SCHEDULE_CONFLICT":"VEHICLE_SCHEDULE_CONFLICT",409);
        }
    }
    private async Task Replace(TripRow old,TripRow changed,IClientSessionHandle session,CancellationToken ct)
    {
        var filter=new BsonDocument{{"_id",old.Id},{"owner",old.Owner},{"payload",JsonSerializer.Serialize(old,JsonOptions)}};
        // The stored payload is serialized by this same adapter. A mismatch must abort the transaction.
        var result=await Trips.ReplaceOneAsync(session,filter,Encode(changed),cancellationToken:ct);
        if(!result.IsAcknowledged || result.MatchedCount!=1) throw new InvalidOperationException("Trip CAS failed.");
    }
    private sealed record ChangeInput(long ExpectedVersion,string Command,JsonElement Fields,string? Reason,string? Replacement);
    private static ChangeInput ParseChange(string operation,byte[] body)
    {
        using var doc=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=8});
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object) throw new ArgumentException();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var x in root.EnumerateObject()) if(!seen.Add(x.Name)||x.Value.ValueKind==JsonValueKind.Null) throw new ArgumentException();
        if(!root.TryGetProperty("expectedVersion",out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetInt64(out long version)||version<1||version>MaxVersion) throw new ArgumentException();
        if(operation=="CANCEL_TRIP")
        {
            if(seen.Any(x=>x is not ("expectedVersion" or "reasonCode" or "replacementTripInstanceId"))||!root.TryGetProperty("reasonCode",out var r)||r.ValueKind!=JsonValueKind.String) throw new ArgumentException();
            var reason=r.GetString(); var replacement=root.TryGetProperty("replacementTripInstanceId",out var repl)?repl.GetString():null;
            if(reason is not ("DRIVER_UNAVAILABLE" or "VEHICLE_UNAVAILABLE" or "RESCHEDULE" or "OTHER") || (reason=="RESCHEDULE")!=seen.Contains("replacementTripInstanceId") || (replacement is not null&&!TripScheduleRules.ValidId(replacement))) throw new ArgumentException();
            return new(version,"CANCEL",root.Clone(),reason,replacement);
        }
        if(!root.TryGetProperty("command",out var cmd)||cmd.ValueKind!=JsonValueKind.String) throw new ArgumentException();
        var command=cmd.GetString();
        if(command is "ACTIVATE" or "DISCARD") { if(seen.Count!=2) throw new ArgumentException(); }
        else if(command=="EDIT")
        {
            if(seen.Count<3||seen.Any(x=>x is not ("expectedVersion" or "command" or "serviceDate" or "departureLocalTime" or "capacity" or "operationalDurationMinutes" or "waitMinutes" or "pricePerSeat" or "vehicleId" or "pickupPointIds"))) throw new ArgumentException();
        }
        else throw new ArgumentException();
        return new(version,command!,root.Clone(),null,null);
    }
    private TripInput EditInput(TripRow t,JsonElement patch)
    {
        var fields=new Dictionary<string,object>{["serviceDate"]=t.ServiceDate,["departureLocalTime"]=t.DepartureLocalTime,["capacity"]=t.Capacity,["operationalDurationMinutes"]=t.Duration,["waitMinutes"]=t.Wait,["pricePerSeat"]=t.Price,["vehicleId"]=t.VehicleId,["pickupPointIds"]=t.Pickups.Select(x=>x.PickupPointId).ToArray(),["mode"]="SCHEDULED"};
        foreach(var p in patch.EnumerateObject()) if(p.Name is not ("expectedVersion" or "command")) fields[p.Name]=p.Value;
        try { return Parse(JsonSerializer.SerializeToUtf8Bytes(fields,JsonOptions)); }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or JsonException) { throw new PublicationRuleException("INVALID_REQUEST",400); }
    }
    private async Task<TripRow> Revalidate(TripRow t,TripInput input,IClientSessionHandle s,CancellationToken ct)
    {
        var pub=await Publication(t.Owner,t.Publication,s,ct);
        if(pub.Status!="PUBLISHED"||pub.OwnerId!=t.Owner||!await authority.CanWriteAsync(t.Owner,pub,ct)) throw new PublicationRuleException("NOT_FOUND",404);
        var vehicle=tripAuthority.Vehicle(t.Owner,input.VehicleId);
        if(vehicle is null||!TripScheduleRules.ValidLimits(input.Capacity,t.Occupied,vehicle.EnabledPassengerSeats,input.PricePerSeat.AmountMinor,input.OperationalDurationMinutes,input.WaitMinutes)) throw new PublicationRuleException("VEHICLE_NOT_ELIGIBLE",409);
        var departure=TripScheduleRules.ResolveDeparture(input.ServiceDate,input.DepartureLocalTime,TripScheduleRules.PilotZone);
        var now=clock.GetUtcNow(); if(departure<=now.AddMinutes(10)||departure>now.AddDays(30)) throw new PublicationRuleException("TIME_INVALID",400);
        var day=DateOnly.ParseExact(input.ServiceDate,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture).DayOfWeek.ToString()[..3].ToUpperInvariant();
        if(pub.Recurring&&!pub.Days.Contains(day)) throw new PublicationRuleException("TIME_INVALID",400);
        var pickups=pub.PickupPoints.Where(p=>input.PickupPointIds.Contains(p.PickupPointId)).OrderBy(p=>p.Order).ToArray();
        if(pickups.Length!=input.PickupPointIds.Length) throw new PublicationRuleException("INVALID_REQUEST",400);
        return t with{ServiceDate=input.ServiceDate,DepartureLocalTime=input.DepartureLocalTime,Departure=departure,VehicleId=input.VehicleId,Vehicle=vehicle,Capacity=input.Capacity,Duration=input.OperationalDurationMinutes,Wait=input.WaitMinutes,Price=input.PricePerSeat,Pickups=pickups};
    }
    private async Task<object> ChangeTrip(string actor,string resource,ChangeInput input,IClientSessionHandle s,CancellationToken ct)
    {
        var current=await OwnedTrip(actor,resource,s,ct);
        if(current.Version!=input.ExpectedVersion) throw new PublicationRuleException("VERSION_CONFLICT",409);
        if(current.Version>=MaxVersion||current.ConditionsVersion>=MaxVersion) throw new PublicationRuleException("VERSION_CONFLICT",409);
        // Active bookings block material edits; cancellation reconciles actual rows in the transaction.
        if(current.Occupied!=0 && input.Command!="CANCEL") throw new PublicationRuleException("TRIP_HAS_ACTIVE_BOOKINGS",409);
        TripInput? edit=input.Command=="EDIT"?EditInput(current,input.Fields):null;
        var vehicles=new List<string>{current.VehicleId}; if(edit is not null) vehicles.Add(edit.VehicleId);
        TripRow? linked=null;
        if(input.Command=="CANCEL"&&input.Reason=="RESCHEDULE") { linked=await OwnedTrip(actor,input.Replacement!,s,ct);vehicles.Add(linked.VehicleId); }
        if(input.Command=="ACTIVATE"&&current.Replaces is not null) { linked=await OwnedTrip(actor,current.Replaces,s,ct);vehicles.Add(linked.VehicleId); }
        await LockGuards(s,actor,vehicles,ct);
        var now=clock.GetUtcNow();
        TripRow changed;
        switch(input.Command)
        {
            case "EDIT":
                if(current.Status!="SCHEDULED"||current.Departure<=now) throw new PublicationRuleException("CANCELLATION_NOT_ALLOWED",409);
                await RequireNoOpenReplacement(current,s,ct);
                changed=await Revalidate(current,edit!,s,ct);await CheckSchedule(changed,s,ct);
                // Effective change only; preserve accepted version on no-op.
                if(JsonSerializer.Serialize(current,JsonOptions)==JsonSerializer.Serialize(changed,JsonOptions)) return View(current,actor);
                changed=changed with{Version=current.Version+1,ConditionsVersion=current.ConditionsVersion+1};break;
            case "CANCEL":
                if(current.Status!="SCHEDULED"||current.Departure<=now) throw new PublicationRuleException("CANCELLATION_NOT_ALLOWED",409);
                if(linked is not null)
                {
                    if(linked.Status!="PREPARED"||linked.Replaces!=current.Id||linked.Publication!=current.Publication||linked.PreparedAt is null||now>=linked.PreparedAt.Value.AddDays(1)||linked.Departure<=now.AddMinutes(10)) throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE",409);
                    var proposed=await Revalidate(linked,EditInput(linked,JsonSerializer.SerializeToElement(new{})),s,ct);await CheckSchedule(proposed,s,ct,current.Id);
                }
                else await RequireNoOpenReplacement(current,s,ct);
                var active=await ActiveBookings(current,s,ct);
                changed=current with{Status="CANCELLED",Occupied=0,Version=current.Version+1,CancelledAt=now,CancelReason=input.Reason,Replacement=linked?.Id};
                await Replace(current,changed,s,ct);
                foreach(var booking in active) await MarkCancelled(booking,now,input.Reason!,s,ct);
                return new{tripInstanceId=changed.Id,status=changed.Status,version=changed.Version,cancelledAtUtc=now.UtcDateTime,reasonCode=input.Reason,cancelledBookings=active.Length,eventsRecorded=active.Length};
            case "ACTIVATE":
                if(current.Status!="PREPARED"||linked is null||linked.Status!="CANCELLED"||linked.Replacement!=current.Id||linked.CancelReason!="RESCHEDULE"||linked.Publication!=current.Publication||current.PreparedAt is null||now>=current.PreparedAt.Value.AddDays(1)) throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE",409);
                changed=await Revalidate(current,EditInput(current,JsonSerializer.SerializeToElement(new{})),s,ct);await CheckSchedule(changed,s,ct);
                changed=changed with{Status="SCHEDULED",Version=current.Version+1,ConditionsVersion=current.ConditionsVersion+1};break;
            case "DISCARD":
                if(current.Status!="PREPARED") throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE",409);
                changed=current with{Status="DISCARDED",Version=current.Version+1};break;
            default: throw new PublicationRuleException("INVALID_REQUEST",400);
        }
        await Replace(current,changed,s,ct);return View(changed,actor);
    }
    [HttpPatch("api/v1/trips/{tripInstanceId}")]
    public Task<IActionResult> Update(string tripInstanceId,CancellationToken ct)=>Mutate("UPDATE_TRIP",tripInstanceId,ct);
    [HttpPost("api/v1/trips/{tripInstanceId}/cancel")]
    public Task<IActionResult> Cancel(string tripInstanceId,CancellationToken ct)=>Mutate("CANCEL_TRIP",tripInstanceId,ct);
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


    internal sealed record AcceptedSnapshot(long ConditionsVersion, DateTime DepartureAtUtc, PublicationLocation Origin,
        PublicationLocation Destination, PublicationPickupPoint PickupPoint, PublicationMoney PricePerSeat,
        PublicationMoney Total, int Seats, DriverProjection Driver, IsolatedTripVehicle Vehicle, DateTime AcceptedAtUtc);
    internal sealed record DriverProjection(string DriverPublicId,string DisplayName);
    internal sealed record BookingRow(string Id,string Trip,string Passenger,int Seats,string Status,DateTime CreatedAtUtc,
        DateTime? CancelledAtUtc,AcceptedSnapshot AcceptedConditions);
    private IMongoCollection<BsonDocument> Bookings => database.GetCollection<BsonDocument>("functionalBookings").WithReadConcern(ReadConcern.Majority).WithReadPreference(ReadPreference.Primary).WithWriteConcern(WriteConcern.WMajority);
    private IMongoCollection<BsonDocument> BookingEvents => database.GetCollection<BsonDocument>("functionalBookingEvents").WithWriteConcern(WriteConcern.WMajority);
    internal static BsonDocument EncodeBooking(BookingRow b)=>new(){{"_id",b.Id},{"trip",b.Trip},{"passenger",b.Passenger},{"status",b.Status},{"payload",JsonSerializer.Serialize(b,JsonOptions)}};
    internal static BookingRow DecodeBooking(BsonDocument row)
    {
        var b=JsonSerializer.Deserialize<BookingRow>(row["payload"].AsString,JsonOptions)??throw new InvalidOperationException("Invalid booking.");
        if(b.Id!=row["_id"].AsString||b.Trip!=row["trip"].AsString||b.Passenger!=row["passenger"].AsString||b.Status!=row["status"].AsString||b.Status is not ("CONFIRMED" or "CANCELLED")||b.Seats is <1 or >4||b.AcceptedConditions.Seats!=b.Seats||(b.Status=="CONFIRMED")!=(b.CancelledAtUtc is null)) throw new InvalidOperationException("Inconsistent booking.");
        return b;
    }
    internal static object PassengerView(BookingRow b)=>new{bookingId=b.Id,tripInstanceId=b.Trip,seats=b.Seats,status=b.Status,createdAtUtc=b.CreatedAtUtc,cancelledAtUtc=b.CancelledAtUtc,acceptedConditions=b.AcceptedConditions};
    private object DriverView(BookingRow b)
    {
        if (b.Status == "CONFIRMED" && !policy.IsActive(b.Passenger))
            throw new PublicationRuleException("TEMPORARILY_UNAVAILABLE", 503);
        return ProjectDriverBooking(b);
    }

    internal static object ProjectDriverBooking(BookingRow b)
    {
        var fields=new Dictionary<string,object?>{{"bookingId",b.Id},{"tripInstanceId",b.Trip},{"seats",b.Seats},{"status",b.Status},{"createdAtUtc",b.CreatedAtUtc},{"cancelledAtUtc",b.CancelledAtUtc}};
        if(b.Status=="CONFIRMED")
        {
            fields["passengerId"]=b.Passenger;fields["pickupPointId"]=b.AcceptedConditions.PickupPoint.PickupPointId;
        }
        return fields;
    }
    private static CandidateBookingRequest ParseBooking(byte[] body)
    {
        using var doc=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=4});var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Count()!=3||!root.TryGetProperty("seats",out var seats)||seats.ValueKind!=JsonValueKind.Number||!seats.TryGetInt32(out var n)||n is <1 or >4||!root.TryGetProperty("pickupPointId",out var p)||p.ValueKind!=JsonValueKind.String||!TripScheduleRules.ValidId(p.GetString())||!root.TryGetProperty("acceptedConditionsVersion",out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetInt64(out var version)||version<1||version>MaxVersion) throw new ArgumentException();
        return new(n,p.GetString()!,version);
    }
    private async Task<TripRow> FindTrip(string id,IClientSessionHandle? session,CancellationToken ct)
    {
        var f=new BsonDocument("_id",id);var row=session is null?await Trips.Find(f).FirstOrDefaultAsync(ct):await Trips.Find(session,f).FirstOrDefaultAsync(ct);
        return row is null?throw new PublicationRuleException("NOT_FOUND",404):Decode(row);
    }
    private async Task<BookingRow[]> ActiveBookings(TripRow trip,IClientSessionHandle s,CancellationToken ct)
    {
        var rows=await Bookings.Find(s,new BsonDocument{{"trip",trip.Id},{"status","CONFIRMED"}}).Limit(5).ToListAsync(ct);
        var active=rows.Select(DecodeBooking).ToArray();
        if(active.Length>4||active.Sum(b=>b.Seats)!=trip.Occupied||active.Select(b=>b.Passenger).Distinct().Count()!=active.Length) throw new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED",409);
        return active;
    }
    private BookingTripFacts Facts(TripRow t)=>new(t.Id,t.Owner,t.Status=="SCHEDULED",t.Departure,t.Capacity,t.Occupied,true,policy.IsActive(t.Owner)&&tripAuthority.Vehicle(t.Owner,t.VehicleId) is not null,t.ConditionsVersion,t.Price.AmountMinor,t.Pickups.Select(p=>p.PickupPointId).ToArray());
    private static void RequireBookingDecision(CandidateReservationDecision d)
    {
        if(d==CandidateReservationDecision.Allowed)return;
        throw d switch {
            CandidateReservationDecision.InvalidRequest or CandidateReservationDecision.UnknownPickupPoint=>new PublicationRuleException("INVALID_REQUEST",400),
            CandidateReservationDecision.NotFound=>new PublicationRuleException("NOT_FOUND",404),
            CandidateReservationDecision.NotEligible=>new PublicationRuleException("FORBIDDEN",403),
            CandidateReservationDecision.ConditionsChanged=>new PublicationRuleException("CONDITIONS_CHANGED",409),
            CandidateReservationDecision.DuplicateActiveBooking=>new PublicationRuleException("DUPLICATE_ACTIVE_BOOKING",409),
            CandidateReservationDecision.InsufficientSeats=>new PublicationRuleException("INSUFFICIENT_SEATS",409),
            CandidateReservationDecision.BookingClosed=>new PublicationRuleException("BOOKING_CLOSED",409),
            CandidateReservationDecision.HistoricalCapacityUnresolved=>new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED",409),
            CandidateReservationDecision.AlreadyCancelled=>new PublicationRuleException("CANCELLATION_NOT_ALLOWED",409),
            _=>new PublicationRuleException("TRIP_NOT_BOOKABLE",409)};
    }
    private async Task<object> ReserveBooking(string actor,string resource,CandidateBookingRequest request,IClientSessionHandle s,CancellationToken ct)
    {
        var t=await FindTrip(resource,s,ct);await Publication(actor,t.Publication,s,ct);
        if(t.Owner!=actor&&t.Status is ("PREPARED" or "DISCARDED"))throw new PublicationRuleException("NOT_FOUND",404);
        var active=await ActiveBookings(t,s,ct);var now=clock.GetUtcNow();
        var plan=BookingRules.PlanReserve(actor,policy.IsActive(actor),Facts(t),request,active.Any(b=>b.Passenger==actor),now);RequireBookingDecision(plan.Decision);
        if(t.Version>=MaxVersion)throw new PublicationRuleException("VERSION_CONFLICT",409);
        var price=plan.PriceSnapshot!;var pickup=t.Pickups.Single(p=>p.PickupPointId==request.PickupPointId);
        var b=new BookingRow(Guid.NewGuid().ToString("N"),t.Id,actor,request.Seats,"CONFIRMED",now.UtcDateTime,null,
            new(t.ConditionsVersion,t.Departure.UtcDateTime,t.Origin,t.Destination,pickup,t.Price,new(price.TotalMinor,"MXN"),request.Seats,new(t.DriverPublicId,t.DriverName),t.Vehicle,now.UtcDateTime));
        // The trip CAS serializes all capacity mutations. No business rejection after the first write.
        await Replace(t,t with{Occupied=t.Occupied+request.Seats,Version=t.Version+1},s,ct);
        await Bookings.InsertOneAsync(s,EncodeBooking(b),cancellationToken:ct);
        return PassengerView(b);
    }
    private async Task MarkCancelled(BookingRow b,DateTimeOffset now,string reason,IClientSessionHandle s,CancellationToken ct)
    {
        var filter=new BsonDocument{{"_id",b.Id},{"passenger",b.Passenger},{"status","CONFIRMED"},{"payload",JsonSerializer.Serialize(b,JsonOptions)}};
        var changed=b with{Status="CANCELLED",CancelledAtUtc=now.UtcDateTime};
        var result=await Bookings.ReplaceOneAsync(s,filter,EncodeBooking(changed),cancellationToken:ct);
        if(!result.IsAcknowledged||result.MatchedCount!=1)throw new InvalidOperationException("Booking CAS failed.");
        await BookingEvents.InsertOneAsync(s,new BsonDocument{{"_id",b.Id+":cancelled"},{"booking",b.Id},{"trip",b.Trip},{"reason",reason},{"at",now.ToUnixTimeSeconds()}},cancellationToken:ct);
    }
    private async Task<object?> CancelBookingCore(string actor,string resource,IClientSessionHandle s,CancellationToken ct)
    {
        var row=await Bookings.Find(s,new BsonDocument{{"_id",resource},{"passenger",actor}}).FirstOrDefaultAsync(ct)??throw new PublicationRuleException("NOT_FOUND",404);
        var b=DecodeBooking(row);var t=await FindTrip(b.Trip,s,ct);await ActiveBookings(t,s,ct);var now=clock.GetUtcNow();
        var plan=BookingRules.PlanCancel(actor,policy.IsActive(actor),Facts(t),new(b.Id,b.Trip,b.Passenger,b.Status=="CONFIRMED"?CandidateBookingState.Confirmed:CandidateBookingState.Cancelled,b.Seats),now);
        RequireBookingDecision(plan.Decision);if(t.Version>=MaxVersion)throw new PublicationRuleException("VERSION_CONFLICT",409);
        await Replace(t,t with{Occupied=t.Occupied-plan.RestoreSeats,Version=t.Version+1},s,ct);await MarkCancelled(b,now,"PASSENGER_CANCELLED",s,ct);return null;
    }
    [HttpPost("api/v1/trips/{tripInstanceId}/bookings")]
    public Task<IActionResult> Reserve(string tripInstanceId,CancellationToken ct)=>Mutate("CREATE_BOOKING",tripInstanceId,ct);
    [HttpPost("api/v1/bookings/{bookingId}/cancel")]
    public Task<IActionResult> CancelBooking(string bookingId,CancellationToken ct)=>Mutate("CANCEL_BOOKING",bookingId,ct);
    [HttpGet("api/v1/bookings/me")]
    public Task<IActionResult> MyBookings(int page=1,int pageSize=20,CancellationToken ct=default)=>Read(actor=>BookingPage(new BsonDocument("passenger",actor),false,page,pageSize,ct));
    [HttpGet("api/v1/trips/{tripInstanceId}/bookings")]
    public Task<IActionResult> DriverBookings(string tripInstanceId,int page=1,int pageSize=20,CancellationToken ct=default)=>Read(async actor=>
    {
        if(!TripScheduleRules.ValidId(tripInstanceId))throw new PublicationRuleException("INVALID_REQUEST",400);
        var t=await FindTrip(tripInstanceId,null,ct);if(t.Owner!=actor)throw new PublicationRuleException("NOT_FOUND",404);
        return await BookingPage(new BsonDocument("trip",tripInstanceId),true,page,pageSize,ct);
    });
    private async Task<object> BookingPage(BsonDocument filter,bool driver,int page,int pageSize,CancellationToken ct)
    {
        if(page<1||pageSize is <1 or >100)throw new PublicationRuleException("INVALID_REQUEST",400);
        var rows=await Bookings.Find(filter).Limit(1001).ToListAsync(ct);if(rows.Count>1000)throw new InvalidOperationException("Bounded booking snapshot exceeded.");
        var sorted=rows.Select(DecodeBooking).OrderByDescending(b=>b.CreatedAtUtc).ThenBy(b=>b.Id,StringComparer.Ordinal).ToArray();var skip=(long)(page-1)*pageSize;
        var items=skip>=sorted.Length?Array.Empty<object>():sorted.Skip((int)skip).Take(pageSize).Select(b=>driver?DriverView(b):PassengerView(b)).ToArray();
        return new{items,page,pageSize,total=sorted.Length,totalPages=(sorted.Length+pageSize-1)/pageSize};
    }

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
        if(outcome.Status==204)return NoContent();
        return new ContentResult { StatusCode = outcome.Status, ContentType = "application/json", Content = outcome.Payload };
    }
    private async Task<IActionResult> Mutate(string operation, string? resource, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!environment.IsEnvironment("Testing")) return Error(503, "TEMPORARILY_UNAVAILABLE");
        var actor = Actor(); if (actor is null) return Error(401, "UNAUTHENTICATED");
        if (!policy.TryConsume(actor, clock.GetUtcNow())) return Error(429, "RATE_LIMITED");
        if (Request.Query.Count != 0 || (operation!="CANCEL_BOOKING" && !string.Equals(Request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase)))
            return Error(400, "INVALID_REQUEST");
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var keys) || keys.Count != 1 || keys[0] is not { Length: >= 32 and <= 2048 } credential)
            return Error(400, "INVALID_IDEMPOTENCY_KEY");
        if (Request.ContentLength > 65536) return Error(400, "LIMIT_EXCEEDED");
        byte[]? body; TripInput? input=null; ChangeInput? change=null; CandidateBookingRequest? bookingInput=null; CommandBinding binding;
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
            if(operation=="CANCEL_BOOKING") { if(body.Length!=0)return Error(400,"INVALID_REQUEST"); body=null; }
            else { _ = StrictUtf8.GetString(body); if(operation=="CREATE_TRIP")input=Parse(body);else if(operation=="CREATE_BOOKING")bookingInput=ParseBooking(body);else change=ParseChange(operation,body); }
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
            if(input?.ReplacesTripInstanceId is { } originalId && await Trips.Find(new BsonDocument{{"_id",originalId},{"owner",actor}}).FirstOrDefaultAsync(ct) is null) return Error(404,"NOT_FOUND");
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
                    object? view = operation switch { "CREATE_BOOKING"=>await ReserveBooking(actor,resource!,bookingInput!,s,token), "CANCEL_BOOKING"=>await CancelBookingCore(actor,resource!,s,token), "CREATE_TRIP"=>await CreateTrip(actor,resource!,input!,s,token), _=>await ChangeTrip(actor,resource!,change!,s,token) };
                    value = new(operation=="CANCEL_BOOKING"?204:operation is ("CREATE_TRIP" or "CREATE_BOOKING")?201:200,view is null?null:JsonSerializer.Serialize(view,JsonOptions),null);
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
