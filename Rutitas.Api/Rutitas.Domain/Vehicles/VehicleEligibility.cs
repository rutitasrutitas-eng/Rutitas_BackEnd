namespace Rutitas.Domain.Vehicles;

// Candidate persistence projection for a vehicle. Registration, accreditation and
// revocation are part of the 005-conductores-documentos concept; the concrete document
// review workflow is still unratified. This record is the server-side source for trip
// eligibility and never trusts a client-declared vehicle.
public sealed record VehicleRecord(
    string VehicleId,
    string OwnerId,
    string Make,
    string Model,
    string Color,
    int EnabledPassengerSeats,
    string Status,
    int DeclaredPassengerSeats = 0,
    long Version = 1);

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

public enum VehicleWriteDecision
{
    Ok,
    NotFound,
    VersionConflict,
    NotEditable,
    InvalidFields,
    InvalidSeats
}

public sealed record VehicleWriteResult(VehicleWriteDecision Decision, VehicleRecord? Vehicle)
{
    public bool Ok => Decision == VehicleWriteDecision.Ok;
}

// Candidate state names. Only `verified` makes a vehicle eligible for new trips; an
// owner can revoke at any time and loses eligibility immediately. No state change here
// grants accreditation by itself.
public static class VehicleStates
{
    public const string PendingReview = "pending_review";
    public const string Verified = "verified";
    public const string Rejected = "rejected";
    public const string Inactive = "inactive";
}

// Pure registration and accreditation rules. Persistence, document review, identity
// proof and the real operator workflow remain pending human approval.
public static class VehicleRegistryRules
{
    public const int MinPassengerSeats = 1;
    public const int MaxPassengerSeats = 4;
    public const int MaxMakeLength = 80;
    public const int MaxModelLength = 80;
    public const int MaxColorLength = 60;
    public const int MaxReviewNoteLength = 500;

    public static bool ValidPublicFields(string? make, string? model, string? color) =>
        make is not null && make.Trim().Length is >= 1 and <= MaxMakeLength &&
        model is not null && model.Trim().Length is >= 1 and <= MaxModelLength &&
        color is not null && color.Trim().Length is >= 1 and <= MaxColorLength;

    public static bool ValidDeclaredSeats(int seats) =>
        seats is >= MinPassengerSeats and <= MaxPassengerSeats;

    public static bool ValidEnabledSeats(int declared, int enabled) =>
        enabled is >= MinPassengerSeats and <= MaxPassengerSeats && enabled <= declared;

    // The owner may correct data while the vehicle is pending or rejected. A verified
    // vehicle must be revoked (or corrected by an authorized reviewer) instead, so an
    // edit never silently keeps an accreditation that no longer matches the vehicle.
    public static bool Editable(string status) =>
        status is VehicleStates.PendingReview or VehicleStates.Rejected;

    public static bool CanAccredit(string currentStatus, string requestedStatus) =>
        requestedStatus switch
        {
            VehicleStates.Verified => currentStatus is VehicleStates.PendingReview
                or VehicleStates.Rejected or VehicleStates.Verified,
            VehicleStates.Rejected => currentStatus != VehicleStates.Inactive,
            VehicleStates.Inactive => currentStatus != VehicleStates.Inactive,
            _ => false
        };
}

// Pure eligibility rule. Callers must obtain the record from a server-side source; the
// request body never supplies make, model, color, seats or status.
public static class VehicleEligibility
{
    public const int MinPassengerSeats = VehicleRegistryRules.MinPassengerSeats;
    public const int MaxPassengerSeats = VehicleRegistryRules.MaxPassengerSeats;
    public const string VerifiedStatus = VehicleStates.Verified;

    public static VehicleEligibilityResult Evaluate(VehicleRecord? vehicle, string driverId,
        int requestedCapacity)
    {
        if (vehicle is null)
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotFound, null);

        if (!string.Equals(vehicle.OwnerId, driverId, StringComparison.Ordinal))
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotOwner, null);

        if (!string.Equals(vehicle.Status, VerifiedStatus, StringComparison.Ordinal))
            return new VehicleEligibilityResult(VehicleEligibilityDecision.NotVerified, null);

        if (vehicle.EnabledPassengerSeats is < MinPassengerSeats or > MaxPassengerSeats)
            return new VehicleEligibilityResult(VehicleEligibilityDecision.InvalidSeats, null);

        if (!VehicleRegistryRules.ValidPublicFields(vehicle.Make, vehicle.Model, vehicle.Color))
            return new VehicleEligibilityResult(VehicleEligibilityDecision.InvalidPublicFields, null);

        if (requestedCapacity is < MinPassengerSeats or > MaxPassengerSeats
            || requestedCapacity > vehicle.EnabledPassengerSeats)
            return new VehicleEligibilityResult(VehicleEligibilityDecision.CapacityExceeded, null);

        return new VehicleEligibilityResult(VehicleEligibilityDecision.Eligible, vehicle);
    }
}
