using System.Text.RegularExpressions;
using MongoDB.Bson;
using Rutitas.Api.Controllers;
using MongoDB.Driver;
using Rutitas.Domain.Entities;

namespace Rutitas.Api.Services;

public sealed class ImmediateAccountDeletion(IMongoDatabase database, MongoRecurringMutationStore recurring, bool enabled)
{
    public bool Enabled { get; } = enabled;

    public const string EnabledKey = "AccountDeletion:EnableImmediateTesting";
    public const string DatabasePrefix = "rutitas_delete_immediate_test_";

    private static readonly string[] ReceiptCollections =
    [
        "recurringPublicationCreationReceipts", "recurringPublicationUpdateReceipts",
        "recurringTripCreationReceipts", "recurringWriteReceipts"
    ];

    private static readonly HashSet<string> SupportedCollections = new(StringComparer.Ordinal)
    {
        "users", "revoked_tokens", "routes", "vehicles", "recurringPublications",
        "recurringTrips", "recurringBookings", "recurringBookingEvents",
        "recurringTripGuards", "recurringIdempotencyCredentials", "account_deletion_jobs"
    };

    private const int MaxRelatedRows = 500;
    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;

    public static bool IsIsolatedMongoConnection(string? connectionString) =>
        Uri.TryCreate(connectionString, UriKind.Absolute, out var uri) &&
        uri.Scheme == "mongodb" && uri.Host == "127.0.0.1" &&
        uri.UserInfo.Length == 0 &&
        uri.Query == "?directConnection=true&replicaSet=rs0";

    public async Task<bool> TryDeleteAsync(
        string userId,
        long sessionVersion,
        CancellationToken cancellationToken)
    {
        if (!Enabled || !ObjectId.TryParse(userId, out _) ||
            !database.DatabaseNamespace.DatabaseName.StartsWith(DatabasePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        using var collections = await database.ListCollectionNamesAsync(cancellationToken: cancellationToken);
        foreach (var name in await collections.ToListAsync(cancellationToken))
        {
            if (!SupportedCollections.Contains(name) && !ReceiptCollections.Contains(name, StringComparer.Ordinal) &&
                await database.GetCollection<BsonDocument>(name)
                    .WithReadPreference(ReadPreference.Primary)
                    .WithReadConcern(ReadConcern.Majority)
                    .Find(FilterDefinition<BsonDocument>.Empty)
                    .AnyAsync(cancellationToken))
            {
                return false;
            }
        }

        var users = database.GetCollection<User>("users");
        using var session = await database.Client.StartSessionAsync(cancellationToken: cancellationToken);
        return await session.WithTransactionAsync(async (transaction, token) =>
        {
            var userFilter = Builders<User>.Filter.Where(user => user.Id == userId &&
                user.Status == "active" && user.SessionVersion == sessionVersion);
            var rawUser = await Collection("users").Find(transaction,
                    userFilter.Render(new RenderArgs<User>(users.DocumentSerializer, users.Settings.SerializerRegistry)))
                .Project(Builders<BsonDocument>.Projection.Include("ProfilePhoto").Include("profilePhoto")
                    .Include("Documents").Include("documents"))
                .FirstOrDefaultAsync(token);
            if (rawUser is null || rawUser.Elements.Any(element =>
                    element.Name != "_id" && !element.Value.IsBsonNull &&
                    (!element.Value.IsBsonArray || element.Value.AsBsonArray.Count != 0)))
            {
                // File references must remain durable until deletion has been verified.
                return false;
            }

            var publications = Collection("recurringPublications");
            var vehicles = Collection("vehicles");
            var trips = Collection("recurringTrips");
            var bookings = Collection("recurringBookings");
            var ownedPublications = Filter.Eq("ownerId", userId);
            var ownedVehicles = Filter.Eq("ownerUserId", userId);
            var ownedTrips = Filter.Eq("owner", userId);
            var ownBookings = Filter.Eq("passenger", userId);

            var publicationIds = await ReadIdsAsync(publications, transaction, ownedPublications, token);
            var vehicleIds = await ReadIdsAsync(vehicles, transaction, ownedVehicles, token);
            var tripIds = await ReadIdsAsync(trips, transaction, ownedTrips, token);
            var passengerRows = await bookings.Find(transaction, ownBookings)
                .Limit(MaxRelatedRows + 1).ToListAsync(token);
            if (publicationIds.Length > MaxRelatedRows || vehicleIds.Length > MaxRelatedRows ||
                tripIds.Length > MaxRelatedRows || passengerRows.Count > MaxRelatedRows)
            {
                return false;
            }

            // Never delete another driver's trip, even if malformed data refers to a related resource.
            if (await trips.Find(transaction, Filter.Ne("owner", userId) &
                    (Filter.In("publication", publicationIds) | Filter.In("vehicleId", vehicleIds))).AnyAsync(token))
            {
                return false;
            }

            var passengerBookings = passengerRows.Select(FunctionalTripsController.DecodeBooking).ToArray();
            var removedBookings = ownBookings | Filter.In("trip", tripIds);
            var bookingIds = await ReadIdsAsync(bookings, transaction, removedBookings, token);
            if (bookingIds.Length > MaxRelatedRows)
            {
                return false;
            }
            var ownedReceipt = Filter.Regex("_id", new BsonRegularExpression("^" + Regex.Escape(userId) + ":"));
            var removedResources = publicationIds.Concat(vehicleIds).Concat(tripIds).Concat(bookingIds).ToArray();
            var credentials = Collection("recurringIdempotencyCredentials");
            var referencesRemovedResource = Filter.In("resource", removedResources);
            var seatChanges = new List<(FunctionalTripsController.TripRow Current, FunctionalTripsController.TripRow Updated)>();
            foreach (var group in passengerBookings.Where(booking =>
                         booking.Status == "CONFIRMED" && !tripIds.Contains(booking.Trip, StringComparer.Ordinal))
                         .GroupBy(booking => booking.Trip, StringComparer.Ordinal))
            {
                var row = await trips.Find(transaction, Filter.Eq("_id", group.Key)).FirstOrDefaultAsync(token);
                if (row is null)
                {
                    return false;
                }

                var trip = FunctionalTripsController.Decode(row);
                var seats = group.Sum(booking => booking.Seats);
                if (trip.Occupied < seats || trip.Version == long.MaxValue)
                {
                    return false;
                }

                seatChanges.Add((trip, trip with { Occupied = trip.Occupied - seats, Version = trip.Version + 1 }));
            }

            var deleted = await users.DeleteOneAsync(transaction, userFilter, cancellationToken: token);
            if (deleted.DeletedCount != 1)
            {
                return false;
            }

            foreach (var (current, updated) in seatChanges)
            {
                await recurring.ReplaceTripInTransactionAsync(transaction, current, updated, token);
            }

            await Collection("recurringBookingEvents").DeleteManyAsync(transaction,
                Filter.In("booking", bookingIds) | Filter.In("trip", tripIds), cancellationToken: token);
            await bookings.DeleteManyAsync(transaction, removedBookings, cancellationToken: token);
            await trips.DeleteManyAsync(transaction, ownedTrips, cancellationToken: token);
            await publications.DeleteManyAsync(transaction, ownedPublications, cancellationToken: token);
            await vehicles.DeleteManyAsync(transaction, ownedVehicles, cancellationToken: token);
            await Collection("recurringTripGuards").DeleteManyAsync(transaction,
                Filter.Eq("_id", "driver:" + userId) |
                Filter.In("_id", vehicleIds.Select(id => "vehicle:" + id)), cancellationToken: token);
            await credentials.DeleteManyAsync(transaction,
                Filter.Eq("account", userId) | referencesRemovedResource, cancellationToken: token);
            foreach (var name in ReceiptCollections)
            {
                // A booking-created receipt can embed the removed trip in its result.
                // Keep the receipt filter bounded to its authorized account or related resource IDs.
                var referencesRelatedResource = referencesRemovedResource | Filter.In("publicationId", publicationIds) |
                    Filter.In("tripInstanceId", tripIds);
                await Collection(name).DeleteManyAsync(transaction, ownedReceipt | referencesRelatedResource,
                    cancellationToken: token);
            }

            await database.GetCollection<AccountDeletionJob>("account_deletion_jobs").DeleteManyAsync(
                transaction, Builders<AccountDeletionJob>.Filter.Eq(job => job.UserId, userId), cancellationToken: token);

            return true;
        }, new TransactionOptions(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority), cancellationToken);
    }

    private IMongoCollection<BsonDocument> Collection(string name) =>
        database.GetCollection<BsonDocument>(name);

    private static async Task<string[]> ReadIdsAsync(IMongoCollection<BsonDocument> collection,
        IClientSessionHandle session, FilterDefinition<BsonDocument> filter, CancellationToken token)
    {
        var ids = await collection.Find(session, filter).Limit(MaxRelatedRows + 1)
            .Project(Builders<BsonDocument>.Projection.Include("_id")).ToListAsync(token);
        return ids.Select(document => document["_id"].AsString).ToArray();
    }
}
