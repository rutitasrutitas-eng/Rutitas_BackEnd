using Rutitas.RouteRecommender.Models;

namespace Rutitas.RouteRecommender.Algorithms;

/// <summary>Great-circle straight-line distance; it does not estimate road distance.</summary>
public static class GeoDistance
{
    private const double EarthRadiusKm = 6371.0088;

    public static double HaversineKm(GeoPoint a, GeoPoint b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        Validate(a);
        Validate(b);
        double lat1 = ToRadians(a.Latitude);
        double lat2 = ToRadians(b.Latitude);
        double dLat = lat2 - lat1;
        double dLon = ToRadians(b.Longitude - a.Longitude);
        double h = Math.Pow(Math.Sin(dLat / 2), 2) +
                   Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(Math.Clamp(h, 0, 1)));
    }

    public static void Validate(GeoPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);
        if (!double.IsFinite(point.Latitude) || point.Latitude is < -90 or > 90 ||
            !double.IsFinite(point.Longitude) || point.Longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(point), "Coordinates must be finite WGS84 degrees.");
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
