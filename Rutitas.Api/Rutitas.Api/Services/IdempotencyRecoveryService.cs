using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;

namespace Rutitas.Api.Services;

internal sealed record IdempotencyRecoveryOutcome(int Status, string? Code, object? Value);

// Candidate C08 recovery orchestration shared by both read-only endpoints:
//   R1 reproduce the credential issued for an existing intent;
//   R2 read the durable terminal result already recorded by a write.
// The service never starts a transaction, never writes and never calls a write store.
public sealed class IdempotencyRecoveryService(MongoIdempotencyCredentialStore credentials,
    MongoIdempotencyRecoveryStore receipts, TimeProvider clock)
{
    internal async Task<IdempotencyRecoveryOutcome> RecoverKeyAsync(string account,
        string environment, Guid intentId, string secret, CancellationToken ct)
    {
        var (document, failure) = await FindUniqueAsync(account, environment, intentId, ct);
        if (failure is not null) return failure;

        var (request, credential) = Reproduce(document!, account, environment, secret);
        if (request is null) return Unavailable();
        var admissionError = CheckAdmission(document!, clock.GetUtcNow(), out var issued, out var expires);
        if (admissionError is not null)
            return new IdempotencyRecoveryOutcome(409, admissionError, null);

        return new IdempotencyRecoveryOutcome(200, null, new IdempotencyIssueResult(request.IntentId,
            credential!, issued, expires));
    }

    internal static string? CheckAdmission(BsonDocument document, DateTimeOffset now,
        out DateTime issued, out DateTime expires)
    {
        issued = default;
        expires = default;
        if (!document.TryGetValue("issuedAtUtc", out var issuedValue)
            || issuedValue is not BsonDateTime { IsValidDateTime: true } issuedAt
            || !document.TryGetValue("admissionExpiresAtUtc", out var expiresValue)
            || expiresValue is not BsonDateTime { IsValidDateTime: true } expiresAt)
            return "IDEMPOTENCY_CREDENTIAL_UNAVAILABLE";

        issued = issuedAt.ToUniversalTime();
        expires = expiresAt.ToUniversalTime();
        if (issued > now.UtcDateTime || expires <= issued)
            return "IDEMPOTENCY_CREDENTIAL_UNAVAILABLE";

        return now.UtcDateTime >= expires ? "IDEMPOTENCY_ADMISSION_EXPIRED" : null;
    }

    internal async Task<IdempotencyRecoveryOutcome> RecoverResultAsync(string account,
        string environment, Guid intentId, string secret, CancellationToken ct)
    {
        var (document, failure) = await FindUniqueAsync(account, environment, intentId, ct);
        if (failure is not null) return failure;

        var (request, credential) = Reproduce(document!, account, environment, secret);
        if (request is null) return Unavailable();

        var mutationIntentId = IdempotencyCredentialRules.DeriveMutationIntentId(
            account, environment, credential!);
        var receiptId = $"{account}:{environment}:{mutationIntentId:D}";
        var receipt = await receipts.FindReceiptAsync(request.Operation, receiptId, ct);
        // Absence of a receipt never proves that the mutation did not execute.
        if (receipt is null)
            return new IdempotencyRecoveryOutcome(409, "IDEMPOTENCY_RESULT_UNRESOLVED", null);

        var now = clock.GetUtcNow();
        if (receipt.RecordedAtUtc > now.UtcDateTime)
            return new IdempotencyRecoveryOutcome(503, "TEMPORARILY_UNAVAILABLE", null);
        if (!IdempotencyRecoveryRules.ResultWindowOpen(receipt.RecordedAtUtc, now))
            return new IdempotencyRecoveryOutcome(409, "IDEMPOTENCY_RESULT_UNAVAILABLE", null);

        JsonElement? payload = null;
        if (receipt.Payload is not null)
        {
            try
            {
                using var parsed = JsonDocument.Parse(receipt.Payload);
                payload = parsed.RootElement.Clone();
            }
            catch (JsonException)
            {
                return new IdempotencyRecoveryOutcome(503, "TEMPORARILY_UNAVAILABLE", null);
            }
        }

        var status = receipt.Status ?? DefaultStatus(request.Operation);
        return new IdempotencyRecoveryOutcome(200, null, new IdempotencyOperationResult(
            request.IntentId, request.Operation, request.ResourceId,
            IdempotencyRecoveryRules.StateFor(status, receipt.Code), status, receipt.Code,
            receipt.RecordedAtUtc, receipt.PublicationId, receipt.TripInstanceId, payload));
    }

    private async Task<(BsonDocument? Document, IdempotencyRecoveryOutcome? Failure)> FindUniqueAsync(
        string account, string environment, Guid intentId, CancellationToken ct)
    {
        var candidates = await credentials.FindCandidatesByIntentAsync(
            account, environment, intentId, ct);
        if (candidates.Count == 0)
            return (null, new IdempotencyRecoveryOutcome(404, "NOT_FOUND", null));
        if (candidates.Count > 1)
            return (null, new IdempotencyRecoveryOutcome(409, "IDEMPOTENCY_INTENT_AMBIGUOUS", null));
        return (candidates[0], null);
    }

    // Reconstructs the immutable issuance parameters, derives the same credential and
    // proves it matches the persisted digest. The credential is never logged or persisted.
    private static (IdempotencyIssueRequest? Request, string? Credential) Reproduce(
        BsonDocument document, string account, string environment, string secret)
    {
        try
        {
            var request = IdempotencyCredentialRules.Rehydrate(
                Guid.Parse(document["intentId"].AsString),
                document["operation"].AsString,
                document["resource"].IsBsonNull ? null : document["resource"].AsString,
                document["fingerprint"].AsString);
            var credential = IdempotencyCredentialRules.Derive(secret, account, environment, request);
            return IdempotencyCredentialRules.DigestMatches(credential, document["_id"].AsString)
                ? (request, credential)
                : (null, null);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidCastException
            or InvalidOperationException or KeyNotFoundException)
        {
            return (null, null);
        }
    }

    // Publication and trip creation receipts do not persist the HTTP status; the write
    // contract for those operations is fixed at 201. Write receipts always store it.
    private static int DefaultStatus(string operation) => operation switch
    {
        "CREATE_PUBLICATION" or "CREATE_TRIP" or "CREATE_BOOKING" => 201,
        "CANCEL_BOOKING" => 204,
        _ => 200
    };

    private static IdempotencyRecoveryOutcome Unavailable() =>
        new(409, "IDEMPOTENCY_CREDENTIAL_UNAVAILABLE", null);
}
