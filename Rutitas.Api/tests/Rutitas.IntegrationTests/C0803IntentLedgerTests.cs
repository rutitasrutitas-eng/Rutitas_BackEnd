using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class C0803IntentLedgerTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(1796083200);
    private static string Hash() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private static SyntheticIntent Intent() => new(Guid.NewGuid(), new("synthetic-actor", "testing", "CREATE_BOOKING", "synthetic-trip", Hash()), Hash(), Start.ToUnixTimeSeconds());
    private static async Task Lab(Func<IMongoDatabase, IsolatedC08IntentLedger, CancellationToken, Task> test)
    {
        var uri = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        if (uri is null || !Regex.IsMatch(uri, @"\Amongodb://127\.0\.0\.1:\d+/\?directConnection=true&replicaSet=rs0\z"))
            throw new InvalidOperationException("Local test replica set only.");
        using var client = new MongoClient(uri);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = cts.Token;
        var hello = await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (hello.GetValue("setName", "").AsString != "rs0" || !hello.GetValue("isWritablePrimary", false).AsBoolean)
            throw new InvalidOperationException("Local writable rs0 required.");
        string name = "rutitas_c0803_test_" + Guid.NewGuid().ToString("N");
        var names = await (await client.ListDatabaseNamesAsync(cancellationToken: ct)).ToListAsync(ct);
        if (names.Contains(name)) throw new InvalidOperationException("Unexpected database collision.");
        var db = client.GetDatabase(name);
        var store = new IsolatedC08IntentLedger(db);
        try { await store.InitializeAsync(ct); await test(db, store, ct); }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await client.DropDatabaseAsync(name, cleanup.Token);
        }
    }
    [Fact] public Task ConcurrentIssuanceOnlyOneRecord() => Lab(async (db, s, ct) =>
    {
        var x = Intent(); var y = x with { CredentialDigest = Hash() };
        var r = await Task.WhenAll(s.RegisterAsync(x, Start, ct), s.RegisterAsync(y, Start, ct));
        Assert.Single(r, v => v == SyntheticIssue.Recorded);
        Assert.Single(r, v => v != SyntheticIssue.Recorded);
        var winner = r[0] == SyntheticIssue.Recorded ? x : y;
        var loser = r[0] == SyntheticIssue.Recorded ? y : x;
        Assert.Equal(SyntheticRecovery.Issued, (await s.InspectAsync(winner, Start, ct)).State);
        Assert.Null(await s.ClaimAsync(loser, Start, ct));
        Assert.Equal(SyntheticIssue.AlreadyRecorded, await s.RegisterAsync(loser, Start, ct));
        Assert.Equal(1L, await db.GetCollection<BsonDocument>("intentEvidence").CountDocumentsAsync(new BsonDocument(), cancellationToken: ct));
    });
    [Fact] public Task DuplicateDigestAndChangedBindingRejected() => Lab(async (_, s, ct) =>
    {
        var x = Intent(); Assert.Equal(SyntheticIssue.Recorded, await s.RegisterAsync(x, Start, ct));
        Assert.Equal(SyntheticIssue.ConflictOrUnknown, await s.RegisterAsync(x with { IntentId = Guid.NewGuid() }, Start, ct));
        var changed = x with { Binding = x.Binding with { ResourceId = "other-trip" }, CredentialDigest = Hash() };
        Assert.Equal(SyntheticIssue.ConflictOrUnknown, await s.RegisterAsync(changed, Start, ct));
        Assert.Equal(SyntheticRecovery.Unknown, (await s.InspectAsync(changed, Start, ct)).State);
    });
    [Fact] public Task MissingAndExpiredNeverClaim() => Lab(async (_, s, ct) =>
    {
        var x = Intent(); Assert.Equal(SyntheticRecovery.Unknown, (await s.InspectAsync(x, Start, ct)).State);
        Assert.Null(await s.ClaimAsync(x, Start, ct));
        Assert.Equal(SyntheticIssue.Recorded, await s.RegisterAsync(x, Start, ct));
        Assert.Null(await s.ClaimAsync(x, Start.AddDays(1), ct));
        Assert.Null(await s.ClaimAsync(x, Start.AddSeconds(-1), ct));
        Assert.Equal(SyntheticRecovery.Unknown, (await s.InspectAsync(x, Start.AddDays(1), ct)).State);
        Assert.Equal(SyntheticIssue.ConflictOrUnknown, await s.RegisterAsync(x, Start.AddDays(1), ct));
    });
    [Fact] public Task ClaimIsAtomicAndSurvivesNewAdapter() => Lab(async (db, s, ct) =>
    {
        var x = Intent(); await s.RegisterAsync(x, Start, ct);
        var other = new IsolatedC08IntentLedger(db);
        var claims = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => (i % 2 == 0 ? s : other).ClaimAsync(x, Start, ct)));
        Assert.Single(claims, v => v.HasValue);
        Assert.Equal(SyntheticRecovery.InProgress, (await other.InspectAsync(x, Start.AddDays(60), ct)).State);
        Assert.Null(await other.ClaimAsync(x, Start.AddMinutes(1), ct));
        Assert.False(await other.PurgeTerminalSyntheticAsync(x, Start.AddDays(100), ct));
    });
    [Fact] public Task CompleteOnceAndReplayWithinTerminalWindow() => Lab(async (db, s, ct) =>
    {
        var x = Intent(); await s.RegisterAsync(x, Start, ct);
        var claim = (await s.ClaimAsync(x, Start.AddMinutes(1), ct))!.Value;
        var terminal = Start.AddDays(2); var reference = Guid.NewGuid();
        Assert.False(await s.CompleteSyntheticAsync(x, Guid.NewGuid(), reference, terminal, ct));
        Assert.False(await s.CompleteSyntheticAsync(x, claim, reference, Start, ct));
        Assert.True(await s.CompleteSyntheticAsync(x, claim, reference, terminal, ct));
        Assert.False(await s.CompleteSyntheticAsync(x, claim, Guid.NewGuid(), terminal, ct));
        var other = new IsolatedC08IntentLedger(db);
        var replay = await other.InspectAsync(x, terminal.AddDays(7).AddSeconds(-1), ct);
        Assert.Equal(SyntheticRecovery.ReplayReference, replay.State); Assert.Equal(reference.ToString("D"), replay.ResultReference);
        var expired = await other.InspectAsync(x, terminal.AddDays(7), ct);
        Assert.Equal(SyntheticRecovery.ResultUnavailable, expired.State); Assert.Null(expired.ResultReference);
        Assert.Null(await other.ClaimAsync(x, terminal, ct));
    });
    [Theory]
    [InlineData(0, 31)]
    [InlineData(2, 32)]
    public Task PurgeUsesLaterBoundaryAndOldCredentialCannotExecute(int terminalDay, int purgeDay) => Lab(async (_, s, ct) =>
    {
        var x = Intent(); await s.RegisterAsync(x, Start, ct);
        var claim = (await s.ClaimAsync(x, Start, ct))!.Value;
        Assert.True(await s.CompleteSyntheticAsync(x, claim, Guid.NewGuid(), Start.AddDays(terminalDay), ct));
        var boundary = Start.AddDays(purgeDay);
        Assert.False(await s.PurgeTerminalSyntheticAsync(x, boundary.AddSeconds(-1), ct));
        Assert.True(await s.PurgeTerminalSyntheticAsync(x, boundary, ct));
        Assert.Equal(SyntheticRecovery.Unknown, (await s.InspectAsync(x, boundary, ct)).State);
        Assert.Null(await s.ClaimAsync(x, boundary, ct));
        Assert.Equal(SyntheticIssue.ConflictOrUnknown, await s.RegisterAsync(x, boundary, ct));
    });
    [Fact] public Task ScopeIsolationAndMetadataOnly() => Lab(async (db, s, ct) =>
    {
        var x = Intent(); await s.RegisterAsync(x, Start, ct);
        var y = x with { Binding = x.Binding with { Account = "other-actor" }, CredentialDigest = Hash() };
        Assert.Equal(SyntheticRecovery.Unknown, (await s.InspectAsync(y, Start, ct)).State);
        Assert.Null(await s.ClaimAsync(y, Start, ct));
        Assert.Equal(SyntheticIssue.Recorded, await s.RegisterAsync(y, Start, ct));
        var z = x with { Binding = x.Binding with { Environment = "other-env" }, CredentialDigest = Hash() };
        Assert.Null(await s.ClaimAsync(z, Start, ct));
        var records = await db.GetCollection<BsonDocument>("intentEvidence").Find(new BsonDocument()).ToListAsync(ct);
        Assert.Equal(2, records.Count);
        foreach (var record in records)
            Assert.Equal(new[] { "_id", "binding", "digest", "expires", "issued", "state" }, record.Names.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.False(await s.PurgeTerminalSyntheticAsync(x, Start.AddDays(100), ct));
    });
}
