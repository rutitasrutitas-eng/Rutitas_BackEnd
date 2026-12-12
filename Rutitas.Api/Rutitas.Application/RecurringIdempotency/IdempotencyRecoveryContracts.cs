using System.Text.Json;

namespace Rutitas.Application.RecurringIdempotency;

// Candidate C08 recovery contract (R1 credential recovery, R2 durable result query).
// Both operations are read-only: they never create an intent, never reissue or rotate a
// credential, never extend admission, never repeat the mutation and never transform the
// current state of the resource. The exact names of the states and of this DTO remain an
// open decision for Ame/Uli; this file records the candidate used by the runtime.
public sealed record IdempotencyOperationResult(
    Guid IntentId,
    string Operation,
    string? ResourceId,
    string State,
    int Status,
    string? Code,
    DateTimeOffset RecordedAtUtc,
    string? PublicationId,
    string? TripInstanceId,
    JsonElement? Result);

public static class IdempotencyRecoveryRules
{
    // COMPLETED: a terminal 2xx result was durably recorded.
    // REJECTED: a terminal 4xx business outcome was durably recorded (never a transient error).
    // UNRESOLVED: no terminal receipt exists; execution cannot be proven either way.
    public const string CompletedState = "COMPLETED";
    public const string RejectedState = "REJECTED";
    public const string UnresolvedState = "UNRESOLVED";

    public static bool ResultWindowOpen(DateTimeOffset recordedAtUtc, DateTimeOffset now) =>
        recordedAtUtc <= now && now - recordedAtUtc < IdempotencyCredentialRules.ResultWindow;

    public static string StateFor(int status, string? code) =>
        code is not null && status is >= 400 and < 500 ? RejectedState : CompletedState;
}
