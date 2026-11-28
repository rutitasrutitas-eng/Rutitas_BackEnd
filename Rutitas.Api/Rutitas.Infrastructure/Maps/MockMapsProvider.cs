using Rutitas.Application.Maps;

namespace Rutitas.Infrastructure.Maps;

public sealed class MockMapsProvider : IMapsProvider
{
    private readonly TimeProvider _clock;

    // Fictional fixtures. Not real addresses or POIs.
    private static readonly Place[] Fixtures =
    [
        new(
            "mock-001",
            "MOCK - Punto A",
            "Direccion sintetica A",
            new Coordinate(20.0000m, -99.0000m),
            "MX",
            "mock"),

        new(
            "mock-002",
            "MOCK - Punto B",
            "Direccion sintetica B",
            new Coordinate(20.0100m, -99.0100m),
            "MX",
            "mock"),

        new(
            "mock-003",
            "MOCK - Punto C",
            "Direccion sintetica C",
            new Coordinate(20.0200m, -99.0200m),
            "MX",
            "mock")
    ];

    public MockMapsProvider(TimeProvider clock)
    {
        _clock = clock;
    }

    public Task<IReadOnlyList<Place>> SearchAsync(
        SearchQuery query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        MapsValidator.ValidateSearch(query);

        var text = query.Query.Trim();

        var results = Fixtures
            .Where(place =>
                place.CountryCode == query.CountryCode &&
                (
                    place.Label.Contains(
                        text,
                        StringComparison.OrdinalIgnoreCase) ||
                    place.FormattedAddress!.Contains(
                        text,
                        StringComparison.OrdinalIgnoreCase)
                ))
            .OrderBy(place =>
                query.Position is null
                    ? 0d
                    : Distance(
                        query.Position,
                        place.Position))
            .ThenBy(
                place => place.ProviderId,
                StringComparer.Ordinal)
            .Take(query.Limit)
            .ToArray();

        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult<IReadOnlyList<Place>>(
            results);
    }

    public Task<Place?> GeocodeAsync(
        string address,
        string countryCode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        MapsValidator.ValidateGeocode(
            address,
            countryCode);

        var text = address.Trim();

        var result = Fixtures.FirstOrDefault(place =>
            place.CountryCode == countryCode &&
            (
                string.Equals(
                    place.Label,
                    text,
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    place.FormattedAddress,
                    text,
                    StringComparison.OrdinalIgnoreCase)
            ));

        return Task.FromResult<Place?>(result);
    }

    public Task<Place?> ReverseGeocodeAsync(
        Coordinate position,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        MapsValidator.ValidateCoordinate(position);

        var result = Fixtures
            .Select(place => new
            {
                Place = place,
                Meters = Distance(
                    position,
                    place.Position)
            })
            .Where(item => item.Meters <= 1000d)
            .OrderBy(item => item.Meters)
            .ThenBy(
                item => item.Place.ProviderId,
                StringComparer.Ordinal)
            .FirstOrDefault();

        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult<Place?>(
            result?.Place);
    }

    public Task<DirectionsResult?> DirectionsAsync(
        DirectionsQuery query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        MapsValidator.ValidateDirections(query);

        var points = new List<Coordinate>
        {
            query.Origin
        };

        if (query.Waypoints is not null)
        {
            points.AddRange(query.Waypoints);
        }

        points.Add(query.Destination);

        double distance = 0d;

        for (var i = 1; i < points.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            distance += Distance(
                points[i - 1],
                points[i]);
        }

        // A completely stationary route has no result.
        if (distance <= 0d)
        {
            return Task.FromResult<DirectionsResult?>(
                null);
        }

        // Synthetic multiplier: not a road-network result.
        var meters = Math.Max(
            1,
            checked((int)Math.Ceiling(
                distance * 1.20d)));

        // Fixed fictional speeds: 40 km/h or 4.5 km/h.
        var speed = query.TravelMode == "walking"
            ? 4.5d / 3.6d
            : 40d / 3.6d;

        var seconds = Math.Max(
            1,
            checked((int)Math.Ceiling(
                meters / speed)));

        // GeoJSON always uses longitude, latitude.
        var geometry = new RouteGeometry(
            "LineString",
            points
                .Select(point => new[]
                {
                    point.Longitude,
                    point.Latitude
                })
                .ToArray());

        cancellationToken.ThrowIfCancellationRequested();

        var result = new DirectionsResult(
            query.Origin,
            query.Destination,
            meters,
            seconds,
            geometry,
            "mock",
            _clock.GetUtcNow());

        return Task.FromResult<DirectionsResult?>(
            result);
    }

    private static double Distance(
        Coordinate first,
        Coordinate second)
    {
        const double radius = 6371000d;

        static double Radians(decimal value) =>
            (double)value * Math.PI / 180d;

        var lat1 = Radians(first.Latitude);
        var lat2 = Radians(second.Latitude);

        var deltaLat = lat2 - lat1;

        var deltaLon = Radians(
            second.Longitude - first.Longitude);

        var a =
            Math.Pow(Math.Sin(deltaLat / 2d), 2d) +
            Math.Cos(lat1) *
            Math.Cos(lat2) *
            Math.Pow(Math.Sin(deltaLon / 2d), 2d);

        a = Math.Clamp(a, 0d, 1d);

        return radius * 2d *
            Math.Asin(Math.Sqrt(a));
    }
}
