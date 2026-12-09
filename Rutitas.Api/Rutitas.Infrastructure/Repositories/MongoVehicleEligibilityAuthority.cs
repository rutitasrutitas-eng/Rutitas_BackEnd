using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Domain.Vehicles;

namespace Rutitas.Infrastructure.Repositories;

// Candidate adapter for the pending persistent vehicle source. It reads a `vehicles`
// document shaped as { _id, ownerUserId, make, model, color, enabledPassengerSeats, status }.
// It does not create, update or self-approve vehicles; registration (E11) and review
// transitions remain unratified. Missing or malformed records are reported as not eligible.
public sealed class MongoVehicleEligibilityAuthority(IMongoDatabase database) : IVehicleEligibilityAuthority
{
    private readonly IMongoCollection<BsonDocument> vehicles = database
        .GetCollection<BsonDocument>("vehicles")
        .WithReadConcern(ReadConcern.Majority)
        .WithReadPreference(ReadPreference.Primary);

    public async Task<VehicleEligibilityResult> ResolveAsync(string driverId, string vehicleId,
        int requestedCapacity, CancellationToken cancellationToken = default)
    {
        if (!TripScheduleRules.ValidId(driverId) || !TripScheduleRules.ValidId(vehicleId))
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotFound, null);

        var row = await vehicles.Find(new BsonDocument("_id", vehicleId))
            .FirstOrDefaultAsync(cancellationToken);
        return VehicleEligibility.Evaluate(row is null ? null : Decode(row), driverId, requestedCapacity);
    }

    private static VehicleRecord? Decode(BsonDocument row)
    {
        var id = String(row, "_id");
        var owner = String(row, "ownerUserId");
        var make = String(row, "make");
        var model = String(row, "model");
        var color = String(row, "color");
        var status = String(row, "status");
        var seats = Int32(row, "enabledPassengerSeats");
        if (id is null || owner is null || make is null || model is null || color is null
            || status is null || seats is null)
            return null;
        return new VehicleRecord(id, owner, make, model, color, seats.Value, status);
    }

    private static string? String(BsonDocument row, string name) =>
        row.TryGetValue(name, out var value) && value.IsString ? value.AsString : null;

    private static int? Int32(BsonDocument row, string name)
    {
        if (!row.TryGetValue(name, out var value)) return null;
        if (value.IsInt32) return value.AsInt32;
        if (value.IsInt64 && value.AsInt64 is >= int.MinValue and <= int.MaxValue) return (int)value.AsInt64;
        return null;
    }
}
