using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Api.Controllers;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Services;

public sealed class RecurringTripQueries(IMongoDatabase database, MongoPublicationQueries publications,
    IUserRepository users, IVehicleEligibilityAuthority vehicles, TimeProvider clock)
{
    private readonly IMongoCollection<BsonDocument> trips = Collection(database, "recurringTrips");
    private readonly IMongoCollection<BsonDocument> bookings = Collection(database, "recurringBookings");

    public async Task<object> ListTripsAsync(string actor, string publication, string from, string to,
        int page, int pageSize, CancellationToken ct)
    {
        if (await publications.FindAsync(actor, publication, ct) is null)
            throw Missing();

        var f = Builders<BsonDocument>.Filter;
        var filter = f.Eq("publication", publication) & f.Gte("serviceDate", from) & f.Lte("serviceDate", to)
            & (f.Eq("owner", actor) | f.In("status", new[] { "SCHEDULED", "CANCELLED", "COMPLETED" }));
        var sort = Builders<BsonDocument>.Sort.Ascending("departure").Ascending("_id");
        var (rows, total) = await PageAsync(trips, filter, sort, page, pageSize, ct);
        var items = new List<object>(rows.Count);
        foreach (var row in rows)
        {
            var trip = DecodeTrip(row);
            if (trip.Publication != publication || string.CompareOrdinal(trip.ServiceDate, from) < 0
                || string.CompareOrdinal(trip.ServiceDate, to) > 0 || !Visible(trip, actor))
                throw new InvalidOperationException("Inconsistent trip projection.");
            items.Add(await ProjectTripAsync(trip, actor, ct));
        }
        return Result(items, page, pageSize, total);
    }

    public async Task<object> GetTripAsync(string actor, string id, CancellationToken ct)
    {
        var trip = await FindTripAsync(id, ct);
        if (!Visible(trip, actor) || await publications.FindAsync(actor, trip.Publication, ct) is null)
            throw Missing();
        return await ProjectTripAsync(trip, actor, ct);
    }

    public async Task<object> ListBookingsAsync(string actor, string? tripId, int page, int pageSize, CancellationToken ct)
    {
        if (tripId is not null && (await FindTripAsync(tripId, ct)).Owner != actor)
            throw Missing();

        var filter = new BsonDocument(tripId is null ? "passenger" : "trip", tripId ?? actor);
        var sort = Builders<BsonDocument>.Sort.Descending("createdAtUtc").Ascending("_id");
        var (rows, total) = await PageAsync(bookings, filter, sort, page, pageSize, ct);
        var items = new List<object>(rows.Count);
        foreach (var row in rows)
        {
            var booking = FunctionalTripsController.DecodeBooking(row);
            if (new DateTimeOffset(booking.CreatedAtUtc).ToUnixTimeMilliseconds() != row["createdAtUtc"].AsBsonDateTime.MillisecondsSinceEpoch
                || (tripId is null ? booking.Passenger != actor : booking.Trip != tripId))
                throw new InvalidOperationException("Inconsistent booking projection.");

            if (tripId is null)
            {
                items.Add(FunctionalTripsController.PassengerView(booking));
                continue;
            }

            if (booking.Status == "CONFIRMED" && (await users.GetByIdAsync(booking.Passenger, ct))?.Status != "active")
                throw new PublicationRuleException("TEMPORARILY_UNAVAILABLE", 503);
            items.Add(FunctionalTripsController.ProjectDriverBooking(booking));
        }
        return Result(items, page, pageSize, total);
    }

    private async Task<FunctionalTripsController.TripRow> FindTripAsync(string id, CancellationToken ct)
    {
        var row = await trips.Find(new BsonDocument("_id", id)).FirstOrDefaultAsync(ct) ?? throw Missing();
        return DecodeTrip(row);
    }

    private static FunctionalTripsController.TripRow DecodeTrip(BsonDocument row)
    {
        var trip = FunctionalTripsController.Decode(row);
        if (trip.Status != row["status"].AsString || trip.ServiceDate != row["serviceDate"].AsString)
            throw new InvalidOperationException("Inconsistent trip index fields.");
        return trip;
    }

    // Advisory availability for the reader (bookingEnabled / bookingDisabledReason), computed with
    // the same rule as the functional controller: trip state, capacity, booking window, active
    // driver and currently eligible vehicle. Booking writes re-validate everything in their own
    // transaction, so this projection grants nothing by itself.
    private async Task<object> ProjectTripAsync(FunctionalTripsController.TripRow trip, string actor,
        CancellationToken ct)
    {
        var driver = await users.GetByIdAsync(trip.Owner, ct);
        var eligible = driver is { Status: "active" } &&
            (await vehicles.ResolveAsync(trip.Owner, trip.VehicleId, trip.Capacity, ct)).IsEligible;
        var reason = TripScheduleRules.Evaluate(Enum.Parse<CandidateTripState>(trip.Status, true),
            new(trip.Capacity, trip.Occupied), trip.Departure.ToUniversalTime(), clock.GetUtcNow(),
            eligible, true);
        return FunctionalTripsController.ProjectTrip(trip, actor, reason);
    }

    private static bool Visible(FunctionalTripsController.TripRow trip, string actor) =>
        trip.Owner == actor || trip.Status is "SCHEDULED" or "CANCELLED" or "COMPLETED";

    private static async Task<(List<BsonDocument> Rows, long Total)> PageAsync(IMongoCollection<BsonDocument> collection,
        FilterDefinition<BsonDocument> filter, SortDefinition<BsonDocument> sort, int page, int pageSize, CancellationToken ct)
    {
        var total = await collection.CountDocumentsAsync(filter, cancellationToken: ct);
        var skip = checked((int)((long)(page - 1) * pageSize));
        var rows = skip >= total ? [] : await collection.Find(filter).Sort(sort).Skip(skip).Limit(pageSize).ToListAsync(ct);
        return (rows, total);
    }

    private static object Result(object items, int page, int pageSize, long total) =>
        new { items, page, pageSize, total, totalPages = (total + pageSize - 1L) / pageSize };

    private static IMongoCollection<BsonDocument> Collection(IMongoDatabase database, string name) =>
        database.GetCollection<BsonDocument>(name).WithReadConcern(ReadConcern.Majority)
            .WithReadPreference(ReadPreference.Primary);

    private static PublicationRuleException Missing() => new("NOT_FOUND", 404);
}
