using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Api.Controllers;
using Rutitas.Domain.RecurringTrips;

namespace Rutitas.Api.Services;

internal sealed record TripCreationReceipt(string TripInstanceId, bool Replayed, string? ResultPayload);

// Candidate product persistence for CREATE_TRIP. The document keeps the index fields the
// product read model already requires (owner, vehicleId, publication, departure, status,
// serviceDate) plus the serialized projection in `payload`. Idempotency uses a terminal
// receipt bound to the account, environment, intent and canonical body fingerprint.
public sealed class MongoRecurringTripWriteStore(IMongoDatabase database)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IMongoCollection<BsonDocument> trips = database
        .GetCollection<BsonDocument>("recurringTrips")
        .WithReadConcern(ReadConcern.Majority)
        .WithReadPreference(ReadPreference.Primary);
    private readonly IMongoCollection<BsonDocument> receipts = database
        .GetCollection<BsonDocument>("recurringTripCreationReceipts")
        .WithReadPreference(ReadPreference.Primary);
    private readonly IMongoCollection<BsonDocument> guards = database
        .GetCollection<BsonDocument>("recurringTripGuards")
        .WithReadPreference(ReadPreference.Primary)
        .WithWriteConcern(WriteConcern.WMajority);

    internal async Task<TripCreationReceipt?> FindCreationReceiptInTransactionAsync(IClientSessionHandle session,
        Guid intentId, CommandBinding binding, DateTimeOffset now, CancellationToken ct)
    {
        RequireSession(session);
        if (intentId == Guid.Empty || !CandidateKeyRules.ValidBinding(binding) || binding.Operation != "CREATE_TRIP")
            throw new ArgumentException("Invalid trip creation binding.");
        var receipt = await receipts.Find(session, ReceiptFilter(binding, intentId)).FirstOrDefaultAsync(ct);
        return ReplayOrValidate(receipt, binding, now);
    }

    internal async Task<TripCreationReceipt> RecordCreationInTransactionAsync(IClientSessionHandle session,
        Guid intentId, CommandBinding binding, FunctionalTripsController.TripRow trip, DateTimeOffset now,
        CancellationToken ct)
    {
        RequireSession(session);
        if (intentId == Guid.Empty || !CandidateKeyRules.ValidBinding(binding) || binding.Operation != "CREATE_TRIP"
            || binding.ResourceId != trip.Publication || trip.Owner != binding.Account
            || trip.Status is not ("SCHEDULED" or "PREPARED") || trip.Version != 1 || trip.Occupied != 0
            || (trip.Status == "PREPARED") != (trip.Replaces is not null && trip.PreparedAt is not null)
            || (trip.Status == "SCHEDULED" && (trip.Replaces is not null || trip.PreparedAt is not null)))
            throw new ArgumentException("Invalid trip creation binding.");

        var replay = await FindCreationReceiptInTransactionAsync(session, intentId, binding, now, ct);
        if (replay is not null) return replay;

        var bookingReason = trip.Status == "SCHEDULED"
            ? CandidateBookingReason.None
            : CandidateBookingReason.BookingClosed;
        var resultPayload = JsonSerializer.Serialize(
            FunctionalTripsController.ProjectTrip(trip, trip.Owner, bookingReason), Json);
        await trips.InsertOneAsync(session, Encode(trip), cancellationToken: ct);
        await receipts.InsertOneAsync(session, new BsonDocument
        {
            { "_id", ReceiptId(binding, intentId) },
            { "fingerprint", binding.Fingerprint },
            { "tripInstanceId", trip.Id },
            { "publicationId", trip.Publication },
            { "resultPayload", resultPayload },
            { "terminalAtUtc", now.UtcDateTime }
        }, cancellationToken: ct);
        return new TripCreationReceipt(trip.Id, false, resultPayload);
    }

    // Two transactions that touch the same driver or vehicle guard serialize instead of
    // both accepting an overlapping departure. Upsert keeps the guard usable before any
    // administrative seed exists.
    internal async Task LockGuardsInTransactionAsync(IClientSessionHandle session, string ownerId,
        string vehicleId, CancellationToken ct)
        => await LockGuardsInTransactionAsync(session, ownerId, [vehicleId], ct);

    internal async Task LockGuardsInTransactionAsync(IClientSessionHandle session, string ownerId,
        IEnumerable<string> vehicleIds, CancellationToken ct)
    {
        RequireSession(session);
        var ids = vehicleIds.Select(id => "vehicle:" + id).Append("driver:" + ownerId)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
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

    internal async Task<FunctionalTripsController.TripRow?> FindOwnedTripAsync(string ownerId, string tripId,
        CancellationToken ct)
    {
        var row = await trips.Find(new BsonDocument { { "_id", tripId }, { "owner", ownerId } })
            .FirstOrDefaultAsync(ct);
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

    private static TripCreationReceipt? ReplayOrValidate(BsonDocument? receipt, CommandBinding binding,
        DateTimeOffset now)
    {
        if (receipt is null) return null;
        if (receipt["fingerprint"].AsString != binding.Fingerprint)
            throw new PublicationRuleException("IDEMPOTENCY_KEY_REUSED", 409);
        var terminalAt = receipt["terminalAtUtc"].AsBsonDateTime.ToUniversalTime();
        if (terminalAt > now.UtcDateTime)
            throw new InvalidOperationException("Trip receipt is in the future.");
        if (now.UtcDateTime - terminalAt >= TimeSpan.FromDays(7))
            throw new PublicationRuleException("IDEMPOTENCY_RESULT_UNAVAILABLE", 409);
        var resultPayload = receipt.TryGetValue("resultPayload", out var payload)
            && payload.IsString ? payload.AsString : null;
        return new TripCreationReceipt(receipt["tripInstanceId"].AsString, true, resultPayload);
    }

    private static BsonDocument Encode(FunctionalTripsController.TripRow trip) => new()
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

    private static string ReceiptId(CommandBinding binding, Guid intentId) =>
        $"{binding.Account}:{binding.Environment}:{intentId:D}";

    private static BsonDocument ReceiptFilter(CommandBinding binding, Guid intentId) =>
        new("_id", ReceiptId(binding, intentId));

    private void RequireSession(IClientSessionHandle session)
    {
        if (!session.IsInTransaction || !ReferenceEquals(session.Client, database.Client))
            throw new InvalidOperationException("A transaction on the trip database is required.");
    }
}
