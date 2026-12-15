using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Rutitas.Application.Push;
using static Rutitas.Infrastructure.Repositories.PushRegistrationCommitService;

namespace Rutitas.Infrastructure.Repositories;

// Testing only. The nonce goes through an isolated mailbox controlled by the
// fixture. No route should expose this object or its mailbox delivery data.
internal sealed class PushP1ChallengeFlow(TimeProvider clock)
{
    private readonly object gate = new();
    private readonly Dictionary<(Scope Scope, Guid Key), Challenge> challenges = new();

    internal sealed record Context(Scope Scope, Guid Key, string? BindingId, long Generation,
        string DestinationDigest, string KeyDigest, string BodyHash, string Precondition);
    internal sealed record PublicChallenge(string ChallengeId, DateTimeOffset Expires, Context Context);
    internal sealed record Ticket(string Value, DateTimeOffset Expires);
    internal sealed record StartResult(int Status, PublicChallenge? Challenge = null);
    internal sealed record ConfirmResult(int Status, Ticket? Ticket = null);

    private sealed class Challenge(PublicChallenge description, byte[] spki, string nonce)
    {
        internal PublicChallenge Description { get; } = description;
        internal byte[] Spki { get; } = spki;
        internal string Nonce { get; } = nonce;
        internal int Attempts { get; set; }
        internal Ticket? Ticket { get; set; }
        internal byte[]? AcceptedSignature { get; set; }
    }

    internal StartResult Start(Context context, ReadOnlySpan<byte> spki, Action<string, string> deliverNonce)
    {
        if (spki.Length is < 1 or > 256 || Digest(spki) != context.KeyDigest)
            return new(400);
        lock (gate)
        {
            var now = UtcSecond();
            foreach (var expired in challenges.Where(x => x.Value.Description.Expires.AddMinutes(5) <= now)
                         .Select(x => x.Key).ToArray())
                challenges.Remove(expired);
            if (challenges.TryGetValue((context.Scope, context.Key), out var current))
                return current.Description.Context != context ? new(409)
                    : current.Description.Expires <= now ? new(410) : new(202, current.Description);
            if (challenges.Count >= 1024 ||
                challenges.Values.Count(challenge => challenge.Description.Context.Scope.Account == context.Scope.Account) >= 6 ||
                challenges.Values.Count(challenge => challenge.Description.Context.DestinationDigest == context.DestinationDigest) >= 3)
                return new(429);
            var description = new PublicChallenge(RandomValue(), now.AddMinutes(5), context);
            var challenge = new Challenge(description, spki.ToArray(), RandomValue());
            // Reject malformed transcript input before recording or delivering it.
            try { _ = Transcript(challenge); }
            catch (ArgumentException) { return new(400); }
            deliverNonce(description.ChallengeId, challenge.Nonce);
            challenges.Add((context.Scope, context.Key), challenge);
            return new(202, description);
        }
    }

    internal ConfirmResult Confirm(Scope scope, Guid key, string challengeId, ReadOnlySpan<byte> signature)
    {
        if (signature.Length is < 1 or > 96)
            return new(409);
        lock (gate)
        {
            var now = UtcSecond();
            if (!challenges.TryGetValue((scope, key), out var challenge) ||
                challenge.Description.ChallengeId != challengeId)
                return new(409);
            if (challenge.Description.Expires <= now)
                return new(410);
            if (challenge.Ticket is { } replay)
                return replay.Expires <= now ? new(410)
                    : CryptographicOperations.FixedTimeEquals(signature, challenge.AcceptedSignature)
                        ? new(200, replay) : new(409);
            if (challenge.Attempts >= 3)
                return new(429);
            challenge.Attempts++;
            if (!PushP1Signature.Verify(Transcript(challenge), challenge.Spki, signature))
                return new(409);
            var ticket = new Ticket(RandomValue(), now.AddMinutes(2));
            challenge.AcceptedSignature = signature.ToArray();
            challenge.Ticket = ticket;
            return new(200, ticket);
        }
    }

    internal ConfirmedProof? GetProof(Scope scope, Guid key, string ticket)
    {
        lock (gate)
        {
            if (!challenges.TryGetValue((scope, key), out var challenge) ||
                challenge.Ticket is not { } issued || issued.Value != ticket)
                return null;
            var context = challenge.Description.Context;
            return new(scope, key, Digest(Encoding.UTF8.GetBytes(ticket)), context.BodyHash, context.Precondition,
                context.BindingId, context.DestinationDigest, context.KeyDigest, issued.Expires);
        }
    }

    private DateTimeOffset UtcSecond() => DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().ToUnixTimeSeconds());

    private static string RandomValue() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static byte[] Transcript(Challenge challenge)
    {
        var description = challenge.Description;
        var context = description.Context;
        return PushP1Signature.Encode([
            "RUTITAS-PUSH-P1", "Testing", context.Scope.Account, context.Scope.Session,
            context.Scope.Installation.ToString("D"), context.BindingId ?? "NONE",
            context.Generation.ToString(CultureInfo.InvariantCulture), context.DestinationDigest,
            context.KeyDigest, context.BindingId is null ? "create" : "update", context.Key.ToString("D"),
            context.Precondition, description.ChallengeId, challenge.Nonce, context.BodyHash,
            description.Expires.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
        ]);
    }
}
