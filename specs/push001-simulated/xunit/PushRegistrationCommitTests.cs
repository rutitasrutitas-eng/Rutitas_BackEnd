using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rutitas.Infrastructure.Repositories;
using Xunit;

public sealed class PushRegistrationCommitTests
{
    [Fact]
    public async Task PutRecoversAnAlreadyCommittedResponseAfterACompareAndSwapMiss()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "p1_respuesta_perdida_put.json")));
        var exchanges = fixture.RootElement.GetProperty("exchanges");
        using var started = ParseBody(exchanges[0], "response");
        using var confirmed = ParseBody(exchanges[1], "response");
        var context = started.RootElement.GetProperty("context");
        var expires = confirmed.RootElement.GetProperty("expiresAtUtc").GetDateTimeOffset();
        var clock = new TestClock { Now = expires.AddSeconds(-1) };
        var store = new AtomicDouble();
        var scope = new PushRegistrationCommitService.Scope(context.GetProperty("accountRef").GetString()!,
            context.GetProperty("sessionRef").GetString()!, context.GetProperty("installationId").GetGuid());
        var key = context.GetProperty("idempotencyKey").GetGuid();
        var ticket = confirmed.RootElement.GetProperty("proofTicket").GetString()!;
        var proof = new PushRegistrationCommitService.ConfirmedProof(scope, key,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ticket))),
            context.GetProperty("bodySha256").GetString()!, "*", null,
            context.GetProperty("destinationDigest").GetString()!, context.GetProperty("keyDigest").GetString()!,
            expires);

        var first = new PushRegistrationCommitService(store, clock);
        var reply = await first.PutAsync(scope, key, ticket, "*", Body(exchanges[2]), proof, default);
        Assert.Equal(201, reply.Status);
        Assert.DoesNotContain("SYNTHETIC-TOKEN", reply.Body);
        Assert.Equal(1, store.Writes);

        clock.Now = expires.AddSeconds(1);
        var restarted = new PushRegistrationCommitService(store, clock);
        var retry = await restarted.PutAsync(scope, key, ticket, "*", Body(exchanges[3]), null, default);
        Assert.Equal(reply, retry);
        Assert.Equal(1, store.Writes);
        Assert.Equal(204, (await restarted.DeleteAsync(scope with { Session = "other" }, reply.ETag!, default)).Status);
        Assert.Equal(1, store.Writes);
        Assert.Equal(204, (await restarted.DeleteAsync(scope, reply.ETag!, default)).Status);
        Assert.Equal(2, store.Writes);
        Assert.Equal(412, (await restarted.PutAsync(scope, key, ticket, "*", Body(exchanges[3]), null, default)).Status);
        Assert.Equal(2, store.Writes);
    }

    private static byte[] Body(JsonElement exchange) =>
        Encoding.UTF8.GetBytes(exchange.GetProperty("request").GetProperty("body").GetString()!);

    private static JsonDocument ParseBody(JsonElement exchange, string direction) =>
        JsonDocument.Parse(exchange.GetProperty(direction).GetProperty("body").GetString()!);

    private sealed class AtomicDouble : IPushRegistrationCommitStore
    {
        private PushCommitState? state;
        internal int Writes { get; private set; }

        public Task<PushCommitState?> ReadAsync(Guid installation, CancellationToken cancellationToken) =>
            Task.FromResult(state);

        public Task<bool> TryCommitAsync(Guid installation, long? expectedRevision, PushBinding? binding,
            PushReceipt[] receipts, CancellationToken cancellationToken)
        {
            Assert.Equal(state?.Revision, expectedRevision);
            state = new(installation.ToString("D"), (expectedRevision ?? 0) + 1, binding, receipts);
            Writes++;
            // Simulate a competing process committing first. The service must
            // re-read the receipt when its own compare-and-swap reports a miss.
            return Task.FromResult(Writes != 1);
        }
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
