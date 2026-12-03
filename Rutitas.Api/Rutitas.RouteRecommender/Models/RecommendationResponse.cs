namespace Rutitas.RouteRecommender.Models;

public sealed record RecommendationResponse(
    IReadOnlyList<TripRecommendation> Recommendations,
    string AlgorithmVersion);

public sealed record TripRecommendation(
    string TripId,
    double Score,
    double PickupDistanceKm,
    double DropoffDistanceKm,
    double DepartureDifferenceMinutes,
    int AvailableSeats,
    IReadOnlyList<string> Reasons,
    string AlgorithmVersion);
