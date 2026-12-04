namespace Rutitas.RouteRecommender.Models;

/// <summary>Only route information required by the recommender. No user or driver fields.</summary>
public sealed record TripCandidate(
    string TripId,
    GeoPoint Origin,
    GeoPoint Destination,
    DateTimeOffset Departure,
    int AvailableSeats,
    TripStatus Status,
    IReadOnlyList<TripStop>? Stops = null);

public sealed record TripStop(GeoPoint Location, DateTimeOffset? Departure = null);

public enum TripStatus { Scheduled, InProgress, Completed, Cancelled }
