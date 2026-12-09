namespace Rutitas.Domain.Vehicles;

// Candidate persistence projection for a vehicle. The registration workflow (E11/E12 of
// 005-conductores-documentos) remains unimplemented and unratified; this record only lets
// server-side trip writes resolve ownership and capacity from a persistent source instead
// of trusting a client-declared vehicle. Fields mirror the candidate VehiclePublic contract
// plus the owner and review status needed for authorization.
public sealed record VehicleRecord(
    string VehicleId,
    string OwnerId,
    string Make,
    string Model,
    string Color,
    int EnabledPassengerSeats,
    string Status);

public enum VehicleEligibilityDecision
{
    Eligible,
    NotFound,
    NotOwner,
    NotVerified,
    InvalidSeats,
    InvalidPublicFields,
    CapacityExceeded
}

public sealed record VehicleEligibilityResult(VehicleEligibilityDecision Decision, VehicleRecord? Vehicle)
{
    public bool IsEligible => Decision == VehicleEligibilityDecision.Eligible;
}

// Pure rules only. Persistence, registration, documents and review transitions are out of
// scope; callers must obtain the record from a server-side source.
public static class VehicleEligibility
{
    public const int MinPassengerSeats = 1;
    public const int MaxPassengerSeats = 4;
    public const string VerifiedStatus = "verified";

    public static VehicleEligibilityResult Evaluate(VehicleRecord? vehicle, string driverId, int requestedCapacity)
    {
        if (vehicle is null)
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotFound, null);

        if (!string.Equals(vehicle.OwnerId, driverId, StringComparison.Ordinal))
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotOwner, null);

        if (!string.Equals(vehicle.Status, VerifiedStatus, StringComparison.Ordinal))
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotVerified, null);

        if (vehicle.EnabledPassengerSeats is < MinPassengerSeats or > MaxPassengerSeats)
            return new VehicleEligibilityResult(VehicleEligibilityDecision.InvalidSeats, null);

        if (string.IsNullOrWhiteSpace(vehicle.VehicleId)
            || string.IsNullOrWhiteSpace(vehicle.Make) || vehicle.Make.Length > 80
            || string.IsNullOrWhiteSpace(vehicle.Model) || vehicle.Model.Length > 80
            || string.IsNullOrWhiteSpace(vehicle.Color) || vehicle.Color.Length > 60)
            return new VehicleEligibilityResult(VehicleEligibilityDecision.InvalidPublicFields, null);

        if (requestedCapacity is < MinPassengerSeats or > MaxPassengerSeats
            || requestedCapacity > vehicle.EnabledPassengerSeats)
            return new VehicleEligibilityResult(VehicleEligibilityDecision.CapacityExceeded, null);

        return new VehicleEligibilityResult(VehicleEligibilityDecision.Eligible, vehicle);
    }
}
