namespace Rutitas.Application.Maps;

public interface IMapsProvider
{
    Task<IReadOnlyList<Place>> SearchAsync(
        SearchQuery query,
        CancellationToken cancellationToken);

    Task<Place?> GeocodeAsync(
        string address,
        string countryCode,
        CancellationToken cancellationToken);

    Task<Place?> ReverseGeocodeAsync(
        Coordinate position,
        CancellationToken cancellationToken);

    Task<DirectionsResult?> DirectionsAsync(
        DirectionsQuery query,
        CancellationToken cancellationToken);
}
