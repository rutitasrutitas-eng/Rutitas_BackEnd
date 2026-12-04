using Rutitas.Domain.RecurringBookings;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class RecurringBookingC01Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static BookingTripFacts Trip() => new("trip1", "driver1", true, Now.AddHours(1), 4, 0,
        true, true, 2, 10000, new[] { "pickup1", "pickup2" });
    private static CandidateBookingRequest Request() => new(1, "pickup1", 2);
    private static ReservationPlan Reserve(BookingTripFacts t, CandidateBookingRequest? r = null,
        string actor = "passenger1", bool eligible = true, bool duplicate = false) =>
        BookingRules.PlanReserve(actor, eligible, t, r ?? Request(), duplicate, Now);
    private static CandidateBookingFacts Booking() => new("booking1", "trip1", "passenger1", CandidateBookingState.Confirmed, 2);
    private static CancellationPlan Cancel(BookingTripFacts t, CandidateBookingFacts? b = null,
        string actor = "passenger1", bool eligible = true) => BookingRules.PlanCancel(actor, eligible, t, b ?? Booking(), Now);

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(4, 10000, 40000)]
    [InlineData(3, 1234, 3702)]
    public void ServerPrice(int seats, int price, int total)
    {
        var plan = Reserve(Trip() with { PriceMinor = price }, Request() with { Seats = seats });
        Assert.Equal(CandidateReservationDecision.Allowed, plan.Decision);
        Assert.NotNull(plan.PriceSnapshot);
        Assert.Equal(total, plan.PriceSnapshot!.TotalMinor);
        Assert.Equal(2L, plan.PriceSnapshot.ConditionsVersion);
    }
    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(5)]
    public void RejectsSeatBounds(int seats) => Assert.Equal(CandidateReservationDecision.InvalidRequest,
        Reserve(Trip(), Request() with { Seats = seats }).Decision);
    [Fact] public void InvalidVersion() => Assert.Equal(CandidateReservationDecision.InvalidRequest,
        Reserve(Trip(), Request() with { AcceptedConditionsVersion = 0 }).Decision);
    [Fact] public void StaleConditions() => Assert.Equal(CandidateReservationDecision.ConditionsChanged,
        Reserve(Trip(), Request() with { AcceptedConditionsVersion = 1 }).Decision);
    [Fact] public void PickupMustBelongToTrip() => Assert.Equal(CandidateReservationDecision.UnknownPickupPoint,
        Reserve(Trip(), Request() with { PickupPointId = "other" }).Decision);
    [Fact] public void DuplicateIsRejected() => Assert.Equal(CandidateReservationDecision.DuplicateActiveBooking,
        Reserve(Trip(), duplicate: true).Decision);
    [Fact] public void InsufficientSeats() => Assert.Equal(CandidateReservationDecision.InsufficientSeats,
        Reserve(Trip() with { OccupiedSeats = 3 }, Request() with { Seats = 2 }).Decision);
    [Fact] public void OrdinaryOccupancyDoesNotInvalidateConditions() => Assert.Equal(CandidateReservationDecision.Allowed,
        Reserve(Trip() with { OccupiedSeats = 3 }).Decision);
    [Fact] public void NonScheduledTrip() => Assert.Equal(CandidateReservationDecision.TripNotBookable,
        Reserve(Trip() with { Scheduled = false }).Decision);
    [Fact] public void IneligibleActor() => Assert.Equal(CandidateReservationDecision.NotEligible,
        Reserve(Trip(), eligible: false).Decision);
    [Fact] public void IneligibleTrip() => Assert.Equal(CandidateReservationDecision.NotEligible,
        Reserve(Trip() with { Eligible = false }).Decision);
    [Fact] public void DriverCannotReserveOwnTripCandidate() => Assert.Equal(CandidateReservationDecision.NotEligible,
        Reserve(Trip(), actor: "driver1").Decision);
    [Fact] public void UnreconciledCapacity() => Assert.Equal(CandidateReservationDecision.HistoricalCapacityUnresolved,
        Reserve(Trip() with { CapacityReconciled = false }).Decision);
    [Fact] public void CorruptCapacity() => Assert.Equal(CandidateReservationDecision.HistoricalCapacityUnresolved,
        Reserve(Trip() with { OccupiedSeats = 5 }).Decision);
    [Fact] public void CorruptPrice() => Assert.Equal(CandidateReservationDecision.HistoricalCapacityUnresolved,
        Reserve(Trip() with { PriceMinor = -1 }).Decision);
    [Fact] public void ExactBookingCutoff() => Assert.Equal(CandidateReservationDecision.BookingClosed,
        Reserve(Trip() with { DepartureUtc = Now.AddMinutes(10) }).Decision);
    [Fact] public void BeforeBookingCutoff() => Assert.Equal(CandidateReservationDecision.Allowed,
        Reserve(Trip() with { DepartureUtc = Now.AddMinutes(10).AddTicks(1) }).Decision);
    [Fact] public void ExactHorizon() => Assert.Equal(CandidateReservationDecision.Allowed,
        Reserve(Trip() with { DepartureUtc = Now.AddDays(30) }).Decision);
    [Fact] public void BeyondHorizon() => Assert.Equal(CandidateReservationDecision.OutsideHorizon,
        Reserve(Trip() with { DepartureUtc = Now.AddDays(30).AddTicks(1) }).Decision);
    [Fact] public void CancellationAfterNewBookingCutoffRestoresExactSeats()
    {
        var p = Cancel(Trip() with { OccupiedSeats = 2, DepartureUtc = Now.AddMinutes(1) });
        Assert.Equal(CandidateReservationDecision.Allowed, p.Decision);
        Assert.Equal(2, p.RestoreSeats);
    }
    [Fact] public void CancellationAtDepartureRejected() => Assert.Equal(CandidateReservationDecision.BookingClosed,
        Cancel(Trip() with { OccupiedSeats = 2, DepartureUtc = Now }).Decision);
    [Fact] public void CancellationByForeignActorDoesNotLeak()
    {
        var p = Cancel(Trip() with { OccupiedSeats = 2 }, actor: "other");
        Assert.Equal(CandidateReservationDecision.NotFound, p.Decision);
        Assert.Equal(0, p.RestoreSeats);
    }
    [Fact] public void AlreadyCancelledNeverRestoresAgain()
    {
        var p = Cancel(Trip(), Booking() with { State = CandidateBookingState.Cancelled });
        Assert.Equal(CandidateReservationDecision.AlreadyCancelled, p.Decision);
        Assert.Equal(0, p.RestoreSeats);
    }
    [Fact] public void InconsistentCancellationFailsClosed()
    {
        var p = Cancel(Trip() with { OccupiedSeats = 1 });
        Assert.Equal(CandidateReservationDecision.HistoricalCapacityUnresolved, p.Decision);
        Assert.Equal(0, p.RestoreSeats);
    }
    [Fact] public void CancellationCannotCrossTrip() => Assert.Equal(CandidateReservationDecision.NotFound,
        Cancel(Trip() with { OccupiedSeats = 2 }, Booking() with { TripInstanceId = "trip2" }).Decision);
    [Fact] public void IneligibleCancellationActor() => Assert.Equal(CandidateReservationDecision.NotEligible,
        Cancel(Trip() with { OccupiedSeats = 2 }, eligible: false).Decision);
}
