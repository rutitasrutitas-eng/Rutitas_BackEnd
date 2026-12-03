namespace Rutitas.RouteRecommender.Models;

/// <summary>Passenger's search intent. Time is an instant with an explicit UTC offset.</summary>
public sealed record RecommendationRequest(
    GeoPoint Origin,
    GeoPoint Destination,
    DateTimeOffset DesiredDeparture,
    int RequiredSeats);
