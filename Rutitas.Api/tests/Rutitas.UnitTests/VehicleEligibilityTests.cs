using Rutitas.Domain.Vehicles;
using Xunit;

namespace Rutitas.UnitTests;

// Candidate vehicle contract: VehiclePublic fields plus owner/review status. The source is
// server-side; these tests pin the authorization and capacity rules only.
public sealed class VehicleEligibilityTests
{
    private static VehicleRecord Vehicle(
        string owner = "driver",
        int seats = 3,
        string status = "verified") =>
        new("v1", owner, "Nissan", "Versa", "Gris", seats, status);

    [Fact]
    public void EligibleOwnerWithEnoughSeatsIsAccepted()
    {
        var result = VehicleEligibility.Evaluate(Vehicle(), "driver", 3);
        Assert.True(result.IsEligible);
        Assert.Equal("v1", result.Vehicle!.VehicleId);
    }

    [Fact]
    public void MaximumContractCapacityIsAccepted()
    {
        var result = VehicleEligibility.Evaluate(Vehicle(seats: 4), "driver", 4);
        Assert.True(result.IsEligible);
    }

    [Fact]
    public void RequestedCapacityAboveAuthorizedSeatsIsRejected()
    {
        var result = VehicleEligibility.Evaluate(Vehicle(seats: 2), "driver", 3);
        Assert.Equal(VehicleEligibilityDecision.CapacityExceeded, result.Decision);
        Assert.Null(result.Vehicle);
    }

    [Fact]
    public void MissingVehicleIsReportedAsNotFound()
    {
        var result = VehicleEligibility.Evaluate(null, "driver", 1);
        Assert.Equal(VehicleEligibilityDecision.NotFound, result.Decision);
    }

    [Fact]
    public void VehicleOwnedByAnotherAccountIsRejected()
    {
        var result = VehicleEligibility.Evaluate(Vehicle(owner: "other"), "driver", 1);
        Assert.Equal(VehicleEligibilityDecision.NotOwner, result.Decision);
    }

    [Theory]
    [InlineData("pending_review")]
    [InlineData("rejected")]
    [InlineData("inactive")]
    [InlineData("Verified")]
    public void NonVerifiedStatusIsRejected(string status)
    {
        var result = VehicleEligibility.Evaluate(Vehicle(status: status), "driver", 1);
        Assert.Equal(VehicleEligibilityDecision.NotVerified, result.Decision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void AuthorizedSeatsOutsideContractRangeAreRejected(int seats)
    {
        var result = VehicleEligibility.Evaluate(Vehicle(seats: seats), "driver", 1);
        Assert.Equal(VehicleEligibilityDecision.InvalidSeats, result.Decision);
    }

    [Theory]
    [InlineData("", "Versa", "Gris")]
    [InlineData("Nissan", " ", "Gris")]
    [InlineData("Nissan", "Versa", "")]
    public void MissingPublicVehicleFieldsAreRejected(string make, string model, string color)
    {
        var result = VehicleEligibility.Evaluate(
            new VehicleRecord("v1", "driver", make, model, color, 3, "verified"), "driver", 1);
        Assert.Equal(VehicleEligibilityDecision.InvalidPublicFields, result.Decision);
    }

    [Fact]
    public void ZeroRequestedCapacityIsRejected()
    {
        var result = VehicleEligibility.Evaluate(Vehicle(), "driver", 0);
        Assert.Equal(VehicleEligibilityDecision.CapacityExceeded, result.Decision);
    }
}
