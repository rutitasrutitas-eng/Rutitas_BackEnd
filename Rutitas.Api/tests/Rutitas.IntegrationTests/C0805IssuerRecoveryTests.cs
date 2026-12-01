using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class C0805IssuerRecoveryTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(1796083200);
    private static string Digest() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private static CommandBinding Binding(string account = "actor-a", string env = "testing") =>
        new(account, env, "CREATE_BOOKING", "trip-lab", CandidateCommandFingerprint.Compute("CREATE_BOOKING", "trip-lab",
            System.Text.Encoding.UTF8.GetBytes("{\"seats\":1,\"pickupPointId\":\"pickup-1\",\"acceptedConditionsVersion\":1}")));
    private sealed class LabState(IMongoDatabase db, IsolatedC08IntentLedger ledger, CancellationToken ct)
    {
        public IMongoDatabase Db => db;
        public IsolatedC08IntentLedger Ledger => ledger;
        public CancellationToken Ct => ct;
        public IMongoCollection<BsonDocument> Rows => db.GetCollection<BsonDocument>("intentEvidence");
        public byte[] OldKey { get; } = RandomNumberGenerator.GetBytes(32);
        public byte[] NewKey { get; } = RandomNumberGenerator.GetBytes(32);
        public byte[]? Resolve(string kid) => kid switch { "old" => OldKey, "new" => NewKey, _ => null };
        public Task<SyntheticIssuance> Issue(Guid id, CommandBinding b, string kid = "old", DateTimeOffset? now = null) =>
            ledger.IssueNewSyntheticAsync(id, b, b.Account, b.Environment, true, kid, Resolve, now ?? Start, ct);
        public Task<SyntheticIssuance> Recover(Guid id, CommandBinding b, DateTimeOffset? now = null, Func<string, byte[]?>? keys = null) =>
            new IsolatedC08IntentLedger(db).RecoverSyntheticAsync(id, b, b.Account, b.Environment, true, keys ?? Resolve, now ?? Start, ct);
        public Task<long> Count() => Rows.CountDocumentsAsync(new BsonDocument(), cancellationToken: ct);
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
        try
        {
            var ledger = new IsolatedC08IntentLedger(db);
            await ledger.InitializeAsync(ct);
            await test(new LabState(db, ledger, ct));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await client.DropDatabaseAsync(name, cleanup.Token);
        }
    }
    private static void SameCredential(SyntheticIssuance a, SyntheticIssuance b)
    {
        Assert.NotNull(a.Credential); Assert.NotNull(b.Credential);
        // Avoid displaying even synthetic credentials in assertions.
        Assert.True(CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(a.Credential!), System.Text.Encoding.ASCII.GetBytes(b.Credential!)));
        Assert.Equal(a.Metadata, b.Metadata);
    }
    [Fact] public Task LostIssuanceReplyRecoversOriginalAndIntegratesWithLedger() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding(); var a = await l.Issue(id, b);
        Assert.Equal(SyntheticIssuanceState.Issued, a.State);
        var recovered = await l.Recover(id, b, Start.AddMinutes(1));
        Assert.Equal(SyntheticIssuanceState.Recovered, recovered.State); SameCredential(a, recovered);
        Assert.Equal(KeyDecision.AdmitCandidate, CandidateKeyRules.Evaluate(recovered.Credential, b, Start.AddMinutes(1), l.Resolve, new(EvidenceState.Missing)));
        var claim = await l.Ledger.ClaimAsync(recovered.Metadata!, Start.AddMinutes(1), l.Ct);
        Assert.NotNull(claim); Assert.Null(await l.Ledger.ClaimAsync(recovered.Metadata!, Start.AddMinutes(1), l.Ct));
        Assert.True(await l.Ledger.CompleteSyntheticAsync(recovered.Metadata!, claim.Value, Guid.NewGuid(), Start.AddMinutes(1), l.Ct));
        SameCredential(a, await l.Recover(id, b, Start.AddMinutes(2)));
        Assert.Equal(1L, await l.Count());
    });
    [Fact] public Task ConcurrentIssuanceKeepsExactlyOneCredential() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding();
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => l.Issue(id, b)));
        var first = Assert.Single(outcomes, x => x.State == SyntheticIssuanceState.Issued);
        foreach (var x in outcomes.Where(x => x.Credential is not null)) SameCredential(first, x);
        foreach (var x in outcomes) Assert.True(x.State is SyntheticIssuanceState.Issued or SyntheticIssuanceState.Recovered or SyntheticIssuanceState.Unknown);
        SameCredential(first, await l.Recover(id, b)); Assert.Equal(1L, await l.Count());
    });
    [Fact] public Task ChangedBindingCannotIssueOrRecover() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding(); await l.Issue(id, b);
        var changed = b with { Fingerprint = Digest() };
        Assert.Equal(SyntheticIssuanceState.Conflict, (await l.Issue(id, changed)).State);
        Assert.Null((await l.Recover(id, changed)).Credential); Assert.Equal(1L, await l.Count());
    });
    [Fact] public Task CurrentAuthorityAndScopeRequired() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding(); await l.Issue(id, b);
        Assert.Equal(SyntheticIssuanceState.Unauthorized, (await l.Ledger.RecoverSyntheticAsync(id, b, b.Account, b.Environment, false, l.Resolve, Start, l.Ct)).State);
        Assert.Equal(SyntheticIssuanceState.Unauthorized, (await l.Ledger.IssueNewSyntheticAsync(id, b, "other", b.Environment, true, "old", l.Resolve, Start, l.Ct)).State);
        Assert.Equal(SyntheticIssuanceState.Unknown, (await l.Recover(id, Binding("other"))).State);
        Assert.Equal(SyntheticIssuanceState.Unknown, (await l.Recover(id, Binding(env: "other"))).State); Assert.Equal(1L, await l.Count());
    });
    [Fact] public Task RotationRecoversOldCredentialNotReplacement() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding(); var a = await l.Issue(id, b);
        SameCredential(a, await l.Issue(id, b, "new", Start.AddMinutes(2)));
        var revoked = await l.Recover(id, b, Start.AddMinutes(2), kid => kid == "new" ? l.NewKey : null);
        Assert.Equal(SyntheticIssuanceState.Unknown, revoked.State); Assert.Null(revoked.Credential); Assert.Equal(1L, await l.Count());
    });
    [Fact] public Task AdmissionExpiryNeverRenews() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding(); var a = await l.Issue(id, b);
        SameCredential(a, await l.Recover(id, b, Start.AddDays(1).AddSeconds(-1)));
        Assert.Equal(SyntheticIssuanceState.Expired, (await l.Recover(id, b, Start.AddDays(1))).State);
        Assert.Null((await l.Issue(id, b, "new", Start.AddDays(1))).Credential); Assert.Equal(1L, await l.Count());
    });
    [Fact] public Task MissingRecoveryCannotCreateIntent() => Lab(async l =>
    {
        Assert.Equal(SyntheticIssuanceState.Unknown, (await l.Recover(Guid.NewGuid(), Binding())).State);
        Assert.Equal(0L, await l.Count());
    });
    [Fact] public Task CorruptedDigestAndWrongSigningKeyFailClosed() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding(); await l.Issue(id, b);
        Assert.Equal(SyntheticIssuanceState.Unknown, (await l.Recover(id, b, keys: _ => l.NewKey)).State);
        await l.Rows.UpdateOneAsync(new BsonDocument(), new BsonDocument("$set", new BsonDocument("digest", Digest())), cancellationToken: l.Ct);
        Assert.Equal(SyntheticIssuanceState.Unknown, (await l.Recover(id, b)).State); Assert.Equal(1L, await l.Count());
    });
    [Fact] public Task StoresMetadataNotRawTokenOrSigningKey() => Lab(async l =>
    {
        var id = Guid.NewGuid(); var b = Binding(); var a = await l.Issue(id, b);
        var row = await l.Rows.Find(new BsonDocument()).SingleAsync(l.Ct);
        Assert.Equal(new[] { "_id", "binding", "digest", "expires", "issued", "kid", "nonce", "state" }, row.Names.OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(32, row["nonce"].AsBsonBinaryData.Bytes.Length);
        Assert.False(row.ToJson().Contains(a.Credential!, StringComparison.Ordinal));
        Assert.False(a.ToString().Contains(a.Credential!, StringComparison.Ordinal));
    });
    [Fact] public Task PurgedAndLegacyMetadataNeverTriggerRecoveryIssuance() => Lab(async l =>
    {
        var b = Binding(); var old = new SyntheticIntent(Guid.NewGuid(), b, Digest(), Start.ToUnixTimeSeconds());
        Assert.Equal(SyntheticIssue.Recorded, await l.Ledger.RegisterAsync(old, Start, l.Ct));
        Assert.Equal(SyntheticIssuanceState.Unknown, (await l.Recover(old.IntentId, b)).State);
        var id = Guid.NewGuid(); var a = await l.Issue(id, b);
        var claim = await l.Ledger.ClaimAsync(a.Metadata!, Start, l.Ct); Assert.NotNull(claim);
        Assert.True(await l.Ledger.CompleteSyntheticAsync(a.Metadata!, claim.Value, Guid.NewGuid(), Start, l.Ct));
        Assert.True(await l.Ledger.PurgeTerminalSyntheticAsync(a.Metadata!, Start.AddDays(31), l.Ct));
        Assert.Equal(SyntheticIssuanceState.Unknown, (await l.Recover(id, b, Start.AddDays(31))).State);
        Assert.Equal(1L, await l.Count());
    });

    private static byte[] CommandBody(int seats = 1) => System.Text.Encoding.UTF8.GetBytes(
        "{\"seats\":" + seats + ",\"pickupPointId\":\"pickup-1\",\"acceptedConditionsVersion\":1}");
    private static Task<VerifiedSyntheticAdmission> Admit(LabState l, string? token, byte[]? body = null,
        string actor = "actor-a", string environment = "testing", bool authorized = true,
        string resource = "trip-lab", DateTimeOffset? now = null, Func<string, byte[]?>? keys = null) =>
        l.Ledger.AdmitOrRecoverSyntheticAsync(token, actor, environment, authorized, "CREATE_BOOKING", resource,
            body ?? CommandBody(), keys ?? l.Resolve, now ?? Start, l.Ct);

    [Fact] public Task VerifiedAdmissionBindsActualPayloadAndLedger() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding());
        var a = await Admit(l, issued.Credential);
        Assert.Equal(VerifiedSyntheticState.Claimed, a.State); Assert.Equal(issued.Metadata, a.Metadata); Assert.NotNull(a.Claim);
        Assert.Equal(VerifiedSyntheticState.InProgress, (await Admit(l, issued.Credential)).State);
    });
    [Fact] public Task VerifiedAdmissionRejectsWrongBodyScopeAndResource() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding());
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, CommandBody(2))).State);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, actor: "other")).State);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, environment: "other")).State);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, resource: "other-trip")).State);
        Assert.Equal(VerifiedSyntheticState.Claimed, (await Admit(l, issued.Credential)).State);
    });
    [Fact] public Task VerifiedAdmissionRejectsTamperedAndUnrecordedCredential() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding());
        var unrecorded = CandidateKeyRules.SignCandidate(Binding(), "old", l.OldKey, Start);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, unrecorded)).State);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential + "a")).State);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, null)).State);
        Assert.Equal(VerifiedSyntheticState.Claimed, (await Admit(l, issued.Credential)).State);
    });
    [Fact] public Task VerifiedAdmissionConcurrentClaimOnlyOne() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding());
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Admit(l, issued.Credential)));
        Assert.Single(outcomes, x => x.State == VerifiedSyntheticState.Claimed);
        Assert.All(outcomes, x => Assert.True(x.State is VerifiedSyntheticState.Claimed or VerifiedSyntheticState.InProgress or VerifiedSyntheticState.Unknown));
    });
    [Fact] public Task VerifiedAdmissionReplayRequiresCurrentAuthorizationAndKey() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding()); var a = await Admit(l, issued.Credential);
        var reference = Guid.NewGuid();
        Assert.True(await l.Ledger.CompleteSyntheticAsync(a.Metadata!, a.Claim!.Value, reference, Start, l.Ct));
        Assert.Equal(VerifiedSyntheticState.Unauthorized, (await Admit(l, issued.Credential, authorized: false)).State);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, keys: _ => null)).State);
        var replay = await Admit(l, issued.Credential, now: Start.AddDays(2));
        Assert.Equal(VerifiedSyntheticState.ReplayReference, replay.State); Assert.Equal(reference.ToString("D"), replay.ResultReference);
        Assert.Null(replay.Claim);
        Assert.Equal(VerifiedSyntheticState.ResultUnavailable, (await Admit(l, issued.Credential, now: Start.AddDays(7))).State);
    });
    [Fact] public Task VerifiedAdmissionExpiredOrPurgedNeverClaims() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding());
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, now: Start.AddDays(1))).State);
        var a = await Admit(l, issued.Credential);
        Assert.True(await l.Ledger.CompleteSyntheticAsync(a.Metadata!, a.Claim!.Value, Guid.NewGuid(), Start, l.Ct));
        Assert.True(await l.Ledger.PurgeTerminalSyntheticAsync(a.Metadata!, Start.AddDays(31), l.Ct));
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, now: Start.AddDays(31))).State);
        Assert.Equal(0L, await l.Count());
    });
    [Fact] public Task VerifiedAdmissionRejectsCorruptedIssuedTime() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding());
        await l.Rows.UpdateOneAsync(new BsonDocument(), new BsonDocument("$inc", new BsonDocument { { "issued", -1 }, { "expires", -1 } }), cancellationToken: l.Ct);
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential)).State);
    });
    [Fact] public Task VerifiedAdmissionRejectsMalformedBodyWithoutClaim() => Lab(async l =>
    {
        var issued = await l.Issue(Guid.NewGuid(), Binding());
        Assert.Equal(VerifiedSyntheticState.Unknown, (await Admit(l, issued.Credential, System.Text.Encoding.UTF8.GetBytes("{\"x\":1,\"x\":2}"))).State);
        Assert.Equal(VerifiedSyntheticState.Unauthorized, (await Admit(l, issued.Credential, authorized: false)).State);
        Assert.Equal(VerifiedSyntheticState.Claimed, (await Admit(l, issued.Credential)).State);
    });
}
