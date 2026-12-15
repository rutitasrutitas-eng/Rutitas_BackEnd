using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rutitas.Infrastructure.Repositories;

internal interface IPushRegistrationCommitStore
{
    Task<PushCommitState?> ReadAsync(Guid installation, CancellationToken cancellationToken);
    Task<bool> TryCommitAsync(Guid installation, long? expectedRevision, PushBinding? binding,
        PushReceipt[] receipts, CancellationToken cancellationToken);
}

internal sealed record PushCommitState(string Id, long Revision, PushBinding? Binding, PushReceipt[] Receipts);
internal sealed record PushBinding(string AccountRef, string SessionRef, string BindingId,
    string ETag, string DestinationDigest, string KeyDigest);
internal sealed record PushReceipt(string AccountRef, string SessionRef, string Key,
    string BodyHash, string TicketHash, string Precondition, string ETag,
    int Status, string ResponseJson, DateTime ExpiresUtc);

// The HTTP boundary must authenticate Scope and obtain ConfirmedProof from
// server-side P1 confirmation. It must never deserialize either from a PUT.
internal sealed class PushRegistrationCommitService(IPushRegistrationCommitStore store, TimeProvider clock)
{
    internal sealed record Scope(string Account, string Session, Guid Installation);
    internal sealed record ConfirmedProof(Scope Scope, Guid Key, string TicketHash, string BodyHash,
        string Precondition, string? BindingId, string DestinationDigest, string KeyDigest,
        DateTimeOffset Expires);
    internal sealed record Reply(int Status, string? Code = null, string? ETag = null, string? Body = null);

    internal async Task<Reply> PutAsync(Scope scope, Guid key, string ticket, string precondition,
        ReadOnlyMemory<byte> body, ConfirmedProof? proof, CancellationToken cancellationToken)
    {
        if (body.Length > 8192)
            return new(413, "BODY_TOO_LARGE");
        if (!TryReadBody(body, out var destination, out var preferences))
            return new(400, "INVALID_REQUEST");
        var ticketHash = Hash(Encoding.UTF8.GetBytes(ticket));
        var bodyHash = Hash(body.Span);
        var keyText = key.ToString("D");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var now = clock.GetUtcNow();
            var state = await store.ReadAsync(scope.Installation, cancellationToken);
            var binding = state?.Binding;
            var receipts = LiveReceipts(state, now);
            var receipt = Array.Find(receipts, r =>
                r.AccountRef == scope.Account && r.SessionRef == scope.Session && r.Key == keyText);
            if (receipt is not null)
            {
                if (receipt.BodyHash != bodyHash || receipt.Precondition != precondition)
                    return new(409, "DEVICE_CONFLICT");
                if (receipt.TicketHash != ticketHash)
                    return new(409, "PROOF_REJECTED");
                return Owns(scope, binding) && binding!.ETag == receipt.ETag
                    ? new(receipt.Status, ETag: receipt.ETag, Body: receipt.ResponseJson)
                    : new(412, "STALE_REVISION");
            }

            if (proof is null || proof.Scope != scope || proof.Key != key || proof.TicketHash != ticketHash ||
                proof.BodyHash != bodyHash || proof.Precondition != precondition || proof.DestinationDigest != destination)
                return new(409, "PROOF_REJECTED");
            if (proof.Expires <= now || Array.Exists(receipts, r => r.TicketHash == ticketHash))
                return new(410, "PROOF_EXPIRED");
            if (binding is not null && (!Owns(scope, binding) || binding.KeyDigest != proof.KeyDigest))
                return new(409, "DEVICE_CONFLICT");
            if (precondition != (binding?.ETag ?? "*") || proof.BindingId != binding?.BindingId)
                return new(412, "STALE_REVISION");
            if (receipts.Length >= 256)
                return new(429, "RATE_LIMITED");

            var etag = $"\"{Guid.NewGuid():N}\"";
            var bindingId = binding?.BindingId ?? Guid.NewGuid().ToString("D");
            var response = JsonSerializer.Serialize(new
            {
                installationId = scope.Installation,
                bindingId,
                status = "active",
                preferences,
                updatedAtUtc = now.UtcDateTime
            });
            var status = binding is null ? 201 : 200;
            var next = new PushBinding(scope.Account, scope.Session, bindingId, etag, destination, proof.KeyDigest);
            var committed = new PushReceipt(scope.Account, scope.Session, keyText, bodyHash, ticketHash,
                precondition, etag, status, response, now.AddHours(24).UtcDateTime);
            if (await store.TryCommitAsync(scope.Installation, state?.Revision, next,
                    [..receipts, committed], cancellationToken))
                return new(status, ETag: etag, Body: response);
        }

        return new(503, "SERVICE_UNAVAILABLE");
    }

    internal async Task<Reply> DeleteAsync(Scope scope, string ifMatch, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var state = await store.ReadAsync(scope.Installation, cancellationToken);
            if (!Owns(scope, state?.Binding))
                return new(204);
            if (state!.Binding!.ETag != ifMatch)
                return new(412, "STALE_REVISION");
            if (await store.TryCommitAsync(scope.Installation, state.Revision, null,
                    LiveReceipts(state, clock.GetUtcNow()), cancellationToken))
                return new(204);
        }

        return new(503, "SERVICE_UNAVAILABLE");
    }

    private static PushReceipt[] LiveReceipts(PushCommitState? state, DateTimeOffset now) =>
        state?.Receipts.Where(r => r.ExpiresUtc > now.UtcDateTime).ToArray() ?? [];

    private static bool Owns(Scope scope, PushBinding? binding) =>
        binding?.AccountRef == scope.Account && binding.SessionRef == scope.Session;

    private static bool TryReadBody(ReadOnlyMemory<byte> body, out string destination, out JsonElement preferences)
    {
        destination = "";
        preferences = default;
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (!HasExactProperties(root, "platform", "fcmToken", "preferences") ||
                root.GetProperty("platform").ValueKind != JsonValueKind.String ||
                root.GetProperty("platform").GetString() != "android" ||
                root.GetProperty("fcmToken").ValueKind != JsonValueKind.String)
                return false;
            var token = Encoding.UTF8.GetBytes(root.GetProperty("fcmToken").GetString()!);
            var prefs = root.GetProperty("preferences");
            if (token.Length is < 1 or > 4096 ||
                !HasExactProperties(prefs, "reservations", "trips", "incidents") ||
                prefs.EnumerateObject().Any(p => p.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
                return false;
            destination = Hash(token);
            preferences = prefs.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasExactProperties(JsonElement obj, params string[] names) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
            .SequenceEqual(names.Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static string Hash(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));
}
