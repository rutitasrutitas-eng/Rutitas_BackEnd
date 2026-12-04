using Rutitas.Domain.RecurringBookings;

namespace Rutitas.Application.Interfaces;

// Proposal for review only. No implementation or DI registration.
// The eventual adapter MUST verify current authorization, idempotent credential,
// fingerprint, active uniqueness, version and capacity in a transaction, then
// persist booking + seat change + full snapshot + terminal result atomically.
// It must not treat these pure plans as permission to execute a write.
public interface ICandidateBookingAtomicStore
{
    Task<BookingCommandOutcome> ReserveAsync(string authenticatedActorId, string tripInstanceId,
        string verifiedIntentReference, CandidateBookingRequest request, CancellationToken cancellationToken = default);
    Task<BookingCommandOutcome> CancelAsync(string authenticatedActorId, string bookingId,
        string verifiedIntentReference, CancellationToken cancellationToken = default);
}

public enum BookingCommandStatus { Rejected, Committed, ResultUnknown }
public sealed record BookingCommandOutcome(BookingCommandStatus Status, string? BookingId,
    string? StableErrorCode);
