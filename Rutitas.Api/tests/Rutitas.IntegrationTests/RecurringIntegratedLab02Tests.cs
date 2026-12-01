using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringPublications;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Domain.Entities;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Domain.RecurringBookings;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

// Composition experiment only. No product DI, HTTP or connected writes.
public sealed class RecurringIntegratedLab02Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TransactionOptions Tx = new(readConcern: ReadConcern.Snapshot,
        readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority);
    private const string TripId = "trip-lab";
    private const string Driver = "driver-lab";
    private const string Env = "testing";
    private sealed class Authority : IPublicationAuthority
    {
        public Task<bool> IsActiveAsync(string actorId, CancellationToken cancellationToken) => Task.FromResult(actorId is Driver or "actor-a" or "actor-b");
        public Task<bool> CanViewAsync(string actorId, PublishedRoute publication, CancellationToken cancellationToken) => Task.FromResult(actorId is Driver or "actor-a" or "actor-b");
        public Task<bool> CanWriteAsync(string actorId, PublishedRoute proposed, CancellationToken cancellationToken) => Task.FromResult(actorId == Driver && proposed.OwnerId == Driver);
    }
    private sealed record Command(string Actor, string Operation, string Resource, byte[]? Body, string Credential)
    { public override string ToString() => Operation; }
    private sealed record Outcome(VerifiedSyntheticState Admission, CandidateReservationDecision? Decision = null, string? Booking = null, string? Reference = null);
    private sealed record TripCancelOutcome(VerifiedSyntheticState Admission, string? Decision, int Cancelled);
    private sealed class Lab(IMongoDatabase db, IsolatedC08IntentLedger ledger, PublicationView publication, DateTimeOffset departure, CancellationToken ct)
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        public IMongoCollection<BsonDocument> Trips { get; } = db.GetCollection<BsonDocument>("labTrips").WithWriteConcern(WriteConcern.WMajority);
        public IMongoCollection<BsonDocument> Bookings { get; } = db.GetCollection<BsonDocument>("labBookings").WithWriteConcern(WriteConcern.WMajority);
        public IMongoCollection<BsonDocument> Results { get; } = db.GetCollection<BsonDocument>("labResults").WithWriteConcern(WriteConcern.WMajority);
        public PublicationView Publication => publication;
        public DateTimeOffset Departure => departure;
        public string Pickup => publication.PickupPoints[0].PickupPointId;
        private byte[]? Resolve(string kid) => kid == "lab-key" ? key : null;
        private static BsonDocument Id(string value) => new("_id", value);
        public async Task<Command> Issue(string actor, int seats = 2, long version = 1, string? pickup = null, string? cancel = null)
        {
            string op = cancel is null ? "CREATE_BOOKING" : "CANCEL_BOOKING";
            string resource = cancel ?? TripId;
            byte[]? body = cancel is null ? JsonSerializer.SerializeToUtf8Bytes(new CandidateBookingRequest(seats, pickup ?? Pickup, version), Json) : null;
            var binding = new CommandBinding(actor, Env, op, resource, CandidateCommandFingerprint.Compute(op, resource, body));
            var result = await ledger.IssueNewSyntheticAsync(Guid.NewGuid(), binding, actor, Env, true, "lab-key", Resolve, Now, ct);
            Assert.Equal(SyntheticIssuanceState.Issued, result.State);
            Assert.NotNull(result.Credential);
            return new(actor, op, resource, body, result.Credential!);
        }
        public async Task<Outcome> Execute(Command cmd, bool abort = false, bool authorized = true, DateTimeOffset? clock = null)
        {
            var now = clock ?? Now;
            // Typed request originates from the same bytes whose fingerprint is verified.
            // This lab generates its own valid DTOs; no external JSON input accepted.
            var request = cmd.Body is null ? null : JsonSerializer.Deserialize<CandidateBookingRequest>(cmd.Body, Json);
            var admission = await ledger.AdmitOrRecoverSyntheticAsync(cmd.Credential, cmd.Actor, Env, authorized,
                cmd.Operation, cmd.Resource, cmd.Body, Resolve, now, ct);
            if (admission.State == VerifiedSyntheticState.ReplayReference)
            {
                var row = await Results.Find(Id(admission.ResultReference!).Add("actor", cmd.Actor).Add("operation", cmd.Operation).Add("resource", cmd.Resource)).SingleAsync(ct);
                return new(admission.State, Enum.Parse<CandidateReservationDecision>(row["decision"].AsString),
                    row["booking"].IsBsonNull ? null : row["booking"].AsString, admission.ResultReference);
            }
            if (admission.State != VerifiedSyntheticState.Claimed) return new(admission.State);
            Assert.NotNull(admission.Metadata); Assert.NotNull(admission.Claim);
            using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
            var refId = Guid.NewGuid(); string newBooking = Guid.NewGuid().ToString("N");
            return await session.WithTransactionAsync(async (s, token) =>
            {
                var row = await Trips.Find(s, Id(TripId)).SingleAsync(token);
                var activeRows = await Bookings.Find(s, new BsonDocument { { "trip", TripId }, { "active", true } }).ToListAsync(token);
                int occupied = row["occupied"].AsInt32;
                var facts = new BookingTripFacts(TripId, Driver, row["status"].AsString == "SCHEDULED", DateTimeOffset.FromUnixTimeSeconds(row["departure"].ToInt64()),
                    row["capacity"].AsInt32, occupied, activeRows.Sum(x => x["seats"].AsInt32) == occupied,
                    true, row["conditionsVersion"].ToInt64(), row["price"].AsInt32, [Pickup]);
                var bReason = TripScheduleRules.Evaluate(facts.Scheduled ? CandidateTripState.Scheduled : CandidateTripState.Cancelled, new(facts.Capacity, occupied),
                    facts.DepartureUtc, now, true, facts.CapacityReconciled);
                CandidateReservationDecision decision; string? bookingId = null;
                if (cmd.Operation == "CREATE_BOOKING" && cmd.Resource == TripId && request is not null)
                {
                    var plan = BookingRules.PlanReserve(cmd.Actor, true, facts, request,
                        activeRows.Any(x => x["actor"].AsString == cmd.Actor), now);
                    decision = plan.Decision;
                    if (decision == CandidateReservationDecision.Allowed)
                    {
                        Assert.Equal(CandidateBookingReason.None, bReason);
                        var price = plan.PriceSnapshot!;
                        var update = await Trips.UpdateOneAsync(s, Id(TripId).Add("occupied", occupied).Add("conditionsVersion", facts.ConditionsVersion),
                            new BsonDocument("$inc", new BsonDocument { { "occupied", price.Seats }, { "version", 1 } }), cancellationToken: token);
                        Assert.Equal(1L, update.ModifiedCount);
                        await Bookings.InsertOneAsync(s, new BsonDocument { { "_id", newBooking }, { "trip", TripId }, { "actor", cmd.Actor },
                            { "active", true }, { "seats", price.Seats }, { "total", price.TotalMinor }, { "acceptedConditionsVersion", price.ConditionsVersion },
                            { "pickup", price.PickupPointId } }, cancellationToken: token);
                        bookingId = newBooking;
                    }
                }
                else if (cmd.Operation == "CANCEL_BOOKING" && request is null)
                {
                    var booking = await Bookings.Find(s, Id(cmd.Resource)).FirstOrDefaultAsync(token);
                    if (booking is null) decision = CandidateReservationDecision.NotFound;
                    else
                    {
                        var plan = BookingRules.PlanCancel(cmd.Actor, true, facts,
                            new(booking["_id"].AsString, booking["trip"].AsString, booking["actor"].AsString,
                                booking["active"].AsBoolean ? CandidateBookingState.Confirmed : CandidateBookingState.Cancelled, booking["seats"].AsInt32), now);
                        decision = plan.Decision;
                        if (decision == CandidateReservationDecision.Allowed)
                        {
                            var update = await Bookings.UpdateOneAsync(s, Id(cmd.Resource).Add("actor", cmd.Actor).Add("active", true),
                                new BsonDocument("$set", new BsonDocument("active", false)), cancellationToken: token);
                            var credit = await Trips.UpdateOneAsync(s, Id(TripId).Add("occupied", occupied),
                                new BsonDocument("$inc", new BsonDocument { { "occupied", -plan.RestoreSeats }, { "version", 1 } }), cancellationToken: token);
                            Assert.Equal(1L, update.ModifiedCount); Assert.Equal(1L, credit.ModifiedCount);
                            bookingId = cmd.Resource;
                        }
                    }
                }
                else throw new InvalidOperationException("Unsupported lab command.");
                await Results.InsertOneAsync(s, new BsonDocument { { "_id", refId.ToString("D") }, { "actor", cmd.Actor },
                    { "operation", cmd.Operation }, { "resource", cmd.Resource }, { "decision", decision.ToString() },
                    { "booking", bookingId is null ? BsonNull.Value : new BsonString(bookingId) } }, cancellationToken: token);
                if (abort) throw new InvalidOperationException("Injected synthetic abort.");
                if (!await ledger.CompleteSyntheticInTransactionAsync(s, admission.Metadata!, admission.Claim!.Value, refId, now, token))
                    throw new InvalidOperationException("Terminal evidence rejected.");
                return new Outcome(admission.State, decision, bookingId, refId.ToString("D"));
            }, Tx, ct);
        }
        public IMongoCollection<BsonDocument> Guards { get; } = db.GetCollection<BsonDocument>("labGuards").WithWriteConcern(WriteConcern.WMajority);
        public IMongoCollection<BsonDocument> Windows { get; } = db.GetCollection<BsonDocument>("labWindows").WithWriteConcern(WriteConcern.WMajority);
        public IMongoCollection<BsonDocument> Events { get; } = db.GetCollection<BsonDocument>("labEvents").WithWriteConcern(WriteConcern.WMajority);
        public async Task InitializeGuards()
        {
            foreach (var id in new[] { "driver:d1", "driver:d2", "vehicle:v1", "vehicle:v2" })
                await Guards.InsertOneAsync(new BsonDocument { { "_id", id }, { "revision", 0L } }, cancellationToken: ct);
        }
        // Test of serialized scheduling, not a product CREATE_TRIP adapter.
        public async Task<bool> Schedule(TripWindow proposed)
        {
            using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
            string id = Guid.NewGuid().ToString("N");
            return await session.WithTransactionAsync(async (s, token) =>
            {
                foreach (var guard in new[] { "driver:" + proposed.DriverId, "vehicle:" + proposed.VehicleId }.OrderBy(x => x, StringComparer.Ordinal))
                {
                    var locked = await Guards.UpdateOneAsync(s, Id(guard), new BsonDocument("$inc", new BsonDocument("revision", 1)), cancellationToken: token);
                    if (locked.ModifiedCount != 1) throw new InvalidOperationException("Missing synthetic resource guard.");
                }
                var rows = await Windows.Find(s, new BsonDocument("$or", new BsonArray { new BsonDocument("driver", proposed.DriverId), new BsonDocument("vehicle", proposed.VehicleId) })).Limit(101).ToListAsync(token);
                if (rows.Count > 100) throw new InvalidOperationException("Synthetic schedule limit.");
                if (rows.Any(x => TripScheduleRules.Incompatible(proposed, new TripWindow(x["driver"].AsString, x["vehicle"].AsString,
                    DateTimeOffset.FromUnixTimeSeconds(x["departure"].ToInt64()), x["duration"].AsInt32)))) return false;
                await Windows.InsertOneAsync(s, new BsonDocument { { "_id", id }, { "driver", proposed.DriverId }, { "vehicle", proposed.VehicleId },
                    { "departure", proposed.DepartureUtc.ToUnixTimeSeconds() }, { "duration", proposed.DurationMinutes } }, cancellationToken: token);
                return true;
            }, Tx, ct);
        }
        public Task<long> WindowCount() => Windows.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct);
        public async Task<Command> IssueTripCancel(string actor, long expectedVersion)
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new { expectedVersion, reasonCode = "OTHER" }, Json);
            var binding = new CommandBinding(actor, Env, "CANCEL_TRIP", TripId, CandidateCommandFingerprint.Compute("CANCEL_TRIP", TripId, body));
            var issued = await ledger.IssueNewSyntheticAsync(Guid.NewGuid(), binding, actor, Env, true, "lab-key", Resolve, Now, ct);
            Assert.Equal(SyntheticIssuanceState.Issued, issued.State); Assert.NotNull(issued.Credential);
            return new(actor, "CANCEL_TRIP", TripId, body, issued.Credential!);
        }
        public async Task<TripCancelOutcome> CancelTrip(Command cmd, bool abort = false, DateTimeOffset? clock = null)
        {
            var now = clock ?? Now;
            using var body = JsonDocument.Parse(cmd.Body!);
            long expected = body.RootElement.GetProperty("expectedVersion").GetInt64();
            var reason = body.RootElement.GetProperty("reasonCode").GetString();
            // Internal synthetic authority. Not a product JWT or ownership adapter.
            var admission = await ledger.AdmitOrRecoverSyntheticAsync(cmd.Credential, cmd.Actor, Env, cmd.Actor == Driver,
                "CANCEL_TRIP", TripId, cmd.Body, Resolve, now, ct);
            if (admission.State == VerifiedSyntheticState.ReplayReference)
            {
                var record = await Results.Find(Id(admission.ResultReference!).Add("actor", cmd.Actor).Add("operation", "CANCEL_TRIP").Add("resource", TripId)).SingleAsync(ct);
                return new(admission.State, record["decision"].AsString, record["cancelled"].AsInt32);
            }
            if (admission.State != VerifiedSyntheticState.Claimed) return new(admission.State, null, 0);
            using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
            var reference = Guid.NewGuid();
            return await session.WithTransactionAsync(async (s, token) =>
            {
                var trip = await Trips.Find(s, Id(TripId)).SingleAsync(token);
                string status; int cancelled = 0;
                if (trip["status"].AsString != "SCHEDULED") status = "NOT_SCHEDULED";
                else if (now >= DateTimeOffset.FromUnixTimeSeconds(trip["departure"].ToInt64())) status = "DEPARTED";
                else if (trip["version"].ToInt64() != expected) status = "VERSION_CONFLICT";
                else
                {
                    var rows = await Bookings.Find(s, new BsonDocument { { "trip", TripId }, { "active", true } }).Limit(5).ToListAsync(token);
                    int occupied = trip["occupied"].AsInt32;
                    if (rows.Count > 4 || occupied < 0 || occupied > trip["capacity"].AsInt32 ||
                        rows.Any(x => x["seats"].AsInt32 is < 1 or > 4) || rows.Sum(x => x["seats"].AsInt32) != occupied)
                        throw new InvalidOperationException("Synthetic capacity inconsistent.");
                    foreach (var booking in rows)
                    {
                        string id = booking["_id"].AsString;
                        var change = await Bookings.UpdateOneAsync(s, Id(id).Add("active", true), new BsonDocument("$set", new BsonDocument { { "active", false }, { "cancelledAt", now.ToUnixTimeSeconds() } }), cancellationToken: token);
                        Assert.Equal(1L, change.ModifiedCount);
                        await Events.InsertOneAsync(s, new BsonDocument { { "_id", id }, { "trip", TripId }, { "type", "BOOKING_CANCELLED" } }, cancellationToken: token);
                    }
                    var update = await Trips.UpdateOneAsync(s, Id(TripId).Add("status", "SCHEDULED").Add("version", expected).Add("occupied", occupied),
                        new BsonDocument { { "$set", new BsonDocument { { "status", "CANCELLED" }, { "occupied", 0 }, { "assignmentActive", false }, { "cancelledAt", now.ToUnixTimeSeconds() }, { "reason", reason! } } },
                            { "$inc", new BsonDocument("version", 1) } }, cancellationToken: token);
                    Assert.Equal(1L, update.ModifiedCount); status = "CANCELLED"; cancelled = rows.Count;
                }
                await Results.InsertOneAsync(s, new BsonDocument { { "_id", reference.ToString("D") }, { "actor", cmd.Actor }, { "operation", "CANCEL_TRIP" },
                    { "resource", TripId }, { "decision", status }, { "cancelled", cancelled } }, cancellationToken: token);
                if (abort) throw new InvalidOperationException("Injected global cancellation abort.");
                if (!await ledger.CompleteSyntheticInTransactionAsync(s, admission.Metadata!, admission.Claim!.Value, reference, now, token)) throw new InvalidOperationException("Terminal evidence rejected.");
                return new TripCancelOutcome(admission.State, status, cancelled);
            }, Tx, ct);
        }
        public async Task CheckTrip(bool cancelled, long events)
        {
            var row = await Trips.Find(Id(TripId)).SingleAsync(ct);
            Assert.Equal(cancelled ? "CANCELLED" : "SCHEDULED", row["status"].AsString);
            Assert.Equal(!cancelled, row["assignmentActive"].AsBoolean);
            Assert.Equal(events, await Events.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
        }
        public async Task ChangePrice()
        {
            var update = await Trips.UpdateOneAsync(Id(TripId), new BsonDocument { { "$set", new BsonDocument("price", 1600) },
                { "$inc", new BsonDocument { { "version", 1 }, { "conditionsVersion", 1 } } } }, cancellationToken: ct);
            Assert.Equal(1L, update.ModifiedCount);
        }
        public async Task Check(int occupied, long active, long history, long results, long version, long conditions = 1)
        {
            var row = await Trips.Find(Id(TripId)).SingleAsync(ct);
            var live = await Bookings.Find(new BsonDocument("active", true)).ToListAsync(ct);
            Assert.Equal(occupied, row["occupied"].AsInt32); Assert.Equal(occupied, live.Sum(x => x["seats"].AsInt32));
            Assert.Equal(active, (long)live.Count); Assert.Equal(version, row["version"].ToInt64());
            Assert.Equal(conditions, row["conditionsVersion"].ToInt64());
            Assert.Equal(history, await Bookings.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            Assert.Equal(results, await Results.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
        }
        public async Task CheckPrice(string id, int total, long conditions)
        {
            var row = await Bookings.Find(Id(id)).SingleAsync(ct);
            Assert.Equal(total, row["total"].AsInt32); Assert.Equal(conditions, row["acceptedConditionsVersion"].ToInt64());
        }
    }
    private static async Task Run(Func<Lab, Task> test)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:\d+/\?directConnection=true&replicaSet=rs0\z")) throw new InvalidOperationException("Loopback rs0 required.");
        using var client = new MongoClient(uri);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90)); var ct = timeout.Token;
        var hello = await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (hello.GetValue("setName", "").AsString != "rs0" || !hello.GetValue("isWritablePrimary", false).AsBoolean) throw new InvalidOperationException("Writable rs0 required.");
        var suffix = Guid.NewGuid().ToString("N"); string aName = "rutitas_publications_a02_test_" + suffix, cName = "rutitas_c0803_test_" + suffix;
        var names = await (await client.ListDatabaseNamesAsync(cancellationToken: ct)).ToListAsync(ct);
        if (names.Contains(aName) || names.Contains(cName)) throw new InvalidOperationException("Unexpected database collision.");
        var aDb = client.GetDatabase(aName); var cDb = client.GetDatabase(cName);
        try
        {
            var service = new PublicationService(new IsolatedMongoPublicationRepository(aDb), new Authority());
            var pub = await service.CreateIsolatedAsync(Driver, new(null, new("Synthetic A", 19, -99), new("Synthetic B", 20, -99),
                true, ["WED"], "08:30", TripScheduleRules.PilotZone, 3, new(1500, "MXN"), 45, 5,
                [new(new("Synthetic pickup", 19, -99), 0)]), ct);
            var visible = await service.GetAsync("actor-a", pub.PublishedRouteId, ct);
            Assert.Equal("VISIBLE", visible.Projection); Assert.Equal("OWNER", pub.Projection);
            Assert.Null(visible.EditableFields); Assert.Equal(pub.PickupPoints[0].PickupPointId, visible.PickupPoints[0].PickupPointId);
            Assert.True(TripScheduleRules.ValidRecurrence(visible.Recurring, visible.Days));
            Assert.True(TripScheduleRules.ValidLimits(visible.DefaultCapacity, 0, 3, visible.DefaultPricePerSeat.AmountMinor,
                visible.DefaultOperationalDurationMinutes, visible.DefaultWaitMinutes));
            var departure = TripScheduleRules.ResolveDeparture("2026-12-02", visible.DepartureLocalTime, visible.TimeZoneId);
            var window = new TripWindow(Driver, "vehicle-lab", departure, visible.DefaultOperationalDurationMinutes);
            Assert.True(TripScheduleRules.Incompatible(window, window with { DepartureUtc = window.EndUtc.AddMinutes(14) }));
            Assert.False(TripScheduleRules.Incompatible(window, window with { DepartureUtc = window.EndUtc.AddMinutes(15) }));
            var ledger = new IsolatedC08IntentLedger(cDb); await ledger.InitializeAsync(ct);
            foreach (var collection in new[] { "labTrips", "labBookings", "labResults", "labGuards", "labWindows", "labEvents" }) await cDb.CreateCollectionAsync(collection, cancellationToken: ct);
            var lab = new Lab(cDb, ledger, visible, departure, ct);
            await lab.Trips.InsertOneAsync(new BsonDocument { { "_id", TripId }, { "publication", pub.PublishedRouteId },
                { "status", "SCHEDULED" }, { "assignmentActive", true }, { "capacity", visible.DefaultCapacity }, { "occupied", 0 }, { "departure", departure.ToUnixTimeSeconds() },
                { "price", visible.DefaultPricePerSeat.AmountMinor }, { "version", 1L }, { "conditionsVersion", 1L } }, cancellationToken: ct);
            await test(lab);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await client.DropDatabaseAsync(cName, cleanup.Token); }
            finally { await client.DropDatabaseAsync(aName, cleanup.Token); }
        }
    }
    [Theory]
    [InlineData("d1", "v2")]
    [InlineData("d2", "v1")]
    public Task ResourceGuardRejectsConcurrentOverlap(string driver, string vehicle) => Run(async l =>
    {
        await l.InitializeGuards();
        var first = new TripWindow("d1", "v1", l.Departure, 45);
        var second = new TripWindow(driver, vehicle, l.Departure.AddMinutes(20), 45);
        var outcomes = await Task.WhenAll(l.Schedule(first), l.Schedule(second));
        Assert.Single(outcomes, x => x); Assert.Equal(1L, await l.WindowCount());
    });
    [Fact] public Task FifteenMinuteBoundaryAndUnrelatedResources() => Run(async l =>
    {
        await l.InitializeGuards(); var first = new TripWindow("d1", "v1", l.Departure, 45);
        Assert.True(await l.Schedule(first));
        Assert.False(await l.Schedule(first with { VehicleId = "v2", DepartureUtc = first.EndUtc.AddMinutes(14) }));
        Assert.True(await l.Schedule(first with { VehicleId = "v2", DepartureUtc = first.EndUtc.AddMinutes(15) }));
        Assert.True(await l.Schedule(first with { DriverId = "d2", VehicleId = "v2" }));
        Assert.Equal(3L, await l.WindowCount());
    });
    [Fact] public Task FullCancellationRestoresAllSeatsAndRecordsEventsOnce() => Run(async l =>
    {
        Assert.Equal(CandidateReservationDecision.Allowed, (await l.Execute(await l.Issue("actor-a"))).Decision);
        Assert.Equal(CandidateReservationDecision.Allowed, (await l.Execute(await l.Issue("actor-b", seats: 1))).Decision);
        var cmd = await l.IssueTripCancel(Driver, 3); var result = await l.CancelTrip(cmd);
        Assert.Equal("CANCELLED", result.Decision); Assert.Equal(2, result.Cancelled);
        var replay = await l.CancelTrip(cmd); Assert.Equal(VerifiedSyntheticState.ReplayReference, replay.Admission); Assert.Equal(2, replay.Cancelled);
        await l.Check(0, 0, 2, 3, 4); await l.CheckTrip(true, 2);
        Assert.Equal(CandidateReservationDecision.TripNotBookable, (await l.Execute(await l.Issue("actor-a"))).Decision);
        await l.Check(0, 0, 2, 4, 4); await l.CheckTrip(true, 2);
    });
    [Fact] public Task ForeignOwnerAndDepartureBoundaryDoNotCancel() => Run(async l =>
    {
        var denied = await l.IssueTripCancel("actor-a", 1);
        Assert.Equal(VerifiedSyntheticState.Unauthorized, (await l.CancelTrip(denied)).Admission);
        var late = await l.IssueTripCancel(Driver, 1);
        Assert.Equal("DEPARTED", (await l.CancelTrip(late, clock: l.Departure)).Decision);
        await l.Check(0, 0, 0, 1, 1); await l.CheckTrip(false, 0);
    });
    [Fact] public Task FullCancellationRollbackKeepsBookingsAndAssignment() => Run(async l =>
    {
        Assert.Equal(CandidateReservationDecision.Allowed, (await l.Execute(await l.Issue("actor-a"))).Decision);
        var cmd = await l.IssueTripCancel(Driver, 2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => l.CancelTrip(cmd, abort: true));
        Assert.Equal(VerifiedSyntheticState.InProgress, (await l.CancelTrip(cmd)).Admission);
        await l.Check(2, 1, 1, 1, 2); await l.CheckTrip(false, 0);
    });
    [Fact] public Task StaleVersionCannotCancelNewReservations() => Run(async l =>
    {
        var cmd = await l.IssueTripCancel(Driver, 1);
        Assert.Equal(CandidateReservationDecision.Allowed, (await l.Execute(await l.Issue("actor-a"))).Decision);
        Assert.Equal("VERSION_CONFLICT", (await l.CancelTrip(cmd)).Decision);
        await l.Check(2, 1, 1, 2, 2); await l.CheckTrip(false, 0);
    });
    [Fact] public Task ConcurrentFullCancellationAndReservationRemainConsistent() => Run(async l =>
    {
        var cancel = await l.IssueTripCancel(Driver, 1); var book = await l.Issue("actor-a");
        var a = l.CancelTrip(cancel); var b = l.Execute(book); await Task.WhenAll(a,b);
        var c = await a; var r = await b;
        if (c.Decision == "CANCELLED")
        {
            Assert.Equal(CandidateReservationDecision.TripNotBookable, r.Decision);
            await l.Check(0, 0, 0, 2, 2); await l.CheckTrip(true, 0);
        }
        else
        {
            Assert.Equal("VERSION_CONFLICT", c.Decision); Assert.Equal(CandidateReservationDecision.Allowed, r.Decision);
            await l.Check(2, 1, 1, 2, 2); await l.CheckTrip(false, 0);
        }
    });
}
