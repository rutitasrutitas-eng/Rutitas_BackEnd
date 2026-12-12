using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

// Synthetic transaction experiment, not a product booking implementation.
public sealed class C0804AtomicBookingLabTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(1796083200);
    private static readonly TransactionOptions Options = new(readConcern: ReadConcern.Snapshot,
        readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority);
    private static string Digest() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private static string BookingId(string actor) => "booking-" + actor;
    private static SyntheticIntent Intent(string actor = "actor-a", string operation = "CREATE_BOOKING", string resource = "trip-lab") =>
        new(Guid.NewGuid(), new(actor, "testing", operation, resource, Digest()), Digest(), Start.ToUnixTimeSeconds());
    private sealed class LabState(IMongoDatabase db, IsolatedC08IntentLedger ledger, CancellationToken ct)
    {
        public IMongoCollection<BsonDocument> Trips { get; } = db.GetCollection<BsonDocument>("syntheticTrips").WithWriteConcern(WriteConcern.WMajority);
        public IMongoCollection<BsonDocument> Bookings { get; } = db.GetCollection<BsonDocument>("syntheticBookings").WithWriteConcern(WriteConcern.WMajority);
        public IMongoCollection<BsonDocument> Results { get; } = db.GetCollection<BsonDocument>("syntheticResults").WithWriteConcern(WriteConcern.WMajority);
        public IsolatedC08IntentLedger Ledger => ledger;
        public CancellationToken Ct => ct;
        private static BsonDocument Filter(string id) => new("_id", id);
        public async Task Register(SyntheticIntent x)
        {
            Assert.Equal(SyntheticIssue.Recorded, await ledger.RegisterAsync(x, Start, ct));
        }
        public async Task<string?> Run(SyntheticIntent x, bool abort = false, bool wrongClaim = false)
        {
            var claim = await ledger.ClaimAsync(x, Start, ct);
            if (claim is null) return null;
            using var session = await db.Client.StartSessionAsync(cancellationToken: ct);
            // IDs chosen once, outside driver retry callback. No external effects inside callback.
            var reference = Guid.NewGuid();
            string referenceId = reference.ToString("D");
            return await session.WithTransactionAsync(async (s, token) =>
            {
                string status;
                if (x.Binding.Operation == "CREATE_BOOKING" && x.Binding.ResourceId == "trip-lab")
                {
                    string id = BookingId(x.Binding.Account);
                    var existing = await Bookings.Find(s, Filter(id)).FirstOrDefaultAsync(token);
                    if (existing is not null) status = "DUPLICATE";
                    else
                    {
                        var debit = await Trips.UpdateOneAsync(s,
                            Filter("trip-lab").Add("available", new BsonDocument("$gte", 1)),
                            new BsonDocument("$inc", new BsonDocument("available", -1)), cancellationToken: token);
                        if (debit.ModifiedCount == 0) status = "NO_SEATS";
                        else
                        {
                            await Bookings.InsertOneAsync(s, new BsonDocument
                            { { "_id", id }, { "actor", x.Binding.Account }, { "trip", "trip-lab" }, { "active", true } }, cancellationToken: token);
                            status = "CONFIRMED";
                        }
                    }
                }
                else if (x.Binding.Operation == "CANCEL_BOOKING" && x.Binding.ResourceId is { } id)
                {
                    var row = await Bookings.Find(s, Filter(id).Add("actor", x.Binding.Account)).FirstOrDefaultAsync(token);
                    if (row is null) status = "NOT_FOUND";
                    else if (!row["active"].AsBoolean) status = "ALREADY_CANCELLED";
                    else
                    {
                        var cancelled = await Bookings.UpdateOneAsync(s,
                            Filter(id).Add("actor", x.Binding.Account).Add("active", true),
                            new BsonDocument("$set", new BsonDocument("active", false)), cancellationToken: token);
                        var credit = await Trips.UpdateOneAsync(s,
                            Filter("trip-lab").Add("available", new BsonDocument("$lt", 1)),
                            new BsonDocument("$inc", new BsonDocument("available", 1)), cancellationToken: token);
                        if (cancelled.ModifiedCount != 1 || credit.ModifiedCount != 1)
                            throw new InvalidOperationException("Synthetic capacity inconsistency.");
                        status = "CANCELLED";
                    }
                }
                else throw new InvalidOperationException("Only synthetic booking commands supported.");
                await Results.InsertOneAsync(s, new BsonDocument
                { { "_id", referenceId }, { "status", status }, { "actor", x.Binding.Account } }, cancellationToken: token);
                if (abort) throw new InvalidOperationException("Injected abort before terminal evidence.");
                if (!await ledger.CompleteSyntheticInTransactionAsync(s, x, wrongClaim ? Guid.Empty : claim.Value,
                    reference, Start, token)) throw new InvalidOperationException("Terminal evidence rejected.");
                return status;
            }, Options, ct);
        }
        public async Task CheckState(int available, long active, long bookings, long results)
        {
            var trip = await Trips.Find(Filter("trip-lab")).SingleAsync(ct);
            Assert.Equal(available, trip["available"].AsInt32);
            Assert.Equal(active, await Bookings.CountDocumentsAsync(new BsonDocument("active", true), cancellationToken: ct));
            Assert.Equal(bookings, await Bookings.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            Assert.Equal(results, await Results.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
            Assert.Equal(1L, available + active);
        }
        public async Task Replay(SyntheticIntent x, string status)
        {
            var reopened = new IsolatedC08IntentLedger(db);
            var recovered = await reopened.InspectAsync(x, Start.AddDays(2), ct);
            Assert.Equal(SyntheticRecovery.ReplayReference, recovered.State);
            Assert.NotNull(recovered.ResultReference);
            var result = await Results.Find(Filter(recovered.ResultReference!)).SingleAsync(ct);
            Assert.Equal(status, result["status"].AsString);
            Assert.Equal(x.Binding.Account, result["actor"].AsString);
            Assert.Null(await reopened.ClaimAsync(x, Start.AddMinutes(1), ct));
        }
    }
    private static async Task Lab(Func<LabState, Task> test)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:\d+/\?directConnection=true&replicaSet=rs0\z"))
            throw new InvalidOperationException("Local test replica set required.");
        using var client = new MongoClient(uri);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var hello = await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (hello.GetValue("setName", "").AsString != "rs0" || !hello.GetValue("isWritablePrimary", false).AsBoolean)
            throw new InvalidOperationException("Local writable rs0 required.");
        var name = "rutitas_c0803_test_" + Guid.NewGuid().ToString("N");
        var names = await (await client.ListDatabaseNamesAsync(cancellationToken: ct)).ToListAsync(ct);
        if (names.Contains(name)) throw new InvalidOperationException("Unexpected database collision.");
        var db = client.GetDatabase(name);
        var ledger = new IsolatedC08IntentLedger(db);
        var lab = new LabState(db, ledger, ct);
        try
        {
            await ledger.InitializeAsync(ct);
            // Explicitly create all collections before opening transactions.
            await db.CreateCollectionAsync("syntheticTrips", cancellationToken: ct);
            await db.CreateCollectionAsync("syntheticBookings", cancellationToken: ct);
            await db.CreateCollectionAsync("syntheticResults", cancellationToken: ct);
            await lab.Trips.InsertOneAsync(new BsonDocument { { "_id", "trip-lab" }, { "available", 1 } }, cancellationToken: ct);
            await test(lab);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await client.DropDatabaseAsync(name, cleanup.Token);
        }
    }
    [Fact] public Task ReservationAndEvidenceCommitTogetherAndReplayAfterSimulatedLostReply() => Lab(async l =>
    {
        var x = Intent(); await l.Register(x);
        _ = await l.Run(x); // Deliberately discard the reply; no actual transport or ambiguous commit injection.
        await l.CheckState(0, 1, 1, 1);
        await l.Replay(x, "CONFIRMED"); Assert.Null(await l.Run(x));
        await l.CheckState(0, 1, 1, 1);
    });
    [Fact] public Task SameCredentialConcurrentRequestsExecuteOnce() => Lab(async l =>
    {
        var x = Intent(); await l.Register(x);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => l.Run(x)));
        Assert.Single(outcomes, outcome => outcome == "CONFIRMED"); Assert.Equal(7, outcomes.Count(outcome => outcome is null));
        await l.CheckState(0, 1, 1, 1); await l.Replay(x, "CONFIRMED");
    });
    [Fact] public Task DifferentActorsCompeteForLastSeat() => Lab(async l =>
    {
        var a = Intent(); var b = Intent("actor-b"); await l.Register(a); await l.Register(b);
        var outcomes = await Task.WhenAll(l.Run(a), l.Run(b));
        Assert.Single(outcomes, outcome => outcome == "CONFIRMED"); Assert.Single(outcomes, outcome => outcome == "NO_SEATS");
        await l.CheckState(0, 1, 1, 2); await l.Replay(a, outcomes[0]!); await l.Replay(b, outcomes[1]!);
    });
    [Fact] public Task DifferentIntentsOfSameActorCannotBookTwice() => Lab(async l =>
    {
        var a = Intent(); var b = Intent(); await l.Register(a); await l.Register(b);
        var outcomes = await Task.WhenAll(l.Run(a), l.Run(b));
        Assert.Single(outcomes, outcome => outcome == "CONFIRMED"); Assert.Single(outcomes, outcome => outcome == "DUPLICATE");
        await l.CheckState(0, 1, 1, 2); await l.Replay(a, outcomes[0]!); await l.Replay(b, outcomes[1]!);
    });
    [Fact] public Task AbortRollsBackAllBusinessWritesButClaimStaysUnresolved() => Lab(async l =>
    {
        var x = Intent(); await l.Register(x);
        await Assert.ThrowsAsync<InvalidOperationException>(() => l.Run(x, abort: true));
        await l.CheckState(1, 0, 0, 0);
        Assert.Equal(SyntheticRecovery.InProgress, (await l.Ledger.InspectAsync(x, Start.AddDays(2), l.Ct)).State);
        Assert.Null(await l.Run(x)); Assert.False(await l.Ledger.PurgeTerminalSyntheticAsync(x, Start.AddDays(100), l.Ct));
    });
    [Fact] public Task TerminalEvidenceRejectionRollsBackBusinessWrites() => Lab(async l =>
    {
        var x = Intent(); await l.Register(x);
        await Assert.ThrowsAsync<InvalidOperationException>(() => l.Run(x, wrongClaim: true));
        await l.CheckState(1, 0, 0, 0);
        Assert.Equal(SyntheticRecovery.InProgress, (await l.Ledger.InspectAsync(x, Start, l.Ct)).State);
    });
    [Fact] public Task ConcurrentCancelIntentsRestoreSeatExactlyOnce() => Lab(async l =>
    {
        var x = Intent(); await l.Register(x); Assert.Equal("CONFIRMED", await l.Run(x));
        var a = Intent("actor-a", "CANCEL_BOOKING", BookingId("actor-a"));
        var b = Intent("actor-a", "CANCEL_BOOKING", BookingId("actor-a")); await l.Register(a); await l.Register(b);
        var outcomes = await Task.WhenAll(l.Run(a), l.Run(b));
        Assert.Single(outcomes, outcome => outcome == "CANCELLED"); Assert.Single(outcomes, outcome => outcome == "ALREADY_CANCELLED");
        await l.CheckState(1, 0, 1, 3); await l.Replay(a, outcomes[0]!); await l.Replay(b, outcomes[1]!);
    });
    [Fact] public Task ForeignCancellationCannotRestoreSeat() => Lab(async l =>
    {
        var x = Intent(); await l.Register(x); Assert.Equal("CONFIRMED", await l.Run(x));
        var other = Intent("actor-b", "CANCEL_BOOKING", BookingId("actor-a")); await l.Register(other);
        Assert.Equal("NOT_FOUND", await l.Run(other)); await l.CheckState(0, 1, 1, 2); await l.Replay(other, "NOT_FOUND");
    });
}
