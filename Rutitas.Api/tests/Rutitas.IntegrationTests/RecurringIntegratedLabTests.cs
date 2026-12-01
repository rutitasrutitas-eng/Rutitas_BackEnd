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
public sealed class RecurringIntegratedLabTests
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
                var facts = new BookingTripFacts(TripId, Driver, true, DateTimeOffset.FromUnixTimeSeconds(row["departure"].ToInt64()),
                    row["capacity"].AsInt32, occupied, activeRows.Sum(x => x["seats"].AsInt32) == occupied,
                    true, row["conditionsVersion"].ToInt64(), row["price"].AsInt32, [Pickup]);
                var bReason = TripScheduleRules.Evaluate(CandidateTripState.Scheduled, new(facts.Capacity, occupied),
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
            foreach (var collection in new[] { "labTrips", "labBookings", "labResults" }) await cDb.CreateCollectionAsync(collection, cancellationToken: ct);
            var lab = new Lab(cDb, ledger, visible, departure, ct);
            await lab.Trips.InsertOneAsync(new BsonDocument { { "_id", TripId }, { "publication", pub.PublishedRouteId },
                { "capacity", visible.DefaultCapacity }, { "occupied", 0 }, { "departure", departure.ToUnixTimeSeconds() },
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
    [Fact] public Task MultiSeatBookingAndAuthorizedReplay() => Run(async l =>
    {
        var cmd = await l.Issue("actor-a"); var first = await l.Execute(cmd);
        Assert.Equal(CandidateReservationDecision.Allowed, first.Decision); Assert.NotNull(first.Booking);
        await l.CheckPrice(first.Booking!, 3000, 1); await l.Check(2, 1, 1, 1, 2);
        var replay = await l.Execute(cmd, clock: Now.AddDays(2));
        Assert.Equal(VerifiedSyntheticState.ReplayReference, replay.Admission); Assert.Equal(first.Booking, replay.Booking); Assert.Equal(first.Reference, replay.Reference);
        Assert.Equal(VerifiedSyntheticState.Unauthorized, (await l.Execute(cmd, authorized: false)).Admission);
        await l.Check(2, 1, 1, 1, 2);
    });
    [Fact] public Task ChangedConditionsRejectOldAcceptance() => Run(async l =>
    {
        var stale = await l.Issue("actor-a"); await l.ChangePrice();
        Assert.Equal(CandidateReservationDecision.ConditionsChanged, (await l.Execute(stale)).Decision);
        await l.Check(0, 0, 0, 1, 2, 2);
        var current = await l.Issue("actor-a", version: 2); var result = await l.Execute(current);
        Assert.Equal(CandidateReservationDecision.Allowed, result.Decision); await l.CheckPrice(result.Booking!, 3200, 2);
        await l.Check(2, 1, 1, 2, 3, 2);
    });
    [Fact] public Task ConcurrentTwoSeatRequestsCannotOversellThreeSeats() => Run(async l =>
    {
        var a = await l.Issue("actor-a"); var b = await l.Issue("actor-b");
        var outcomes = await Task.WhenAll(l.Execute(a), l.Execute(b));
        Assert.Single(outcomes, x => x.Decision == CandidateReservationDecision.Allowed);
        Assert.Single(outcomes, x => x.Decision == CandidateReservationDecision.InsufficientSeats);
        await l.Check(2, 1, 1, 2, 2);
    });
    [Fact] public Task CancellationRestoresSeatsAndAllowsNewIntent() => Run(async l =>
    {
        var a = await l.Issue("actor-a"); var booked = await l.Execute(a); Assert.NotNull(booked.Booking);
        var foreign = await l.Issue("actor-b", cancel: booked.Booking!);
        Assert.Equal(CandidateReservationDecision.NotFound, (await l.Execute(foreign)).Decision);
        var cancel = await l.Issue("actor-a", cancel: booked.Booking!);
        Assert.Equal(CandidateReservationDecision.Allowed, (await l.Execute(cancel)).Decision);
        Assert.Equal(VerifiedSyntheticState.ReplayReference, (await l.Execute(cancel)).Admission);
        await l.Check(0, 0, 1, 3, 3);
        var next = await l.Issue("actor-a", seats: 3); var result = await l.Execute(next);
        Assert.Equal(CandidateReservationDecision.Allowed, result.Decision); Assert.NotEqual(booked.Booking, result.Booking);
        await l.Check(3, 1, 2, 4, 4);
    });
    [Fact] public Task UnknownPickupAndCutoffRejectWithoutDebit() => Run(async l =>
    {
        var wrong = await l.Issue("actor-a", pickup: "unknown-pickup");
        Assert.Equal(CandidateReservationDecision.UnknownPickupPoint, (await l.Execute(wrong)).Decision);
        var closed = await l.Issue("actor-b");
        Assert.Equal(CandidateReservationDecision.BookingClosed, (await l.Execute(closed, clock: l.Departure.AddMinutes(-10))).Decision);
        await l.Check(0, 0, 0, 2, 1);
    });
    [Fact] public Task AbortLeavesNoBusinessEffectAndBlocksRetry() => Run(async l =>
    {
        var cmd = await l.Issue("actor-a");
        await Assert.ThrowsAsync<InvalidOperationException>(() => l.Execute(cmd, abort: true));
        await l.Check(0, 0, 0, 0, 1);
        Assert.Equal(VerifiedSyntheticState.InProgress, (await l.Execute(cmd)).Admission);
        await l.Check(0, 0, 0, 0, 1);
    });
}
