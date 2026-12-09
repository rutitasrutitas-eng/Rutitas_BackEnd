using Rutitas.Domain.Vehicles;

namespace Rutitas.Application.Interfaces;

// Server-side source of vehicle ownership and capacity. The concrete adapter is candidate
// persistence (collection `vehicles`); registration and review workflows remain pending.
public interface IVehicleEligibilityAuthority
{
    Task<VehicleEligibilityResult> ResolveAsync(
        string driverId,
        string vehicleId,
        int requestedCapacity,
        CancellationToken cancellationToken = default);
}

// Candidate persistent registry for driver vehicles. The owner always comes from the
// validated JWT; accreditation is a separate authorized operation, never a driver write.
public interface IVehicleRegistry
{
    Task<VehicleRecord?> FindOwnedAsync(
        string ownerId, string vehicleId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VehicleRecord>> ListOwnedAsync(
        string ownerId, bool eligibleOnly, CancellationToken cancellationToken = default);

    Task<VehicleRecord> RegisterAsync(
        string ownerId, string make, string model, string color, int declaredPassengerSeats,
        DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<VehicleWriteResult> UpdateAsync(
        string ownerId, string vehicleId, long expectedVersion,
        string? make, string? model, string? color, int? declaredPassengerSeats,
        DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<VehicleWriteResult> RevokeAsync(
        string ownerId, string vehicleId, DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<VehicleRecord> Items, long Total)> ListForReviewAsync(
        string? status, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<VehicleWriteResult> AccreditAsync(
        string reviewerId, string vehicleId, long expectedVersion, string status,
        int? enabledPassengerSeats, string? reviewNote, DateTimeOffset now,
        CancellationToken cancellationToken = default);
}
