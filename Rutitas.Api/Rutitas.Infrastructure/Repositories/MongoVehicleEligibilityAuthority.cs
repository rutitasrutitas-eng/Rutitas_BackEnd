using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Domain.Vehicles;

namespace Rutitas.Infrastructure.Repositories;

// Candidate persistent registry for drivers and vehicles. It is both the read authority
// used by trip creation and the write adapter for registration, revocation and the
// authorized accreditation surface. Accreditation is never inferred from a driver request.
// Documents live in `vehicles`:
// { _id, ownerUserId, make, model, color, declaredPassengerSeats, enabledPassengerSeats,
//   status, createdAtUtc, updatedAtUtc, reviewedBy, reviewedAtUtc, reviewNote,
//   revokedAtUtc, version }
public sealed class MongoVehicleEligibilityAuthority(IMongoDatabase database)
    : IVehicleEligibilityAuthority, IVehicleRegistry
{
    private readonly IMongoCollection<BsonDocument> vehicles = database
        .GetCollection<BsonDocument>("vehicles")
        .WithReadConcern(ReadConcern.Majority)
        .WithReadPreference(ReadPreference.Primary)
        .WithWriteConcern(WriteConcern.WMajority);

    public async Task<VehicleEligibilityResult> ResolveAsync(string driverId, string vehicleId,
        int requestedCapacity, CancellationToken cancellationToken = default)
    {
        if (!TripScheduleRules.ValidId(driverId) || !TripScheduleRules.ValidId(vehicleId))
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotFound, null);

        var row = await vehicles.Find(IdFilter(vehicleId)).FirstOrDefaultAsync(cancellationToken);
        return VehicleEligibility.Evaluate(row is null ? null : Decode(row), driverId, requestedCapacity);
    }

    public async Task<VehicleRecord?> FindOwnedAsync(string ownerId, string vehicleId,
        CancellationToken cancellationToken = default)
    {
        if (!TripScheduleRules.ValidId(ownerId) || !TripScheduleRules.ValidId(vehicleId))
            return null;
        var row = await vehicles.Find(OwnedFilter(ownerId, vehicleId)).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : Decode(row);
    }

    public async Task<IReadOnlyList<VehicleRecord>> ListOwnedAsync(string ownerId, bool eligibleOnly,
        CancellationToken cancellationToken = default)
    {
        if (!TripScheduleRules.ValidId(ownerId)) return Array.Empty<VehicleRecord>();
        var filter = Builders<BsonDocument>.Filter.Eq("ownerUserId", ownerId);
        if (eligibleOnly)
            filter &= Builders<BsonDocument>.Filter.Eq("status", VehicleStates.Verified);
        var rows = await vehicles.Find(filter)
            .Sort(Builders<BsonDocument>.Sort.Ascending("createdAtUtc").Ascending("_id"))
            .Limit(100)
            .ToListAsync(cancellationToken);
        return rows.Select(Decode).ToArray();
    }

    public async Task<VehicleRecord> RegisterAsync(string ownerId, string make, string model,
        string color, int declaredPassengerSeats, DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (!TripScheduleRules.ValidId(ownerId)
            || !VehicleRegistryRules.ValidPublicFields(make, model, color)
            || !VehicleRegistryRules.ValidDeclaredSeats(declaredPassengerSeats))
            throw new ArgumentException("Invalid vehicle registration.");

        var id = Guid.NewGuid().ToString("N");
        var row = new BsonDocument
        {
            { "_id", id },
            { "ownerUserId", ownerId },
            { "make", make },
            { "model", model },
            { "color", color },
            { "declaredPassengerSeats", declaredPassengerSeats },
            { "enabledPassengerSeats", 0 },
            { "status", VehicleStates.PendingReview },
            { "createdAtUtc", now.UtcDateTime },
            { "updatedAtUtc", now.UtcDateTime },
            { "reviewedBy", BsonNull.Value },
            { "reviewedAtUtc", BsonNull.Value },
            { "reviewNote", BsonNull.Value },
            { "revokedAtUtc", BsonNull.Value },
            { "version", 1L }
        };
        await vehicles.InsertOneAsync(row, cancellationToken: cancellationToken);
        return Decode(row);
    }

    public async Task<VehicleWriteResult> UpdateAsync(string ownerId, string vehicleId,
        long expectedVersion, string? make, string? model, string? color,
        int? declaredPassengerSeats, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var current = await FindOwnedAsync(ownerId, vehicleId, cancellationToken);
        if (current is null)
            return new VehicleWriteResult(VehicleWriteDecision.NotFound, null);
        if (current.Version != expectedVersion)
            return new VehicleWriteResult(VehicleWriteDecision.VersionConflict, current);
        if (!VehicleRegistryRules.Editable(current.Status))
            return new VehicleWriteResult(VehicleWriteDecision.NotEditable, current);

        var updatedMake = make ?? current.Make;
        var updatedModel = model ?? current.Model;
        var updatedColor = color ?? current.Color;
        var updatedDeclared = declaredPassengerSeats ?? current.DeclaredPassengerSeats;
        if (!VehicleRegistryRules.ValidPublicFields(updatedMake, updatedModel, updatedColor)
            || !VehicleRegistryRules.ValidDeclaredSeats(updatedDeclared))
            return new VehicleWriteResult(VehicleWriteDecision.InvalidFields, current);
        if (current.EnabledPassengerSeats > 0 && updatedDeclared < current.EnabledPassengerSeats)
            return new VehicleWriteResult(VehicleWriteDecision.InvalidSeats, current);

        var filter = new BsonDocument
        {
            { "_id", vehicleId },
            { "ownerUserId", ownerId },
            { "version", expectedVersion },
            { "status", new BsonDocument("$in", new BsonArray
                { VehicleStates.PendingReview, VehicleStates.Rejected }) }
        };
        var update = new BsonDocument
        {
            { "$set", new BsonDocument
                {
                    { "make", updatedMake },
                    { "model", updatedModel },
                    { "color", updatedColor },
                    { "declaredPassengerSeats", updatedDeclared },
                    { "status", VehicleStates.PendingReview },
                    { "updatedAtUtc", now.UtcDateTime },
                    { "reviewedBy", BsonNull.Value },
                    { "reviewedAtUtc", BsonNull.Value },
                    { "reviewNote", BsonNull.Value }
                } },
            { "$inc", new BsonDocument("version", 1L) }
        };
        var row = await vehicles.FindOneAndUpdateAsync(filter, update,
            new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After },
            cancellationToken);
        return row is null
            ? await ClassifyUpdateFailureAsync(ownerId, vehicleId, expectedVersion, cancellationToken)
            : new VehicleWriteResult(VehicleWriteDecision.Ok, Decode(row));
    }

    public async Task<VehicleWriteResult> RevokeAsync(string ownerId, string vehicleId,
        DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var current = await FindOwnedAsync(ownerId, vehicleId, cancellationToken);
        if (current is null)
            return new VehicleWriteResult(VehicleWriteDecision.NotFound, null);
        if (current.Status == VehicleStates.Inactive)
            return new VehicleWriteResult(VehicleWriteDecision.Ok, current);

        var filter = new BsonDocument
        {
            { "_id", vehicleId },
            { "ownerUserId", ownerId },
            { "status", new BsonDocument("$ne", VehicleStates.Inactive) }
        };
        var update = new BsonDocument
        {
            { "$set", new BsonDocument
                {
                    { "status", VehicleStates.Inactive },
                    { "revokedAtUtc", now.UtcDateTime },
                    { "updatedAtUtc", now.UtcDateTime }
                } },
            { "$inc", new BsonDocument("version", 1L) }
        };
        var row = await vehicles.FindOneAndUpdateAsync(filter, update,
            new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After },
            cancellationToken);
        if (row is not null)
            return new VehicleWriteResult(VehicleWriteDecision.Ok, Decode(row));

        var after = await FindOwnedAsync(ownerId, vehicleId, cancellationToken);
        return after is null
            ? new VehicleWriteResult(VehicleWriteDecision.NotFound, null)
            : after.Status == VehicleStates.Inactive
                ? new VehicleWriteResult(VehicleWriteDecision.Ok, after)
                : new VehicleWriteResult(VehicleWriteDecision.VersionConflict, after);
    }

    public async Task<(IReadOnlyList<VehicleRecord> Items, long Total)> ListForReviewAsync(
        string? status, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var builder = Builders<BsonDocument>.Filter;
        var filter = status is null
            ? builder.Empty
            : builder.Eq("status", status);
        var total = await vehicles.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var rows = await vehicles.Find(filter)
            .Sort(Builders<BsonDocument>.Sort.Descending("createdAtUtc").Ascending("_id"))
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);
        return (rows.Select(Decode).ToArray(), total);
    }

    public async Task<VehicleWriteResult> AccreditAsync(string reviewerId, string vehicleId,
        long expectedVersion, string status, int? enabledPassengerSeats, string? reviewNote,
        DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (!TripScheduleRules.ValidId(reviewerId) || !TripScheduleRules.ValidId(vehicleId))
            return new VehicleWriteResult(VehicleWriteDecision.NotFound, null);

        var row = await vehicles.Find(IdFilter(vehicleId)).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
            return new VehicleWriteResult(VehicleWriteDecision.NotFound, null);
        var current = Decode(row);
        if (current.Version != expectedVersion)
            return new VehicleWriteResult(VehicleWriteDecision.VersionConflict, current);
        if (!VehicleRegistryRules.CanAccredit(current.Status, status))
            return new VehicleWriteResult(VehicleWriteDecision.NotEditable, current);

        var enabled = status == VehicleStates.Verified
            ? enabledPassengerSeats ?? 0
            : current.EnabledPassengerSeats;
        if (status == VehicleStates.Verified
            && !VehicleRegistryRules.ValidEnabledSeats(current.DeclaredPassengerSeats, enabled))
            return new VehicleWriteResult(VehicleWriteDecision.InvalidSeats, current);
        if (reviewNote is not null && reviewNote.Length > VehicleRegistryRules.MaxReviewNoteLength)
            return new VehicleWriteResult(VehicleWriteDecision.InvalidFields, current);

        var fields = new BsonDocument
        {
            { "status", status },
            { "enabledPassengerSeats", status == VehicleStates.Verified ? enabled : 0 },
            { "reviewedBy", reviewerId },
            { "reviewedAtUtc", now.UtcDateTime },
            { "reviewNote", reviewNote is null ? BsonNull.Value : reviewNote },
            { "updatedAtUtc", now.UtcDateTime }
        };
        if (status == VehicleStates.Inactive)
            fields["revokedAtUtc"] = now.UtcDateTime;

        var updated = await vehicles.FindOneAndUpdateAsync(
            new BsonDocument { { "_id", vehicleId }, { "version", expectedVersion } },
            new BsonDocument { { "$set", fields }, { "$inc", new BsonDocument("version", 1L) } },
            new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After },
            cancellationToken);
        if (updated is not null)
            return new VehicleWriteResult(VehicleWriteDecision.Ok, Decode(updated));

        var after = await vehicles.Find(IdFilter(vehicleId)).FirstOrDefaultAsync(cancellationToken);
        return after is null
            ? new VehicleWriteResult(VehicleWriteDecision.NotFound, null)
            : new VehicleWriteResult(VehicleWriteDecision.VersionConflict, Decode(after));
    }

    private async Task<VehicleWriteResult> ClassifyUpdateFailureAsync(string ownerId, string vehicleId,
        long expectedVersion, CancellationToken cancellationToken)
    {
        var current = await FindOwnedAsync(ownerId, vehicleId, cancellationToken);
        if (current is null)
            return new VehicleWriteResult(VehicleWriteDecision.NotFound, null);
        return current.Version != expectedVersion
            ? new VehicleWriteResult(VehicleWriteDecision.VersionConflict, current)
            : new VehicleWriteResult(VehicleWriteDecision.NotEditable, current);
    }

    private static BsonDocument IdFilter(string id) => new("_id", id);

    private static BsonDocument OwnedFilter(string ownerId, string vehicleId) =>
        new() { { "_id", vehicleId }, { "ownerUserId", ownerId } };

    private static VehicleRecord Decode(BsonDocument row) => new(
        String(row, "_id") ?? string.Empty,
        String(row, "ownerUserId") ?? string.Empty,
        String(row, "make") ?? string.Empty,
        String(row, "model") ?? string.Empty,
        String(row, "color") ?? string.Empty,
        Int32(row, "enabledPassengerSeats") ?? 0,
        String(row, "status") ?? VehicleStates.PendingReview,
        Int32(row, "declaredPassengerSeats") ?? 0,
        Int64(row, "version") ?? 1);

    private static string? String(BsonDocument row, string name) =>
        row.TryGetValue(name, out var value) && value.IsString ? value.AsString : null;

    private static int? Int32(BsonDocument row, string name)
    {
        if (!row.TryGetValue(name, out var value)) return null;
        if (value.IsInt32) return value.AsInt32;
        if (value.IsInt64 && value.AsInt64 is >= int.MinValue and <= int.MaxValue) return (int)value.AsInt64;
        return null;
    }

    private static long? Int64(BsonDocument row, string name)
    {
        if (!row.TryGetValue(name, out var value)) return null;
        if (value.IsInt64) return value.AsInt64;
        if (value.IsInt32) return value.AsInt32;
        return null;
    }
}
