using System.Text.RegularExpressions;

namespace Rutitas.Domain.RecurringBookings;

public enum CandidateBookingState { Confirmed, Cancelled }
public enum CandidateReservationDecision
{
    Allowed, InvalidRequest, NotEligible, TripNotBookable, BookingClosed,
    OutsideHorizon, ConditionsChanged, UnknownPickupPoint, DuplicateActiveBooking,
    InsufficientSeats, HistoricalCapacityUnresolved, NotFound, AlreadyCancelled
}

// Trusted facts must be loaded by the server in the eventual transaction.
// This model is deliberately not a wire DTO or a persistence model.
public sealed record BookingTripFacts(string TripInstanceId, string DriverId,
    bool Scheduled, DateTimeOffset DepartureUtc, int Capacity, int OccupiedSeats,
    bool CapacityReconciled, bool Eligible, long ConditionsVersion, int PriceMinor,
    IReadOnlyCollection<string> PickupPointIds);
public sealed record CandidateBookingRequest(int Seats, string PickupPointId, long AcceptedConditionsVersion);
public sealed record BookingPriceSnapshot(long ConditionsVersion, string PickupPointId,
    int Seats, int PricePerSeatMinor, int TotalMinor, DateTimeOffset AcceptedAtUtc);
public sealed record CandidateBookingFacts(string BookingId, string TripInstanceId,
    string PassengerId, CandidateBookingState State, int Seats);
public sealed record ReservationPlan(CandidateReservationDecision Decision,
    BookingPriceSnapshot? PriceSnapshot = null);
public sealed record CancellationPlan(CandidateReservationDecision Decision, int RestoreSeats = 0);

public static class BookingRules
{
    public const long MaxVersion = 9007199254740991L;
    private static bool ValidId(string? s) => s is not null &&
        Regex.IsMatch(s, @"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant);
    private static bool ValidVersion(long v) => v is >= 1 and <= MaxVersion;
    private static bool ValidCapacity(BookingTripFacts t) => t.CapacityReconciled &&
        t.Capacity is >= 1 and <= 4 && t.OccupiedSeats >= 0 && t.OccupiedSeats <= t.Capacity;
    private static bool ValidClock(DateTimeOffset t) => t.Offset == TimeSpan.Zero;

    // Pure proposal: no persistence, idempotency, authorization proof or mutation.
    public static ReservationPlan PlanReserve(string actorId, bool actorEligible,
        BookingTripFacts trip, CandidateBookingRequest request, bool hasActiveBooking,
        DateTimeOffset nowUtc)
    {
        if (!ValidId(actorId) || !ValidId(trip.TripInstanceId) || !ValidId(trip.DriverId) ||
            !ValidId(request.PickupPointId) || request.Seats is < 1 or > 4 ||
            !ValidVersion(request.AcceptedConditionsVersion) || !ValidClock(nowUtc) || !ValidClock(trip.DepartureUtc))
            return new(CandidateReservationDecision.InvalidRequest);
        // Self-booking exclusion is a candidate, not an additional business ratification.
        if (!actorEligible || !trip.Eligible || actorId == trip.DriverId)
            return new(CandidateReservationDecision.NotEligible);
        if (!trip.Scheduled) return new(CandidateReservationDecision.TripNotBookable);
        if (!ValidCapacity(trip) || !ValidVersion(trip.ConditionsVersion) ||
            trip.PriceMinor is < 0 or > 10000 || trip.PickupPointIds is null ||
            trip.PickupPointIds.Count is < 1 or > 20 ||
            trip.PickupPointIds.Any(id => !ValidId(id)) ||
            trip.PickupPointIds.Distinct(StringComparer.Ordinal).Count() != trip.PickupPointIds.Count)
            return new(CandidateReservationDecision.HistoricalCapacityUnresolved);
        var remaining = trip.DepartureUtc - nowUtc;
        if (remaining <= TimeSpan.FromMinutes(10)) return new(CandidateReservationDecision.BookingClosed);
        if (remaining > TimeSpan.FromDays(30)) return new(CandidateReservationDecision.OutsideHorizon);
        if (request.AcceptedConditionsVersion != trip.ConditionsVersion)
            return new(CandidateReservationDecision.ConditionsChanged);
        if (!trip.PickupPointIds.Contains(request.PickupPointId, StringComparer.Ordinal))
            return new(CandidateReservationDecision.UnknownPickupPoint);
        if (hasActiveBooking) return new(CandidateReservationDecision.DuplicateActiveBooking);
        if (request.Seats > trip.Capacity - trip.OccupiedSeats)
            return new(CandidateReservationDecision.InsufficientSeats);
        return new(CandidateReservationDecision.Allowed, new(trip.ConditionsVersion,
            request.PickupPointId, request.Seats, trip.PriceMinor, checked(request.Seats * trip.PriceMinor), nowUtc));
    }

    public static CancellationPlan PlanCancel(string actorId, bool actorEligible,
        BookingTripFacts trip, CandidateBookingFacts booking, DateTimeOffset nowUtc)
    {
        if (!ValidId(actorId) || !ValidId(booking.BookingId) || !ValidId(booking.PassengerId) ||
            !ValidId(booking.TripInstanceId) || !ValidId(trip.TripInstanceId) ||
            !ValidClock(nowUtc) || !ValidClock(trip.DepartureUtc))
            return new(CandidateReservationDecision.InvalidRequest);
        if (!actorEligible) return new(CandidateReservationDecision.NotEligible);
        if (booking.PassengerId != actorId || booking.TripInstanceId != trip.TripInstanceId)
            return new(CandidateReservationDecision.NotFound);
        // A new command observing a cancelled booking is not proof of historical replay.
        if (booking.State == CandidateBookingState.Cancelled)
            return new(CandidateReservationDecision.AlreadyCancelled);
        if (booking.State != CandidateBookingState.Confirmed || !trip.Scheduled ||
            !ValidCapacity(trip) || booking.Seats is < 1 or > 4 || booking.Seats > trip.OccupiedSeats)
            return new(CandidateReservationDecision.HistoricalCapacityUnresolved);
        if (nowUtc >= trip.DepartureUtc) return new(CandidateReservationDecision.BookingClosed);
        return new(CandidateReservationDecision.Allowed, booking.Seats);
    }
}
