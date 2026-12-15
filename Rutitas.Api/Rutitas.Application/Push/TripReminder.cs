namespace Rutitas.Application.Push;

public sealed record ReminderBooking(string PassengerId, DateTimeOffset ConfirmedAt, bool IsConfirmed);

public static class TripReminder
{
    public static DateTimeOffset DueAt(DateTimeOffset departure) => departure.AddMinutes(-30);

    // Called by the simulated scheduler with a snapshot of the current trip.
    public static IReadOnlySet<string> Recipients(
        DateTimeOffset scheduledDeparture,
        DateTimeOffset currentDeparture,
        DateTimeOffset now,
        bool isCancelled,
        string driverId,
        IEnumerable<ReminderBooking> bookings)
    {
        var recipients = new HashSet<string>(StringComparer.Ordinal);
        var due = DueAt(currentDeparture);
        if (isCancelled || scheduledDeparture != currentDeparture || now < due || now >= currentDeparture)
            return recipients;

        recipients.Add(driverId);
        foreach (var booking in bookings)
        {
            if (booking.IsConfirmed && booking.ConfirmedAt <= due)
                recipients.Add(booking.PassengerId);
        }
        return recipients;
    }
}
