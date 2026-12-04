using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rutitas.Application.RecurringIdempotency;

// Isolated candidate. Never register as a production credential issuer.
public sealed record CommandBinding(string Account, string Environment, string Operation,
    string? ResourceId, string Fingerprint);
public sealed record KeyClaims(string Nonce, CommandBinding Binding, long Issued, long Expires);
public enum KeyDecision { Invalid, BindingMismatch, AdmitCandidate, ResultUnknown, ReplayCandidate, ResultUnavailable }
public enum EvidenceState { Missing, Unresolved, Terminal }
public sealed record OperationEvidence(EvidenceState State, DateTimeOffset? TerminalAt = null);

public static class CandidateKeyRules
{
    private static readonly HashSet<string> Operations = new(StringComparer.Ordinal)
    { "CREATE_PUBLICATION", "UPDATE_PUBLICATION", "CREATE_TRIP", "UPDATE_TRIP", "CREATE_BOOKING", "CANCEL_BOOKING", "CANCEL_TRIP" };
    private static bool Id(string? s) => s is { Length: >= 1 and <= 64 } && Regex.IsMatch(s, @"\A[A-Za-z0-9_-]+\z");
    public static bool ValidBinding(CommandBinding? b) => b is not null && Id(b.Account) && Id(b.Environment)
        && b.Operation is not null && Operations.Contains(b.Operation)
        && (b.Operation == "CREATE_PUBLICATION" ? b.ResourceId is null : Id(b.ResourceId))
        && b.Fingerprint is { Length: 64 } && Regex.IsMatch(b.Fingerprint, @"\A[a-f0-9]{64}\z");
    private static string Encode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] Decode(string s)
    {
        if (s.Length == 0 || !Regex.IsMatch(s, @"\A[A-Za-z0-9_-]+\z")) throw new FormatException();
        var b = Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/') + new string('=', (4 - s.Length % 4) % 4));
        if (Encode(b) != s) throw new FormatException();
        return b;
    }
    // Caller must supply trusted clock and a synthetic, injected signing key in this increment.
    // Durable issue deduplication and current authorization are NOT implemented here.
    public static string SignCandidate(CommandBinding binding, string kid, byte[] key, DateTimeOffset issuedAt) =>
        ReconstructCandidate(binding, kid, key, issuedAt, RandomNumberGenerator.GetBytes(32));

    // Laboratory reconstruction only: use the exact persisted nonce, original kid and issue time.
    // Caller must authorize recovery and compare the resulting digest to durable evidence.
    public static string ReconstructCandidate(CommandBinding binding, string kid, byte[] key, DateTimeOffset issuedAt, byte[] nonce)
    {
        if (!ValidBinding(binding) || !Id(kid) || key is null || key.Length < 32 || nonce is null || nonce.Length != 32)
            throw new ArgumentException("Invalid signing input.");
        long issued = issuedAt.ToUnixTimeSeconds();
        if (issued < 0 || issued > DateTimeOffset.MaxValue.ToUnixTimeSeconds() - 86400) throw new ArgumentException("Invalid time.");
        var claims = new KeyClaims(Encode(nonce), binding, issued, issued + 86400);
        string message = "v1." + kid + "." + Encode(JsonSerializer.SerializeToUtf8Bytes(claims));
        return message + "." + Encode(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(message)));
    }
    public static KeyDecision Evaluate(string? token, CommandBinding expected, DateTimeOffset now,
        Func<string, byte[]?> resolveKey, OperationEvidence evidence)
    {
        if (!ValidBinding(expected) || token is null || token.Length is < 32 or > 2048) return KeyDecision.Invalid;
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 4 || parts[0] != "v1" || !Id(parts[1])) return KeyDecision.Invalid;
            var key = resolveKey(parts[1]); // Unknown or revoked kid returns null. No fallback.
            if (key is null || key.Length < 32) return KeyDecision.Invalid;
            var sig = Decode(parts[3]);
            var actual = HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(string.Join(".", parts, 0, 3)));
            if (!CryptographicOperations.FixedTimeEquals(sig, actual)) return KeyDecision.Invalid;
            var claims = JsonSerializer.Deserialize<KeyClaims>(Decode(parts[2]));
            if (claims is null || claims.Nonce is null || Decode(claims.Nonce).Length != 32 || !ValidBinding(claims.Binding)
                || claims.Issued < 0 || claims.Issued > DateTimeOffset.MaxValue.ToUnixTimeSeconds() - 86400
                || claims.Expires != claims.Issued + 86400 || now.ToUnixTimeSeconds() < claims.Issued) return KeyDecision.Invalid;
            if (claims.Binding != expected) return KeyDecision.BindingMismatch;
            // Evidence must be authoritative and bound to THIS verified credential.
            // Caller must recheck authorization before any replay and claim admission atomically.
            var expiry = DateTimeOffset.FromUnixTimeSeconds(claims.Expires);
            if (evidence.State == EvidenceState.Terminal)
            {
                var t = evidence.TerminalAt;
                if (t is null || t.Value > now || t.Value < DateTimeOffset.FromUnixTimeSeconds(claims.Issued)) return KeyDecision.ResultUnknown;
                return now - t.Value < TimeSpan.FromDays(7) ? KeyDecision.ReplayCandidate : KeyDecision.ResultUnavailable;
            }
            if (evidence.State != EvidenceState.Missing || evidence.TerminalAt is not null || now >= expiry) return KeyDecision.ResultUnknown;
            // Missing is NOT proof of non-execution. Only a transactional claim may admit a mutation.
            return KeyDecision.AdmitCandidate;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException or OverflowException)
        { return KeyDecision.Invalid; }
    }
    public static bool MarkerMayBePurged(DateTimeOffset now, DateTimeOffset admissionExpiry, OperationEvidence evidence)
    {
        if (evidence.State != EvidenceState.Terminal || evidence.TerminalAt is not { } t || t > now) return false;
        var later = t > admissionExpiry ? t : admissionExpiry;
        return now >= later && now - later >= TimeSpan.FromDays(30);
    }
}
