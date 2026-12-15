using System.Security.Cryptography;
using System.Text;

namespace Rutitas.Application.Push;

// In-process model for the Testing contract. The caller must authenticate the
// session and verify the P1 signature before supplying a confirmed proof.
internal sealed class SimulatedPushRegistration(TimeProvider clock)
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, Binding> bindings = new();
    private readonly Dictionary<(Scope Scope, Guid Key), Receipt> receipts = new();
    private readonly HashSet<string> consumed = new(StringComparer.Ordinal);
    private int commits;

    internal sealed record Scope(string Account, string Session, Guid Installation);
    internal sealed record Proof(Scope Scope, Guid Key, string TicketHash, string BodyHash,
        string Precondition, DateTimeOffset Expires);
    internal sealed record Reply(int Status, string? Code = null, string? ETag = null,
        Guid? BindingId = null, DateTimeOffset? UpdatedAtUtc = null);
    private sealed record Binding(Scope Owner, Reply Reply);
    private sealed record Receipt(string TicketHash, string BodyHash, string Precondition,
        Reply Reply, DateTimeOffset Expires);

    internal int RegistrationCommits
    {
        get { lock (gate) return commits; }
    }

    internal Reply Put(Scope scope, Guid key, string ticket, ReadOnlySpan<byte> body,
        string precondition, Proof? verifiedProof)
    {
        var ticketHash = Hash(Encoding.UTF8.GetBytes(ticket));
        var bodyHash = Hash(body);
        lock (gate)
        {
            var now = clock.GetUtcNow();
            var receiptKey = (scope, key);
            bindings.TryGetValue(scope.Installation, out var binding);
            if (receipts.TryGetValue(receiptKey, out var receipt) && receipt.Expires > now)
            {
                if (receipt.BodyHash != bodyHash || receipt.Precondition != precondition)
                    return new(409, "DEVICE_CONFLICT");
                if (receipt.TicketHash != ticketHash)
                    return new(409, "PROOF_REJECTED");
                return binding?.Owner == scope && binding.Reply.ETag == receipt.Reply.ETag
                    ? receipt.Reply : new(412, "STALE_REVISION");
            }

            if (verifiedProof is null || verifiedProof.Scope != scope || verifiedProof.Key != key ||
                verifiedProof.TicketHash != ticketHash || verifiedProof.BodyHash != bodyHash ||
                verifiedProof.Precondition != precondition)
                return new(409, "PROOF_REJECTED");
            if (verifiedProof.Expires <= now || consumed.Contains(ticketHash))
                return new(410, "PROOF_EXPIRED");
            if (binding is not null && binding.Owner != scope)
                return new(409, "DEVICE_CONFLICT");
            if (precondition != (binding?.Reply.ETag ?? "*"))
                return new(412, "STALE_REVISION");

            var reply = new Reply(binding is null ? 201 : 200, ETag: $"\"{Guid.NewGuid():N}\"",
                BindingId: binding?.Reply.BindingId ?? Guid.NewGuid(), UpdatedAtUtc: now);
            consumed.Add(ticketHash);
            bindings[scope.Installation] = new(scope, reply);
            receipts[receiptKey] = new(ticketHash, bodyHash, precondition, reply, now.AddHours(24));
            commits++;
            return reply;
        }
    }

    internal Reply Delete(Scope scope, string ifMatch)
    {
        lock (gate)
        {
            if (!bindings.TryGetValue(scope.Installation, out var binding) || binding.Owner != scope)
                return new(204);
            if (binding.Reply.ETag != ifMatch)
                return new(412, "STALE_REVISION");
            bindings.Remove(scope.Installation);
            return new(204);
        }
    }

    internal static string Hash(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));
}
