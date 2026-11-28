namespace Rutitas.Application.Maps;

public sealed record Coordinate(
    decimal Latitude,
    decimal Longitude);

public sealed record Place(
    string? ProviderId,
    string Label,
    string? FormattedAddress,
    Coordinate Position,
    string? CountryCode,
    string? ResultType);

public sealed record SearchQuery(
    string Query,
    int Limit = 5,
    string CountryCode = "MX",
    Coordinate? Position = null);

public sealed record DirectionsQuery(
    Coordinate Origin,
    Coordinate Destination,
    string TravelMode,
    IReadOnlyList<Coordinate>? Waypoints = null,
    DateTimeOffset? DepartAt = null);

public sealed record RouteGeometry(
    string Type,
    decimal[][] Coordinates);

public sealed record DirectionsResult(
    Coordinate Origin,
    Coordinate Destination,
    int DistanceMeters,
    int DurationSeconds,
    RouteGeometry Geometry,
    string Provider,
    DateTimeOffset CalculatedAtUtc);

public sealed class MapsUnavailableException : Exception
{
    public MapsUnavailableException()
        : base("Maps provider unavailable.")
    {
    }
}

public sealed class MapsProviderException : Exception
{
    public MapsProviderException()
        : base("Invalid maps provider response.")
    {
    }
}
