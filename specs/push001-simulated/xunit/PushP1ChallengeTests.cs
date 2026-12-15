using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Rutitas.Infrastructure.Repositories;
using Xunit;

public sealed class PushP1ChallengeTests
{
    [Fact]
    public void ConfirmationBindsTheSignatureToTheSessionAndReplaysOnlyTheOriginalTicket()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = signer.ExportSubjectPublicKeyInfo();
        var digest = Convert.ToHexStringLower(SHA256.HashData(spki));
        var clock = new TestClock { Now = DateTimeOffset.FromUnixTimeSeconds(1800000000) };
        var flow = new PushP1ChallengeFlow(clock);
        var scope = new PushRegistrationCommitService.Scope("account", "session", Guid.NewGuid());
        var context = new PushP1ChallengeFlow.Context(scope, Guid.NewGuid(), null, 0, digest, digest, digest, "*");
        var mailbox = new Dictionary<string, string>();
        var start = flow.Start(context, spki, (id, nonce) => mailbox.Add(id, nonce));
        Assert.Equal(202, start.Status);
        var challenge = Assert.IsType<PushP1ChallengeFlow.PublicChallenge>(start.Challenge);
        Assert.Equal(start, flow.Start(context, spki, (_, _) => throw new InvalidOperationException()));
        var nonceValue = mailbox[challenge.ChallengeId];
        var expiry = challenge.Expires.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var wire = string.Join('\n', "RUTITAS-PUSH-P1", "Testing", scope.Account, scope.Session,
            scope.Installation.ToString("D"), "NONE", "0", digest, digest, "create",
            context.Key.ToString("D"), "*", challenge.ChallengeId, nonceValue, digest, expiry);
        var signature = signer.SignData(Encoding.ASCII.GetBytes(wire), HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);
        Assert.Equal(409, flow.Confirm(scope with { Session = "other" }, context.Key, challenge.ChallengeId, signature).Status);
        var result = flow.Confirm(scope, context.Key, challenge.ChallengeId, signature);
        Assert.Equal(200, result.Status);
        Assert.Equal(result, flow.Confirm(scope, context.Key, challenge.ChallengeId, signature));
        var ticket = Assert.IsType<PushP1ChallengeFlow.Ticket>(result.Ticket);
        Assert.NotNull(flow.GetProof(scope, context.Key, ticket.Value));
        Assert.Null(flow.GetProof(scope with { Session = "other" }, context.Key, ticket.Value));
        clock.Now = ticket.Expires;
        Assert.Equal(410, flow.Confirm(scope, context.Key, challenge.ChallengeId, signature).Status);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
