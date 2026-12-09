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
