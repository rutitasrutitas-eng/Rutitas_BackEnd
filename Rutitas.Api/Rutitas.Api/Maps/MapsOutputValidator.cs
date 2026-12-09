using Rutitas.Application.Maps;

namespace Rutitas.Api.Maps;

public static class MapsOutputValidator
{
    private const int MaxRoutePoints = 100_000;

    public static void ValidatePlace(
        Place place,
        string provider,
        bool requireProviderId = true)
    {
        if (place is null)
        {
            throw new MapsProviderException();
        }

        if (provider == MapsProviders.Mock)
        {
            if (place.ProviderId is null ||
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
        }
        else if (provider == MapsProviders.AzureMaps)
        {
            if ((requireProviderId &&
                 !ValidText(place.ProviderId, 1, 256)) ||
                (place.ProviderId is not null &&
                 !ValidText(place.ProviderId, 1, 256)) ||
                !ValidText(place.Label, 1, 512) ||
                (place.FormattedAddress is not null &&
                 !ValidText(
                     place.FormattedAddress, 1, 512)) ||
                (place.CountryCode is not null &&
                 !ValidCountry(place.CountryCode)) ||
                (place.ResultType is not null &&
                 !ValidText(place.ResultType, 1, 64)))
            {
                throw new MapsProviderException();
            }
        }
        else
        {
            throw new MapsProviderException();
        }

        ValidatePosition(place.Position);
    }

    public static void ValidateSearch(
        IReadOnlyList<Place> places,
        SearchQuery query,
        string provider)
    {
        if (places is null ||
            places.Count > query.Limit)
        {
            throw new MapsProviderException();
        }

        foreach (var place in places)
        {
            ValidatePlace(place, provider);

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
        DirectionsQuery query,
        string provider)
    {
        if (result is null ||
            result.Provider != provider ||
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

        if (provider == MapsProviders.Mock)
        {
            if (coordinates.Length != expected.Count)
                throw new MapsProviderException();

            for (var i = 0; i < coordinates.Length; i++)
            {
                ValidatePair(coordinates[i], expected[i]);
            }

            return;
        }

        if (provider != MapsProviders.AzureMaps ||
            coordinates.Length < 2 ||
            coordinates.Length > MaxRoutePoints)
        {
            throw new MapsProviderException();
        }

        ValidatePair(coordinates[0], query.Origin);
        ValidatePair(
            coordinates[^1], query.Destination);

        foreach (var pair in coordinates)
        {
            if (pair is not { Length: 2 })
                throw new MapsProviderException();

            ValidatePosition(
                new Coordinate(pair[1], pair[0]));
        }
    }

    private static void ValidatePair(
        decimal[] pair,
        Coordinate expected)
    {
        if (pair is not { Length: 2 } ||
            pair[0] != expected.Longitude ||
            pair[1] != expected.Latitude)
        {
            throw new MapsProviderException();
        }
    }

    private static bool ValidText(
        string? value,
        int min,
        int max) =>
        value is not null &&
        value.Length >= min &&
        value.Length <= max &&
        value.Trim().Length >= min &&
        !value.Any(char.IsControl);

    private static bool ValidCountry(
        string value) =>
        value.Length == 2 &&
        value.All(c => c is >= 'A' and <= 'Z');
}
