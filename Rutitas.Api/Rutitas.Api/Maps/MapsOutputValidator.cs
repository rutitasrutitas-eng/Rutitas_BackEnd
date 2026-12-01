using Rutitas.Application.Maps;

namespace Rutitas.Api.Maps;

public static class MapsOutputValidator
{
    public static void ValidatePlace(
        Place place)
    {
        if (place is null ||
            place.ProviderId is null ||
            !place.ProviderId.StartsWith(
                "mock-",
                StringComparison.Ordinal) ||
            place.Label is null ||
            !place.Label.StartsWith(
                "MOCK - ",
                StringComparison.Ordinal) ||
            place.CountryCode != "MX" ||
            place.ResultType != "mock")
        {
            throw new MapsProviderException();
        }

        ValidatePosition(place.Position);
    }

    public static void ValidateSearch(
        IReadOnlyList<Place> places,
        SearchQuery query)
    {
        if (places is null ||
            places.Count > query.Limit)
        {
            throw new MapsProviderException();
        }

        foreach (var place in places)
        {
            ValidatePlace(place);

            if (place.CountryCode !=
                query.CountryCode)
            {
                throw new MapsProviderException();
            }
        }
    }

    private static void ValidatePosition(
        Coordinate? position)
    {
        try
        {
            MapsValidator.ValidateCoordinate(position);
        }
        catch (ArgumentException)
        {
            throw new MapsProviderException();
        }
    }

    public static void ValidateDirections(
        DirectionsResult result,
        DirectionsQuery query)
    {
        if (result is null ||
            result.Provider != "mock" ||
            result.DistanceMeters < 1 ||
            result.DurationSeconds < 1 ||
            result.Origin != query.Origin ||
            result.Destination != query.Destination ||
            result.Geometry is null ||
            result.Geometry.Type != "LineString" ||
            result.Geometry.Coordinates is null ||
            result.CalculatedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new MapsProviderException();
        }

        var expected = new List<Coordinate>
        {
            query.Origin
        };

        if (query.Waypoints is not null)
            expected.AddRange(query.Waypoints);

        expected.Add(query.Destination);

        var coordinates =
            result.Geometry.Coordinates;

        if (coordinates.Length != expected.Count)
            throw new MapsProviderException();

        for (var i = 0; i < coordinates.Length; i++)
        {
            var pair = coordinates[i];

            if (pair is not { Length: 2 } ||
                pair[0] != expected[i].Longitude ||
                pair[1] != expected[i].Latitude)
            {
                throw new MapsProviderException();
            }
        }
    }
}
