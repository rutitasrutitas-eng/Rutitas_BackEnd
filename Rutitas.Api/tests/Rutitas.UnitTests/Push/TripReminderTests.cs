using Rutitas.Application.Push;
using Xunit;

namespace Rutitas.UnitTests.Push;

public class TripReminderTests
{
    private static readonly DateTimeOffset Departure = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Due = Departure.AddMinutes(-30);

    [Fact]
    public void SelectsDriverAndDistinctPassengersConfirmedByTheCutoff()
    {
        ReminderBooking[] bookings = [
            new("p", Due, true), new("p", Due.AddMinutes(-1), true),
            new("late", Due.AddSeconds(1), true), new("cancelled", Due, false)
        ];
        var result = TripReminder.Recipients(Departure, Departure, Due.AddSeconds(2), false, "driver", bookings);
        Assert.True(result.SetEquals(["driver", "p"]));
    }

    [Theory]
    [InlineData(-31, false)]
    [InlineData(0, false)]
    [InlineData(-30, true)]
    public void SkipsEarlyDepartedOrCancelledTrip(int minutes, bool cancelled)
    {
        Assert.Empty(TripReminder.Recipients(Departure, Departure, Departure.AddMinutes(minutes),
            cancelled, "driver", []));
    }

    [Fact]
    public void RescheduledDepartureReplacesTheOldReminderTime()
    {
        var revised = Departure.AddHours(1);
        Assert.Equal(revised.AddMinutes(-30), TripReminder.DueAt(revised));
        Assert.Empty(TripReminder.Recipients(Departure, revised, TripReminder.DueAt(revised), false, "driver", []));
        Assert.Contains("driver", TripReminder.Recipients(revised, revised, TripReminder.DueAt(revised),
            false, "driver", []));
    }
}
