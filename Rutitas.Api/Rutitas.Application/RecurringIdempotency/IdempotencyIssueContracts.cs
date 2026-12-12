using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rutitas.Application.RecurringIdempotency;

// Candidate C08 issuance contract. The credential is an opaque value derived with a
// server-side secret; only its digest is persisted. Signing/rotation policy remains an
// open security decision, so the secret is configuration and never surfaced in logs.
public sealed record IdempotencyIssueRequest(Guid IntentId, string Operation,
    string? ResourceId, string Fingerprint);

public sealed record IdempotencyIssueResult(Guid IntentId, string IdempotencyKey,
    DateTimeOffset IssuedAtUtc, DateTimeOffset AdmissionExpiresAtUtc);

public static class IdempotencyCredentialRules
{
    public static readonly TimeSpan Admission = TimeSpan.FromHours(24);
    // Ratified candidate policy: a terminal result stays replayable for seven days from
    // the recorded terminal instant. Recovery never extends admission or that window.
    public static readonly TimeSpan ResultWindow = TimeSpan.FromDays(7);
    public const int MinimumSecretLength = 32;

    private static readonly string[] Operations =
    [
        "CREATE_PUBLICATION", "UPDATE_PUBLICATION", "CREATE_TRIP", "UPDATE_TRIP",
        "CREATE_BOOKING", "CANCEL_BOOKING", "CANCEL_TRIP"
    ];

    private static readonly Regex FingerprintPattern =
        new(@"\A[a-f0-9]{64}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex IdPattern =
        new(@"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private const int MaxBodyBytes = 16384;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static IdempotencyIssueRequest Parse(string json)
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > MaxBodyBytes)
            throw new ArgumentException("INVALID_REQUEST");
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
        }
        catch (JsonException)
        {
            throw new ArgumentException("INVALID_REQUEST");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!names.Add(property.Name) || property.Value.ValueKind == JsonValueKind.Null)
                    throw Invalid();
            }
            if (names.Any(name => name is not ("intentId" or "operation" or "resourceId" or "fingerprint"))
                || !names.Contains("intentId") || !names.Contains("operation")
                || !names.Contains("fingerprint"))
                throw Invalid();

            if (!root.GetProperty("intentId").TryGetGuid(out var intent))
                throw Invalid();
            string? resource = null;
            if (root.TryGetProperty("resourceId", out var value))
            {
                if (value.ValueKind != JsonValueKind.String) throw Invalid();
                resource = value.GetString();
            }

            return Validated(intent, root.GetProperty("operation").GetString()!,
                resource, root.GetProperty("fingerprint").GetString()!);
        }
    }

    // Same validation for a request reconstructed from a persisted credential document.
    // Rehydrating never creates an intent: it only reproduces the immutable parameters that
    // were admitted at issuance time.
    public static IdempotencyIssueRequest Rehydrate(Guid intentId, string operation,
        string? resourceId, string fingerprint) =>
        Validated(intentId, operation, resourceId, fingerprint);

    private static IdempotencyIssueRequest Validated(Guid intent, string operation,
        string? resource, string fingerprint)
    {
        if (intent == Guid.Empty || !Operations.Contains(operation, StringComparer.Ordinal)
            || fingerprint is null || !FingerprintPattern.IsMatch(fingerprint)
            || (resource is not null && !IdPattern.IsMatch(resource))
            || (operation == "CREATE_PUBLICATION" ? resource is not null : resource is null))
            throw Invalid();
        return new IdempotencyIssueRequest(intent, operation, resource, fingerprint);
    }

    // Deterministic, secret-backed credential: reissuing the same immutable parameters
    // reproduces the same key without storing it in clear text.
    public static string Derive(string secret, string account, string environment,
        IdempotencyIssueRequest request)
    {
        if (secret.Length < MinimumSecretLength)
            throw new InvalidOperationException("Idempotency secret is not configured.");
        var material = string.Join('\n', account, environment, request.IntentId.ToString("D"),
            request.Operation, request.ResourceId ?? string.Empty, request.Fingerprint);
        var mac = HMACSHA256.HashData(StrictUtf8.GetBytes(secret), StrictUtf8.GetBytes(material));
        return "rt1." + Convert.ToHexString(mac).ToLowerInvariant();
    }

    public static string Hash(string credential) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credential))).ToLowerInvariant();

    // Constant-time comparison against the persisted digest. Recovery must prove the
    // reconstructed credential is exactly the one issued before returning it.
    public static bool DigestMatches(string credential, string? storedHash)
    {
        if (storedHash is null) return false;
        var computed = Encoding.ASCII.GetBytes(Hash(credential));
        var stored = Encoding.ASCII.GetBytes(storedHash);
        return stored.Length == computed.Length && CryptographicOperations.FixedTimeEquals(computed, stored);
    }

    // The write receipts are keyed by an intent derived from the credential itself, not by
    // the issuance intentId. Both must be reproduced together without repeating the write.
    public static Guid DeriveMutationIntentId(string account, string environment, string credential)
    {
        var digest = SHA256.HashData(StrictUtf8.GetBytes($"{account}\n{environment}\n{credential}"));
        return new Guid(digest.AsSpan(0, 16));
    }

    public static bool TryParseIntentId(string? value, out Guid intentId) =>
        Guid.TryParseExact(value, "D", out intentId) && intentId != Guid.Empty;

    public static string IntentDocumentId(string account, string environment, Guid intentId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\n', account, environment, intentId.ToString("D"))))).ToLowerInvariant();

    private static ArgumentException Invalid() => new("INVALID_REQUEST");
}
