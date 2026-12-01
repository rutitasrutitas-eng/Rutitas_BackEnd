using System.Text.Json.Serialization;
using Rutitas.Application.Maps;

namespace Rutitas.Api.Maps;

[JsonUnmappedMemberHandling(
    JsonUnmappedMemberHandling.Disallow)]
public sealed class CoordinateDto
{
    [JsonRequired]
    [JsonPropertyName("latitude")]
    public decimal Latitude { get; init; }

    [JsonRequired]
    [JsonPropertyName("longitude")]
    public decimal Longitude { get; init; }

    public Coordinate ToModel() =>
        new(Latitude, Longitude);
}

[JsonUnmappedMemberHandling(
    JsonUnmappedMemberHandling.Disallow)]
public sealed class DirectionsRequestDto
{
    [JsonRequired]
    [JsonPropertyName("origin")]
    public CoordinateDto? Origin { get; init; }

    [JsonRequired]
    [JsonPropertyName("destination")]
    public CoordinateDto? Destination { get; init; }

    [JsonRequired]
    [JsonPropertyName("travelMode")]
    public string? TravelMode { get; init; }

    [JsonPropertyName("waypoints")]
    public CoordinateDto?[]? Waypoints { get; init; }

    [JsonPropertyName("departAt")]
    public DateTimeOffset? DepartAt { get; init; }

    public DirectionsQuery ToModel()
    {
        if (Origin is null ||
            Destination is null ||
            TravelMode is null)
        {
            throw new ArgumentException(
                "Invalid directions request.");
        }

        if (Waypoints is { Length: > 8 } ||
            Waypoints?.Any(point => point is null) == true)
        {
            throw new ArgumentException(
                "Invalid waypoints.");
        }

        return new DirectionsQuery(
            Origin.ToModel(),
            Destination.ToModel(),
            TravelMode,
            Waypoints?
                .Select(point => point!.ToModel())
                .ToArray(),
            DepartAt);
    }
}
