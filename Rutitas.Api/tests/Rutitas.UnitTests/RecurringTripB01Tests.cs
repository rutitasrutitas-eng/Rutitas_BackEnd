using Rutitas.Domain.RecurringTrips;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class RecurringTripB01Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static TripWindow Window(int minute, string driver = "d1", string vehicle = "v1") =>
        new(driver, vehicle, Now.AddMinutes(minute), 60);

    [Theory]
    [InlineData(1, 0, 1, 0, 5, 0, true)]
    [InlineData(4, 4, 4, 10000, 240, 10, true)]
    [InlineData(0, 0, 4, 0, 5, 0, false)]
    [InlineData(5, 0, 4, 0, 5, 0, false)]
    [InlineData(3, 0, 2, 0, 5, 0, false)]
    [InlineData(2, 3, 4, 0, 5, 0, false)]
    [InlineData(2, -1, 4, 0, 5, 0, false)]
    [InlineData(2, 0, 4, 10001, 5, 0, false)]
    [InlineData(2, 0, 4, -1, 5, 0, false)]
    [InlineData(2, 0, 4, 0, 4, 0, false)]
    [InlineData(2, 0, 4, 0, 241, 0, false)]
    [InlineData(2, 0, 4, 0, 5, 11, false)]
    [InlineData(2, 0, 4, 0, 5, -1, false)]
    public void Limits(int capacity, int occupied, int authorized, int price, int duration, int wait, bool expected) =>
        Assert.Equal(expected, TripScheduleRules.ValidLimits(capacity, occupied, authorized, price, duration, wait));

    [Theory]
    [InlineData(74, "d1", "v2", true)]
    [InlineData(74, "d2", "v1", true)]
    [InlineData(75, "d1", "v2", false)]
    [InlineData(75, "d2", "v1", false)]
    [InlineData(0, "d2", "v2", false)]
    [InlineData(-74, "d1", "v1", true)]
    [InlineData(-75, "d1", "v1", false)]
    public void ResourceInterval(int minute, string driver, string vehicle, bool expected)
    {
        var a = Window(0);
        var b = Window(minute, driver, vehicle);
        Assert.Equal(expected, TripScheduleRules.Incompatible(a, b));
        Assert.Equal(expected, TripScheduleRules.Incompatible(b, a));
    }

    [Fact]
    public void RejectsInvalidWindow() => Assert.Throws<ArgumentException>(() =>
        TripScheduleRules.Incompatible(Window(0), new TripWindow("d1", "v1", Now, 0)));

    [Fact]
    public void PilotCivilTimeConvertsToUtc() => Assert.Equal(Now,
        TripScheduleRules.ResolveDeparture("2026-12-01", "06:00", TripScheduleRules.PilotZone));

    [Theory]
    [InlineData("2026-02-30", "08:00", "America/Mexico_City")]
    [InlineData("2026-12-01", "24:00", "America/Mexico_City")]
    [InlineData("2026-12-01", "8:00", "America/Mexico_City")]
    [InlineData("2026-12-01", "08:00", "UTC")]
    public void InvalidCivilTime(string date, string time, string zone) =>
        Assert.Throws<ArgumentException>(() => TripScheduleRules.ResolveDeparture(date, time, zone));

    [Fact]
    public void RecurrenceRules()
    {
        Assert.True(TripScheduleRules.ValidRecurrence(true, new[] { "MON", "SUN" }));
        Assert.True(TripScheduleRules.ValidRecurrence(false, Array.Empty<string>()));
        Assert.False(TripScheduleRules.ValidRecurrence(true, Array.Empty<string>()));
        Assert.False(TripScheduleRules.ValidRecurrence(true, new[] { "SUN", "SUN" }));
        Assert.False(TripScheduleRules.ValidRecurrence(true, new[] { "XXX" }));
        Assert.False(TripScheduleRules.ValidRecurrence(false, new[] { "MON" }));
    }

    [Theory]
    [InlineData(CandidateTripState.Cancelled, CandidateBookingReason.Cancelled)]
    [InlineData(CandidateTripState.Completed, CandidateBookingReason.Completed)]
    [InlineData(CandidateTripState.Prepared, CandidateBookingReason.Prepared)]
    [InlineData(CandidateTripState.Discarded, CandidateBookingReason.Discarded)]
    public void NonBookableStates(CandidateTripState state, CandidateBookingReason expected) =>
        Assert.Equal(expected, TripScheduleRules.Evaluate(state, new(4, 0), Now.AddHours(1), Now, true, true));

    [Fact]
    public void CutoffAndHorizon()
    {
        CandidateBookingReason At(DateTimeOffset when) => TripScheduleRules.Evaluate(
            CandidateTripState.Scheduled, new(4, 0), when, Now, true, true);
        Assert.Equal(CandidateBookingReason.BookingClosed, At(Now.AddMinutes(10)));
        Assert.Equal(CandidateBookingReason.None, At(Now.AddMinutes(10).AddTicks(1)));
        Assert.Equal(CandidateBookingReason.None, At(Now.AddDays(30)));
        Assert.Equal(CandidateBookingReason.OutsideHorizon, At(Now.AddDays(30).AddTicks(1)));
    }

    [Fact]
    public void AvailabilityFailsClosed()
    {
        CandidateBookingReason At(TripCapacity seats, bool eligible, bool reconciled) =>
            TripScheduleRules.Evaluate(CandidateTripState.Scheduled, seats, Now.AddHours(1), Now, eligible, reconciled);
        Assert.Equal(CandidateBookingReason.NoSeats, At(new(4, 4), true, true));
        Assert.Equal(CandidateBookingReason.HistoricalCapacityUnresolved, At(new(4, 5), true, true));
        Assert.Equal(CandidateBookingReason.HistoricalCapacityUnresolved, At(new(4, 0), true, false));
        Assert.Equal(CandidateBookingReason.NotEligible, At(new(4, 0), false, true));
    }
}
