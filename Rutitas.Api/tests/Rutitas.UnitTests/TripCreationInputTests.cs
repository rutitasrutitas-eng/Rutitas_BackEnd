using Rutitas.Application.RecurringTrips;
using Rutitas.Application.RecurringPublications;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class TripCreationInputTests
{
    private const string Fields = "\"serviceDate\":\"2026-12-20\",\"departureLocalTime\":\"08:30\",\"capacity\":2,\"operationalDurationMinutes\":60,\"waitMinutes\":5,\"pricePerSeat\":{\"amountMinor\":1200,\"currency\":\"MXN\"},\"vehicleId\":\"vehicle1\",\"pickupPointIds\":[\"pickup1\"]";

    [Fact]
    public void PreparedModeRequiresAReplacementReference()
    {
        var request = TripCreationJsonInput.Parse("{" + Fields
            + ",\"mode\":\"PREPARED\",\"replacesTripInstanceId\":\"trip-original\"}");
        Assert.Equal("PREPARED", request.Mode);
        Assert.Equal("trip-original", request.ReplacesTripInstanceId);
    }

    [Theory]
    [InlineData("SCHEDULED", null)]
    [InlineData("PREPARED", "trip-original")]
    public void ValidModesHaveConsistentReplacementLink(string mode, string? replacement)
    {
        var suffix = replacement is null ? string.Empty : ",\"replacesTripInstanceId\":\"" + replacement + "\"";
        var request = TripCreationJsonInput.Parse("{" + Fields + ",\"mode\":\"" + mode + "\"" + suffix + "}");
        Assert.Equal(mode, request.Mode);
        Assert.Equal(replacement, request.ReplacesTripInstanceId);
    }

    [Theory]
    [InlineData("""{"serviceDate":"2026-12-20","departureLocalTime":"08:30","capacity":2,"operationalDurationMinutes":60,"waitMinutes":5,"pricePerSeat":{"amountMinor":1200,"currency":"MXN"},"vehicleId":"vehicle1","pickupPointIds":["pickup1"],"mode":"PREPARED"}""")]
    [InlineData("""{"serviceDate":"2026-12-20","departureLocalTime":"08:30","capacity":2,"operationalDurationMinutes":60,"waitMinutes":5,"pricePerSeat":{"amountMinor":1200,"currency":"MXN"},"vehicleId":"vehicle1","pickupPointIds":["pickup1"],"mode":"SCHEDULED","replacesTripInstanceId":"trip-original"}""")]
    [InlineData("""{"serviceDate":"2026-12-20","departureLocalTime":"08:30","capacity":2,"operationalDurationMinutes":60,"waitMinutes":5,"pricePerSeat":{"amountMinor":1200,"currency":"MXN"},"vehicleId":"vehicle1","pickupPointIds":["pickup1"],"mode":"OTHER"}""")]
    public void RejectsInvalidModeAndLinkCombinations(string json)
    {
        var error = Assert.Throws<PublicationRuleException>(() => TripCreationJsonInput.Parse(json));
        Assert.Equal("INVALID_REQUEST", error.Code);
        Assert.Equal(400, error.Status);
    }
}
