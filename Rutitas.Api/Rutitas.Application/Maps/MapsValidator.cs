namespace Rutitas.Application.Maps;

public static class MapsValidator
{
    public const int MaxResults = 10;
    public const int MaxWaypoints = 8;

    private static void ValidateText(
        string? value,
        int min,
        int max)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value.Length > max ||
            value.Trim().Length < min ||
            value.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Invalid maps query.");
        }
    }

    public static void ValidateCountry(
        string? countryCode)
    {
        if (countryCode is null ||
            countryCode.Length != 2 ||
            countryCode.Any(c => c < 'A' || c > 'Z'))
        {
            throw new ArgumentException(
                "Invalid country code.");
        }
    }

    public static void ValidateCoordinate(
        Coordinate? position)
    {
        if (position is null ||
            position.Latitude < -90m ||
            position.Latitude > 90m ||
            position.Longitude < -180m ||
            position.Longitude > 180m)
        {
            throw new ArgumentException(
                "Invalid coordinates.");
        }
    }

    public static void ValidateSearch(
        SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        ValidateText(query.Query, 2, 160);
        ValidateCountry(query.CountryCode);

        if (query.Limit < 1 ||
            query.Limit > MaxResults)
        {
            throw new ArgumentException(
                "Invalid results limit.");
        }

        if (query.Position is not null)
        {
            ValidateCoordinate(query.Position);
        }
    }

    public static void ValidateGeocode(
        string? address,
        string? countryCode)
    {
        ValidateText(address, 3, 200);
        ValidateCountry(countryCode);
    }

    public static void ValidateDirections(
        DirectionsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        ValidateCoordinate(query.Origin);
        ValidateCoordinate(query.Destination);

        if (query.TravelMode is not
            ("driving" or "walking"))
        {
            throw new ArgumentException(
                "Invalid travel mode.");
        }

        if (query.Waypoints is null)
        {
            return;
        }

        if (query.Waypoints.Count > MaxWaypoints)
        {
            throw new ArgumentException(
                "Too many waypoints.");
        }

        foreach (var point in query.Waypoints)
        {
            ValidateCoordinate(point);
        }
    }
}
