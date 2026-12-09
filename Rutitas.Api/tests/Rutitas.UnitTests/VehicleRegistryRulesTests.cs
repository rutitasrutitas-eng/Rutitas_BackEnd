using Rutitas.Application.Vehicles;
using Rutitas.Domain.Vehicles;
using Xunit;

namespace Rutitas.UnitTests;

// Candidate registry rules and strict parsers. These pin the boundary that a driver cannot
// grant status or accredited seats from the request body.
public sealed class VehicleRegistryRulesTests
{
    [Fact]
    public void PublicFieldsAcceptTrimmedContractLimits()
    {
        Assert.True(VehicleRegistryRules.ValidPublicFields("Nissan", "Versa", "Gris"));
        Assert.True(VehicleRegistryRules.ValidPublicFields(new string('a', 80), new string('b', 80), new string('c', 60)));
    }

    [Theory]
    [InlineData("", "Versa", "Gris")]
    [InlineData("Nissan", " ", "Gris")]
    [InlineData("Nissan", "Versa", "")]
    public void EmptyPublicFieldsAreRejected(string make, string model, string color)
    {
        Assert.False(VehicleRegistryRules.ValidPublicFields(make, model, color));
    }

    [Fact]
    public void OverlongPublicFieldsAreRejected()
    {
        Assert.False(VehicleRegistryRules.ValidPublicFields(new string('a', 81), "Versa", "Gris"));
        Assert.False(VehicleRegistryRules.ValidPublicFields("Nissan", new string('a', 81), "Gris"));
        Assert.False(VehicleRegistryRules.ValidPublicFields("Nissan", "Versa", new string('a', 61)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(4, true)]
    [InlineData(0, false)]
    [InlineData(5, false)]
    public void DeclaredSeatsStayInsideContractRange(int seats, bool valid)
    {
        Assert.Equal(valid, VehicleRegistryRules.ValidDeclaredSeats(seats));
    }

    [Theory]
    [InlineData(4, 4, true)]
    [InlineData(4, 3, true)]
    [InlineData(3, 4, false)]
    [InlineData(4, 0, false)]
    [InlineData(4, 5, false)]
    public void AccreditedSeatsCannotExceedDeclaredSeats(int declared, int enabled, bool valid)
    {
        Assert.Equal(valid, VehicleRegistryRules.ValidEnabledSeats(declared, enabled));
    }

    [Theory]
    [InlineData("pending_review", true)]
    [InlineData("rejected", true)]
    [InlineData("verified", false)]
    [InlineData("inactive", false)]
    public void OnlyPendingOrRejectedVehiclesAreDriverEditable(string status, bool editable)
    {
        Assert.Equal(editable, VehicleRegistryRules.Editable(status));
    }

    [Theory]
    [InlineData("pending_review", "verified", true)]
    [InlineData("rejected", "verified", true)]
    [InlineData("verified", "verified", true)]
    [InlineData("inactive", "verified", false)]
    [InlineData("verified", "inactive", true)]
    [InlineData("inactive", "rejected", false)]
    [InlineData("pending_review", "pending_review", false)]
    public void AccreditationTransitionsAreBounded(string current, string requested, bool allowed)
    {
        Assert.Equal(allowed, VehicleRegistryRules.CanAccredit(current, requested));
    }

    [Fact]
    public void RegisterParserAcceptsOnlyDriverFields()
    {
        var input = VehicleJsonInput.ParseRegister(
            """{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3}""");
        Assert.Equal("Nissan", input.Make);
        Assert.Equal(3, input.DeclaredPassengerSeats);
    }

    [Theory]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3,"status":"verified"}""")]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3,"enabledPassengerSeats":4}""")]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3,"ownerUserId":"other"}""")]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris"}""")]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":null}""")]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":0}""")]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":5}""")]
    [InlineData("""{"make":"Nissan","make":"Versa","color":"Gris","declaredPassengerSeats":3}""")]
    public void RegisterParserRejectsSelfAccreditationAndMalformedBodies(string json)
    {
        var error = Assert.Throws<VehicleRuleException>(() => VehicleJsonInput.ParseRegister(json));
        Assert.Equal(400, error.Status);
        Assert.Equal("INVALID_REQUEST", error.Code);
    }

    [Fact]
    public void UpdateParserRequiresVersionAndOneEditableField()
    {
        var input = VehicleJsonInput.ParseUpdate("""{"expectedVersion":2,"color":"Azul"}""");
        Assert.Equal(2, input.ExpectedVersion);
        Assert.Equal("Azul", input.Color);
        Assert.Null(input.Make);

        Assert.Throws<VehicleRuleException>(() => VehicleJsonInput.ParseUpdate("""{"expectedVersion":2}"""));
        Assert.Throws<VehicleRuleException>(() => VehicleJsonInput.ParseUpdate("""{"color":"Azul"}"""));
        Assert.Throws<VehicleRuleException>(
            () => VehicleJsonInput.ParseUpdate("""{"expectedVersion":2,"status":"verified"}"""));
    }

    [Fact]
    public void AccreditationParserRequiresSeatsForVerification()
    {
        var verified = VehicleJsonInput.ParseAccreditation(
            """{"expectedVersion":1,"status":"verified","enabledPassengerSeats":3}""");
        Assert.Equal("verified", verified.Status);
        Assert.Equal(3, verified.EnabledPassengerSeats);

        var rejected = VehicleJsonInput.ParseAccreditation(
            """{"expectedVersion":1,"status":"rejected","reviewNote":"Plazas no coinciden"}""");
        Assert.Null(rejected.EnabledPassengerSeats);

        Assert.Throws<VehicleRuleException>(() => VehicleJsonInput.ParseAccreditation(
            """{"expectedVersion":1,"status":"verified"}"""));
        Assert.Throws<VehicleRuleException>(() => VehicleJsonInput.ParseAccreditation(
            """{"expectedVersion":1,"status":"pending_review"}"""));
        Assert.Throws<VehicleRuleException>(() => VehicleJsonInput.ParseAccreditation(
            """{"expectedVersion":1,"status":"verified","enabledPassengerSeats":5}"""));
    }
}
