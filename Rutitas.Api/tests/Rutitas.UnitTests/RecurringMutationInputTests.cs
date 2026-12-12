using Rutitas.Application.RecurringTrips;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class RecurringMutationInputTests
{
    [Fact]
    public void ParsesEditWithEverySupportedField()
    {
        var request = RecurringMutationJsonInput.ParseEdit(
            """{"expectedVersion":3,"command":"EDIT","serviceDate":"2026-12-20","departureLocalTime":"08:30","capacity":2,"operationalDurationMinutes":90,"waitMinutes":5,"pricePerSeat":{"amountMinor":1500,"currency":"MXN"},"vehicleId":"vehicle1","pickupPointIds":["pickup1","pickup2"]}""");
        Assert.Equal(3, request.ExpectedVersion);
        Assert.Equal("EDIT", request.Command);
        Assert.Equal("2026-12-20", request.Fields.ServiceDate);
        Assert.Equal("08:30", request.Fields.DepartureLocalTime);
        Assert.Equal(2, request.Fields.Capacity);
        Assert.Equal(90, request.Fields.OperationalDurationMinutes);
        Assert.Equal(5, request.Fields.WaitMinutes);
        Assert.Equal(1500, request.Fields.PricePerSeat!.AmountMinor);
        Assert.Equal("vehicle1", request.Fields.VehicleId);
        Assert.Equal(new[] { "pickup1", "pickup2" }, request.Fields.PickupPointIds);
    }

    [Theory]
    [InlineData("""{"expectedVersion":1,"command":"EDIT"}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","capacity":0}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","capacity":5}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","operationalDurationMinutes":4}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","operationalDurationMinutes":241}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","waitMinutes":11}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","pricePerSeat":{"amountMinor":10001,"currency":"MXN"}}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","pricePerSeat":{"amountMinor":100,"currency":"USD"}}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","serviceDate":"20-12-2026"}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","departureLocalTime":"8:30"}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","unknown":true}""")]
    [InlineData("""{"expectedVersion":1,"command":"EDIT","capacity":null}""")]
    [InlineData("""{"expectedVersion":0,"command":"EDIT","capacity":1}""")]
    [InlineData("""{"expectedVersion":1,"command":"UNKNOWN","capacity":1}""")]
    [InlineData("""[]""")]
    public void RejectsInvalidEdit(string json) =>
        Assert.Throws<ArgumentException>(() => RecurringMutationJsonInput.ParseEdit(json));

    [Theory]
    [InlineData("ACTIVATE")]
    [InlineData("DISCARD")]
    public void ParsesRescheduleTransitionsWithoutAcceptingExtraFields(string command)
    {
        var request = RecurringMutationJsonInput.ParseEdit(
            $$"""{"expectedVersion":2,"command":"{{command}}"}""");
        Assert.Equal(2, request.ExpectedVersion);
        Assert.Equal(command, request.Command);
    }

    [Theory]
    [InlineData("""{"expectedVersion":2,"command":"ACTIVATE","capacity":2}""")]
    [InlineData("""{"expectedVersion":2,"command":"DISCARD","unknown":true}""")]
    [InlineData("""{"expectedVersion":2,"command":"PREPARE"}""")]
    public void RejectsMalformedRescheduleTransitions(string json) =>
        Assert.Throws<ArgumentException>(() => RecurringMutationJsonInput.ParseEdit(json));

    [Fact]
    public void ParsesCancellationWithoutReschedule()
    {
        var request = RecurringMutationJsonInput.ParseCancel(
            """{"expectedVersion":4,"reasonCode":"DRIVER_UNAVAILABLE"}""");
        Assert.Equal(4, request.ExpectedVersion);
        Assert.Equal("DRIVER_UNAVAILABLE", request.ReasonCode);
        Assert.Null(request.ReplacementTripInstanceId);
    }

    [Fact]
    public void RescheduleCancellationRequiresReplacement()
    {
        var request = RecurringMutationJsonInput.ParseCancel(
            """{"expectedVersion":4,"reasonCode":"RESCHEDULE","replacementTripInstanceId":"trip2"}""");
        Assert.Equal("trip2", request.ReplacementTripInstanceId);
    }

    [Theory]
    [InlineData("""{"expectedVersion":1,"reasonCode":"RESCHEDULE"}""")]
    [InlineData("""{"expectedVersion":1,"reasonCode":"OTHER","replacementTripInstanceId":"trip2"}""")]
    [InlineData("""{"expectedVersion":1,"reasonCode":"UNKNOWN"}""")]
    [InlineData("""{"expectedVersion":1}""")]
    public void RejectsInvalidCancellation(string json) =>
        Assert.Throws<ArgumentException>(() => RecurringMutationJsonInput.ParseCancel(json));

    [Theory]
    [InlineData("""{"seats":1,"pickupPointId":"pickup1","acceptedConditionsVersion":2}""")]
    [InlineData("""{"seats":4,"pickupPointId":"pickup1","acceptedConditionsVersion":1}""")]
    public void ParsesBookingRequest(string json)
    {
        var request = RecurringMutationJsonInput.ParseBooking(json);
        Assert.InRange(request.Seats, 1, 4);
    }

    [Theory]
    [InlineData("""{"seats":0,"pickupPointId":"pickup1","acceptedConditionsVersion":2}""")]
    [InlineData("""{"seats":5,"pickupPointId":"pickup1","acceptedConditionsVersion":2}""")]
    [InlineData("""{"seats":1,"pickupPointId":"","acceptedConditionsVersion":2}""")]
    [InlineData("""{"seats":1,"pickupPointId":"pickup1","acceptedConditionsVersion":0}""")]
    [InlineData("""{"seats":1,"pickupPointId":"pickup1","acceptedConditionsVersion":2,"extra":true}""")]
    [InlineData("""{"seats":1,"pickupPointId":"pickup1"}""")]
    public void RejectsInvalidBooking(string json) =>
        Assert.Throws<ArgumentException>(() => RecurringMutationJsonInput.ParseBooking(json));
}
