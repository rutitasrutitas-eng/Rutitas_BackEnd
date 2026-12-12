using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Api.Controllers;

namespace Rutitas.Api.Services;

internal sealed record RecurringMutationReceipt(int Status, string? Payload, string? Code,
    bool Replayed);

// Candidate product persistence for UPDATE_TRIP, CANCEL_TRIP, CREATE_BOOKING and
// CANCEL_BOOKING. Trips and bookings share the same document shape the product read model
// already decodes, so enabling these writes does not change the read contract. A terminal
// receipt binds account, environment, intent and canonical fingerprint; a replay returns
// the stored result without executing the mutation again.
public sealed class MongoRecurringMutationStore(IMongoDatabase database)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> Operations = new(StringComparer.Ordinal)
    {
        "UPDATE_TRIP", "CANCEL_TRIP", "CREATE_BOOKING", "CANCEL_BOOKING"
    };

    private readonly IMongoCollection<BsonDocument> trips = database
        .GetCollection<BsonDocument>("recurringTrips")
        .WithReadConcern(ReadConcern.Majority)
        .WithReadPreference(ReadPreference.Primary);
    private readonly IMongoCollection<BsonDocument> bookings = database
        .GetCollection<BsonDocument>("recurringBookings")
        .WithReadConcern(ReadConcern.Majority)
        .WithReadPreference(ReadPreference.Primary);
    private readonly IMongoCollection<BsonDocument> bookingEvents = database
        .GetCollection<BsonDocument>("recurringBookingEvents")
        .WithWriteConcern(WriteConcern.WMajority);
    private readonly IMongoCollection<BsonDocument> receipts = database
        .GetCollection<BsonDocument>("recurringWriteReceipts")
        .WithReadPreference(ReadPreference.Primary);
    private readonly IMongoCollection<BsonDocument> guards = database
        .GetCollection<BsonDocument>("recurringTripGuards")
        .WithReadPreference(ReadPreference.Primary)
        .WithWriteConcern(WriteConcern.WMajority);

    internal async Task<RecurringMutationReceipt?> FindReceiptInTransactionAsync(
        IClientSessionHandle session, Guid intentId, CommandBinding binding, DateTimeOffset now,
        CancellationToken ct)
    {
        RequireSession(session);
        ValidateBinding(intentId, binding);
        var row = await receipts.Find(session, new BsonDocument("_id", ReceiptId(binding, intentId)))
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;

        var resource = row["resource"].IsBsonNull ? null : row["resource"].AsString;
        if (row["operation"].AsString != binding.Operation || resource != binding.ResourceId
            || row["fingerprint"].AsString != binding.Fingerprint)
            throw new PublicationRuleException("IDEMPOTENCY_KEY_REUSED", 409);

        var terminalAt = row["terminalAtUtc"].AsBsonDateTime.ToUniversalTime();
        if (terminalAt > now.UtcDateTime)
            throw new InvalidOperationException("Recurring receipt is in the future.");
        if (now.UtcDateTime - terminalAt >= TimeSpan.FromDays(7))
            throw new PublicationRuleException("IDEMPOTENCY_RESULT_UNAVAILABLE", 409);

        return new RecurringMutationReceipt(row["status"].AsInt32,
            row["payload"].IsBsonNull ? null : row["payload"].AsString,
            row["code"].IsBsonNull ? null : row["code"].AsString, true);
    }

    internal async Task RecordResultInTransactionAsync(IClientSessionHandle session, Guid intentId,
        CommandBinding binding, int status, string? payload, string? code, DateTimeOffset now,
        CancellationToken ct)
    {
        RequireSession(session);
        ValidateBinding(intentId, binding);
        var existing = await receipts.Find(session, new BsonDocument("_id", ReceiptId(binding, intentId)))
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
            throw new InvalidOperationException("A terminal receipt already exists.");
        await receipts.InsertOneAsync(session, new BsonDocument
        {
            { "_id", ReceiptId(binding, intentId) },
            { "operation", binding.Operation },
            { "resource", ResourceValue(binding.ResourceId) },
            { "fingerprint", binding.Fingerprint },
            { "status", status },
            { "payload", payload is null ? BsonNull.Value : new BsonString(payload) },
            { "code", code is null ? BsonNull.Value : new BsonString(code) },
            { "terminalAtUtc", now.UtcDateTime }
        }, cancellationToken: ct);
    }

    internal async Task<FunctionalTripsController.TripRow?> FindTripInTransactionAsync(
        IClientSessionHandle session, string tripId, CancellationToken ct)
    {
        RequireSession(session);
        var row = await trips.Find(session, new BsonDocument("_id", tripId)).FirstOrDefaultAsync(ct);
        return row is null ? null : FunctionalTripsController.Decode(row);
    }

    internal async Task<FunctionalTripsController.TripRow?> FindOwnedTripInTransactionAsync(
        IClientSessionHandle session, string ownerId, string tripId, CancellationToken ct)
    {
        RequireSession(session);
        var row = await trips.Find(session, new BsonDocument { { "_id", tripId }, { "owner", ownerId } })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : FunctionalTripsController.Decode(row);
    }

    internal async Task LockGuardsInTransactionAsync(IClientSessionHandle session, string ownerId,
        IEnumerable<string> vehicleIds, CancellationToken ct)
    {
        RequireSession(session);
        var ids = vehicleIds.Select(id => "vehicle:" + id)
            .Append("driver:" + ownerId)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            await guards.UpdateOneAsync(session, new BsonDocument("_id", id),
                new BsonDocument("$inc", new BsonDocument("revision", 1L)),
                new UpdateOptions { IsUpsert = true }, ct);
        }
    }

    internal async Task<FunctionalTripsController.TripRow[]> FindPotentialConflictsInTransactionAsync(
        IClientSessionHandle session, string ownerId, string vehicleId, string publicationId,
        CancellationToken ct)
    {
        RequireSession(session);
        var filter = new BsonDocument("$or", new BsonArray
        {
            new BsonDocument("owner", ownerId),
            new BsonDocument("vehicleId", vehicleId),
            new BsonDocument("publication", publicationId)
        });
        var rows = await trips.Find(session, filter).Limit(1001).ToListAsync(ct);
        if (rows.Count > 1000) throw new InvalidOperationException("Bounded trip snapshot exceeded.");
        return rows.Select(FunctionalTripsController.Decode).ToArray();
    }

    internal async Task ReplaceTripInTransactionAsync(IClientSessionHandle session,
        FunctionalTripsController.TripRow current, FunctionalTripsController.TripRow changed,
        CancellationToken ct)
    {
        RequireSession(session);
        var filter = new BsonDocument
        {
            { "_id", current.Id },
            { "owner", current.Owner },
            { "payload", JsonSerializer.Serialize(current, Json) }
        };
        var result = await trips.ReplaceOneAsync(session, filter,
            EncodeTrip(changed), cancellationToken: ct);
        if (!result.IsAcknowledged || result.MatchedCount != 1)
            throw new InvalidOperationException("Trip compare-and-swap failed.");
    }

    internal async Task<FunctionalTripsController.BookingRow[]> FindActiveBookingsInTransactionAsync(
        IClientSessionHandle session, string tripId, CancellationToken ct)
    {
        RequireSession(session);
        var rows = await bookings.Find(session, new BsonDocument
        {
            { "trip", tripId },
            { "status", "CONFIRMED" }
        }).Limit(5).ToListAsync(ct);
        return rows.Select(FunctionalTripsController.DecodeBooking).ToArray();
    }

    internal async Task<FunctionalTripsController.BookingRow?> FindBookingForPassengerInTransactionAsync(
        IClientSessionHandle session, string bookingId, string passengerId, CancellationToken ct)
    {
        RequireSession(session);
        var row = await bookings.Find(session, new BsonDocument
        {
            { "_id", bookingId },
            { "passenger", passengerId }
        }).FirstOrDefaultAsync(ct);
        return row is null ? null : FunctionalTripsController.DecodeBooking(row);
    }

    internal async Task InsertBookingInTransactionAsync(IClientSessionHandle session,
        FunctionalTripsController.BookingRow booking, CancellationToken ct)
    {
        RequireSession(session);
        await bookings.InsertOneAsync(session, EncodeBooking(booking),
            cancellationToken: ct);
    }

    internal async Task MarkBookingCancelledInTransactionAsync(IClientSessionHandle session,
        FunctionalTripsController.BookingRow booking, DateTimeOffset now, string reason,
        CancellationToken ct)
    {
        RequireSession(session);
        var filter = new BsonDocument
        {
            { "_id", booking.Id },
            { "passenger", booking.Passenger },
            { "status", "CONFIRMED" },
            { "payload", JsonSerializer.Serialize(booking, Json) }
        };
        var changed = booking with { Status = "CANCELLED", CancelledAtUtc = now.UtcDateTime };
        var result = await bookings.ReplaceOneAsync(session, filter,
            EncodeBooking(changed), cancellationToken: ct);
        if (!result.IsAcknowledged || result.MatchedCount != 1)
            throw new InvalidOperationException("Booking compare-and-swap failed.");
        await bookingEvents.InsertOneAsync(session, new BsonDocument
        {
            { "_id", booking.Id + ":cancelled" },
            { "booking", booking.Id },
            { "trip", booking.Trip },
            { "reason", reason },
            { "at", now.ToUnixTimeSeconds() }
        }, cancellationToken: ct);
    }

    // Index fields the product read model requires; payload keeps the full projection.
    private static BsonDocument EncodeTrip(FunctionalTripsController.TripRow trip) => new()
    {
        { "_id", trip.Id },
        { "owner", trip.Owner },
        { "vehicleId", trip.VehicleId },
        { "publication", trip.Publication },
        { "departure", trip.Departure.ToUnixTimeSeconds() },
        { "status", trip.Status },
        { "serviceDate", trip.ServiceDate },
        { "payload", JsonSerializer.Serialize(trip, Json) }
    };

    private static BsonDocument EncodeBooking(FunctionalTripsController.BookingRow booking) => new()
    {
        { "_id", booking.Id },
        { "trip", booking.Trip },
        { "passenger", booking.Passenger },
        { "status", booking.Status },
        { "createdAtUtc", booking.CreatedAtUtc },
        { "payload", JsonSerializer.Serialize(booking, Json) }
    };

    private static void ValidateBinding(Guid intentId, CommandBinding binding)
    {
        if (intentId == Guid.Empty || !CandidateKeyRules.ValidBinding(binding)
            || !Operations.Contains(binding.Operation))
            throw new ArgumentException("Invalid recurring mutation binding.");
    }

    private static string ReceiptId(CommandBinding binding, Guid intentId) =>
        $"{binding.Account}:{binding.Environment}:{intentId:D}";

    private static BsonValue ResourceValue(string? resource) =>
        resource is null ? BsonNull.Value : new BsonString(resource);

    private void RequireSession(IClientSessionHandle session)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the recurring database is required.");
    }
}
