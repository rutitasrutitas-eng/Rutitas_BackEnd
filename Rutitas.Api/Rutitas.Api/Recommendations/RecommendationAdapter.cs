using Rutitas.RouteRecommender.Models;
using Rutitas.RouteRecommender.Services;

namespace Rutitas.ML03.Preparation;

// INTERNAL projection only. A future authorized Backend repository must produce
// this projection after evaluating persisted authority. Never bind it from HTTP.
public sealed record InternalTripProjection(
    string TripId, GeoPoint Origin, GeoPoint Destination,
    DateTimeOffset Departure, int Capacity, int Occupied, string Status,
    bool VisibleToActor, bool DriverEligible, bool VehicleEligible,
    bool BookingWindowOpen, IReadOnlyList<GeoPoint>? OrderedStops = null);

// Pure adapter. No HTTP controller, MongoDB, JWT validation or real authorization.
public sealed class RecommendationAdapter(IRouteRecommendationService engine)
{
    public RecommendationResponse Recommend(
        RecommendationRequest request,
        IReadOnlyCollection<InternalTripProjection> projections,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(projections);
        if (request.RequiredSeats is < 1 or > 4 ||
            request.DesiredDeparture <= now || now == default)
            throw new ArgumentException("Invalid MVP search parameters.");
        if (projections.Count > 1000)
            throw new ArgumentException("Candidate limit exceeded.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<TripCandidate>();
        foreach (var p in projections)
        {
            if (p is null || string.IsNullOrWhiteSpace(p.TripId) ||
                p.TripId.Length > 128 || !ids.Add(p.TripId))
                throw new InvalidOperationException("Invalid candidate projection.");
            if (p.Capacity is < 1 or > 4 || p.Occupied < 0 || p.Occupied > p.Capacity)
                throw new InvalidOperationException("Inconsistent capacity projection.");
            if (p.Status != "SCHEDULED" || !p.VisibleToActor || !p.DriverEligible ||
                !p.VehicleEligible || !p.BookingWindowOpen || p.Departure <= now ||
                p.Capacity - p.Occupied < request.RequiredSeats)
                continue;
            // No verified departure time at intermediate stops: never infer it.
            var stops = p.OrderedStops?.Select(point => new TripStop(point)).ToArray();
            candidates.Add(new TripCandidate(p.TripId, p.Origin, p.Destination,
                p.Departure, p.Capacity - p.Occupied, TripStatus.Scheduled, stops));
        }
        var result = engine.Recommend(request, candidates);
        var allowed = candidates.ToDictionary(c => c.TripId, StringComparer.Ordinal);
        var returned = new HashSet<string>(StringComparer.Ordinal);
        if (result.AlgorithmVersion != RouteRecommendationService.Version || result.Recommendations.Count > 50)
            throw new InvalidOperationException("Unexpected ranking metadata.");
        foreach (var item in result.Recommendations)
        {
            if (!allowed.TryGetValue(item.TripId, out var c) || !returned.Add(item.TripId) ||
                item.AvailableSeats != c.AvailableSeats || !double.IsFinite(item.Score) ||
                item.Score is < 0 or > 100 || item.AlgorithmVersion != result.AlgorithmVersion ||
                !double.IsFinite(item.PickupDistanceKm) || item.PickupDistanceKm < 0 ||
                !double.IsFinite(item.DropoffDistanceKm) || item.DropoffDistanceKm < 0 ||
                !double.IsFinite(item.DepartureDifferenceMinutes) || item.DepartureDifferenceMinutes < 0)
                throw new InvalidOperationException("Invalid ranking result.");
        }
        return result;
    }
}
