using System.Text;
using System.Text.Json;
using Rutitas.Application.Push;
using Xunit;

public sealed class PushRegistrationTests
{
    [Theory]
    [InlineData("p1_respuesta_perdida_put", 201)]
    [InlineData("p1_ticket_vencido", 410)]
    [InlineData("p1_etag_obsoleto", 412)]
    public async Task ReplaysAmePutFixturesWithoutDuplicatingCommits(string name, int status)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", name + ".json")));
        var exchanges = fixture.RootElement.GetProperty("exchanges");
        using var challenge = JsonDocument.Parse(exchanges[0].GetProperty("response").GetProperty("body").GetString()!);
        using var confirm = JsonDocument.Parse(exchanges[1].GetProperty("response").GetProperty("body").GetString()!);
        var context = challenge.RootElement.GetProperty("context");
        var proofExpires = confirm.RootElement.GetProperty("expiresAtUtc").GetDateTimeOffset();
        var scope = new SimulatedPushRegistration.Scope(context.GetProperty("accountRef").GetString()!,
            context.GetProperty("sessionRef").GetString()!, context.GetProperty("installationId").GetGuid());
        var key = context.GetProperty("idempotencyKey").GetGuid();
        var precondition = context.GetProperty("precondition").GetString()!;
        var body = PutBody(exchanges[2]);
        var ticket = Ticket(exchanges[2]);
        var proof = new SimulatedPushRegistration.Proof(scope, key, TicketHash(ticket),
            context.GetProperty("bodySha256").GetString()!, precondition, proofExpires);
        var clock = new TestClock { Now = status == 410 ? proofExpires : proofExpires.AddSeconds(-1) };
        var server = new SimulatedPushRegistration(clock);
        SimulatedPushRegistration.Reply? seeded = null;
        if (status == 412)
        {
            var setupKey = Guid.NewGuid();
            var setupTicket = Guid.NewGuid().ToString();
            var setup = new SimulatedPushRegistration.Proof(scope, setupKey, TicketHash(setupTicket),
                SimulatedPushRegistration.Hash(body), "*", proofExpires);
            seeded = server.Put(scope, setupKey, setupTicket, body, "*", setup);
            Assert.Equal(201, seeded.Status);
        }

        var first = server.Put(scope, key, ticket, body, precondition, proof);
        Assert.Equal(status, first.Status);
        if (status != 201)
        {
            using var expected = JsonDocument.Parse(exchanges[2].GetProperty("response").GetProperty("body").GetString()!);
            Assert.Equal(expected.RootElement.GetProperty("error").GetProperty("code").GetString(), first.Code);
            Assert.Equal(seeded is null ? 0 : 1, server.RegistrationCommits);
            return;
        }

        Assert.True(exchanges[2].GetProperty("response").GetProperty("lostBeforeReachingClient").GetBoolean());
        clock.Now = proofExpires.AddSeconds(1);
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            server.Put(scope, key, Ticket(exchanges[3]), PutBody(exchanges[3]), precondition, null))));
        Assert.All(replies, reply => Assert.Equal(first, reply));
        Assert.NotNull(first.ETag);
        Assert.Equal(1, server.RegistrationCommits);
        Assert.Equal(409, server.Put(scope, key, ticket, "changed"u8, precondition, null).Status);

        Assert.Equal(204, server.Delete(scope with { Session = "another" }, first.ETag!).Status);
        Assert.Equal(412, server.Delete(scope, "\"stale\"").Status);
        Assert.Equal(204, server.Delete(scope, first.ETag!).Status);
        Assert.Equal(204, server.Delete(scope, first.ETag!).Status);
        Assert.Equal(412, server.Put(scope, key, ticket, body, precondition, null).Status);
        Assert.Equal(1, server.RegistrationCommits);
    }

    private static byte[] PutBody(JsonElement exchange) =>
        Encoding.UTF8.GetBytes(exchange.GetProperty("request").GetProperty("body").GetString()!);

    private static string Ticket(JsonElement exchange) =>
        exchange.GetProperty("request").GetProperty("headers").GetProperty("X-Push-Proof").GetString()!;

    private static string TicketHash(string ticket) => SimulatedPushRegistration.Hash(Encoding.UTF8.GetBytes(ticket));

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
