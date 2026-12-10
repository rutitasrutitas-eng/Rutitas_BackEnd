using MongoDB.Bson;
using MongoDB.Driver;

namespace Rutitas.Api.Services;

internal sealed record IdempotencyRecoveryReceipt(string? PublicationId, string? TripInstanceId,
    int? Status, string? Payload, string? Code, DateTimeOffset RecordedAtUtc);

// Read-only access to the terminal receipts that the seven recurring writes already record
// inside their transaction. Recovery only reads them: it cannot create, rewrite or purge a
// receipt, and it never touches trips, bookings or capacity.
public sealed class MongoIdempotencyRecoveryStore(IMongoDatabase database)
{
    private readonly IMongoCollection<BsonDocument> publicationCreations =
        Receipts(database, "recurringPublicationCreationReceipts");
    private readonly IMongoCollection<BsonDocument> publicationUpdates =
        Receipts(database, "recurringPublicationUpdateReceipts");
    private readonly IMongoCollection<BsonDocument> tripCreations =
        Receipts(database, "recurringTripCreationReceipts");
    private readonly IMongoCollection<BsonDocument> writeReceipts =
        Receipts(database, "recurringWriteReceipts");

    internal async Task<IdempotencyRecoveryReceipt?> FindReceiptAsync(string operation,
        string receiptId, CancellationToken ct)
    {
        var collection = operation switch
        {
            "CREATE_PUBLICATION" => publicationCreations,
            "UPDATE_PUBLICATION" => publicationUpdates,
            "CREATE_TRIP" => tripCreations,
            "UPDATE_TRIP" or "CANCEL_TRIP" or "CREATE_BOOKING" or "CANCEL_BOOKING" => writeReceipts,
            _ => null
        };
        if (collection is null) return null;

        var row = await collection.Find(new BsonDocument("_id", receiptId)).FirstOrDefaultAsync(ct);
        return row is null ? null : Decode(row);
    }

    private static IdempotencyRecoveryReceipt Decode(BsonDocument row)
    {
        if (!row.Contains("terminalAtUtc") || !row["terminalAtUtc"].IsBsonDateTime)
            throw new InvalidOperationException("Inconsistent idempotency receipt.");
        return new IdempotencyRecoveryReceipt(
            Text(row, "publicationId"),
            Text(row, "tripInstanceId"),
            row.TryGetValue("status", out var status) && status.IsInt32 ? status.AsInt32 : null,
            Text(row, "payload"),
            Text(row, "code"),
            row["terminalAtUtc"].AsBsonDateTime.ToUniversalTime());
    }

    private static string? Text(BsonDocument row, string name) =>
        row.TryGetValue(name, out var value) && value.IsString ? value.AsString : null;

    private static IMongoCollection<BsonDocument> Receipts(IMongoDatabase database, string name) =>
        database
            .GetCollection<BsonDocument>(name)
            .WithReadConcern(ReadConcern.Majority)
            .WithReadPreference(ReadPreference.Primary);
}
