using System.Globalization;
using System.Text.RegularExpressions;

namespace Rutitas.Domain.RecurringTrips;

// Candidate primitives only: no persistence, transitions or product writes.
public enum CandidateTripState { Scheduled, Cancelled, Completed, Prepared, Discarded }
public enum CandidateBookingReason
{
    None, NoSeats, BookingClosed, OutsideHorizon, Cancelled, Completed,
    Prepared, Discarded, NotEligible, HistoricalCapacityUnresolved
}

public sealed record TripWindow(string DriverId, string VehicleId,
    DateTimeOffset DepartureUtc, int DurationMinutes)
{
    public DateTimeOffset EndUtc => DepartureUtc.AddMinutes(DurationMinutes);
}

public sealed record TripCapacity(int Capacity, int OccupiedSeats)
{
    public int AvailableSeats => Capacity - OccupiedSeats;
}

public static class TripScheduleRules
{
    public const string PilotZone = "America/Mexico_City";
    public const int MarginMinutes = 15;
    public const int BookingCutoffMinutes = 10;
    public const int HorizonDays = 30;

    public static bool ValidId(string? id) => id is not null &&
        Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant);

    public static bool ValidLimits(int capacity, int occupied, int authorizedSeats,
        int priceMinor, int durationMinutes, int waitMinutes) =>
        capacity is >= 1 and <= 4 && authorizedSeats is >= 1 and <= 4 &&
        capacity <= authorizedSeats && occupied >= 0 && occupied <= capacity &&
        priceMinor is >= 0 and <= 10000 && durationMinutes is >= 5 and <= 240 &&
        waitMinutes is >= 0 and <= 10;

    // Proposed duration includes the entire operational interval. Do not add wait twice.
    public static DateTimeOffset ResolveDeparture(string date, string time, string zone)
    {
        if (zone != PilotZone ||
            !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day) ||
            !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var clock))
            throw new ArgumentException("TIME_INVALID");
        var tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
        var local = day.ToDateTime(clock, DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(local) || tz.IsAmbiguousTime(local))
            throw new ArgumentException("TIME_INVALID");
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, tz), TimeSpan.Zero);
    }

    public static bool ValidRecurrence(bool recurring, IReadOnlyList<string>? days)
    {
        if (days is null || days.Count > 7) return false;
        var allowed = new HashSet<string>(StringComparer.Ordinal)
            { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };
        return (recurring ? days.Count > 0 : days.Count == 0) &&
            days.All(allowed.Contains) && days.Distinct(StringComparer.Ordinal).Count() == days.Count;
    }

    // Candidate comparison only. Actual serialization requires transactional resource guards.
    public static bool Incompatible(TripWindow a, TripWindow b)
    {
        ValidateWindow(a);
        ValidateWindow(b);
        if (a.DriverId != b.DriverId && a.VehicleId != b.VehicleId) return false;
        return a.DepartureUtc < b.EndUtc.AddMinutes(MarginMinutes) &&
            b.DepartureUtc < a.EndUtc.AddMinutes(MarginMinutes);
    }

    private static void ValidateWindow(TripWindow window)
    {
        if (!ValidId(window.DriverId) || !ValidId(window.VehicleId) ||
            window.DepartureUtc.Offset != TimeSpan.Zero || window.DurationMinutes is < 5 or > 240 ||
            window.DepartureUtc > DateTimeOffset.MaxValue.AddMinutes(-255))
            throw new ArgumentException("INVALID_REQUEST");
    }

    // Proposed reason precedence. Caller must obtain all facts from server authority.
    // Does not reserve capacity or authorize any mutation.
    public static CandidateBookingReason Evaluate(CandidateTripState state,
        TripCapacity seats, DateTimeOffset departureUtc, DateTimeOffset nowUtc,
        bool eligible, bool capacityReconciled)
    {
        if (state == CandidateTripState.Cancelled) return CandidateBookingReason.Cancelled;
        if (state == CandidateTripState.Completed) return CandidateBookingReason.Completed;
        if (state == CandidateTripState.Prepared) return CandidateBookingReason.Prepared;
        if (state == CandidateTripState.Discarded) return CandidateBookingReason.Discarded;
        if (state != CandidateTripState.Scheduled || !eligible)
            return CandidateBookingReason.NotEligible;
        if (!capacityReconciled || seats.Capacity is < 1 or > 4 ||
            seats.OccupiedSeats < 0 || seats.OccupiedSeats > seats.Capacity)
            return CandidateBookingReason.HistoricalCapacityUnresolved;
        if (departureUtc.Offset != TimeSpan.Zero || nowUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("TIME_INVALID");
        var remaining = departureUtc - nowUtc;
        if (remaining <= TimeSpan.FromMinutes(BookingCutoffMinutes))
            return CandidateBookingReason.BookingClosed;
        if (remaining > TimeSpan.FromDays(HorizonDays))
            return CandidateBookingReason.OutsideHorizon;
        return seats.AvailableSeats == 0 ? CandidateBookingReason.NoSeats : CandidateBookingReason.None;
    }
}
