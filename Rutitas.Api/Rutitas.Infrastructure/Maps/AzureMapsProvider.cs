using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Rutitas.Application.Maps;

namespace Rutitas.Infrastructure.Maps;

public sealed class AzureMapsProvider : IMapsProvider
{
    public const string ClientName = "AzureMaps";

    private const string SearchVersion = "2026-01-01";
    private const string RouteVersion = "2025-01-01";
    private const int MaxResponseBytes = 1024 * 1024;
    private static readonly Uri Origin = new("https://atlas.microsoft.com/");
    private readonly HttpClient _http;
    private readonly Func<CancellationToken, ValueTask<string>> _getAccessToken;
    private readonly string _accountId;
    private readonly TimeProvider _clock;

    // Give this provider a dedicated HTTP client with automatic redirects disabled.
    // The token source must request https://atlas.microsoft.com/.default.
    public AzureMapsProvider(HttpClient http, Func<CancellationToken, ValueTask<string>> getAccessToken,
        Guid accountId, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(getAccessToken);
        ArgumentNullException.ThrowIfNull(clock);
        if (accountId == Guid.Empty) throw new ArgumentException("Azure Maps account ID is required.", nameof(accountId));
        _http = http;
        _getAccessToken = getAccessToken;
        _accountId = accountId.ToString("D");
        _clock = clock;
    }

    public Task<IReadOnlyList<Place>> SearchAsync(SearchQuery query, CancellationToken cancellationToken)
    {
        MapsValidator.ValidateSearch(query);
        var parameters = new List<(string, string)>
        {
            ("query", query.Query.Trim()), ("countrySet", query.CountryCode), ("limit", Invariant(query.Limit))
        };
        if (query.Position is { } bias)
        {
            parameters.Add(("lat", Invariant(bias.Latitude)));
            parameters.Add(("lon", Invariant(bias.Longitude)));
        }

        return SendAsync<IReadOnlyList<Place>>(HttpMethod.Get, "search/fuzzy/json", "1.0", parameters, null, root =>
            root.GetProperty("results").EnumerateArray().Select(ParseSearchPlace)
                .Where(place => place.CountryCode == query.CountryCode).Take(query.Limit).ToArray(), cancellationToken);
    }

    public Task<Place?> GeocodeAsync(string address, string countryCode, CancellationToken cancellationToken)
    {
        MapsValidator.ValidateGeocode(address, countryCode);
        return SendAsync(HttpMethod.Get, "geocode", SearchVersion,
            [("query", address.Trim()), ("countryRegion", countryCode), ("top", "1")], null,
            root => ParseFirstFeature(root, countryCode), cancellationToken);
    }

    public Task<Place?> ReverseGeocodeAsync(Coordinate position, CancellationToken cancellationToken)
    {
        MapsValidator.ValidateCoordinate(position);
        return SendAsync(HttpMethod.Get, "reverseGeocode", SearchVersion,
            [("coordinates", Invariant(position.Longitude) + "," + Invariant(position.Latitude))], null,
            root => ParseFirstFeature(root, null), cancellationToken);
    }

    public Task<DirectionsResult?> DirectionsAsync(DirectionsQuery query, CancellationToken cancellationToken)
    {
        MapsValidator.ValidateDirections(query);
        var points = new List<Coordinate> { query.Origin };
        if (query.Waypoints is not null) points.AddRange(query.Waypoints);
        points.Add(query.Destination);
        var request = new Dictionary<string, object>
        {
            ["type"] = "FeatureCollection",
            ["features"] = points.Select((point, index) => new
            {
                type = "Feature",
                geometry = new { type = "Point", coordinates = new[] { point.Longitude, point.Latitude } },
                properties = new { pointIndex = index, pointType = "waypoint" }
            }).ToArray(),
            ["travelMode"] = query.TravelMode,
            ["routeOutputOptions"] = new[] { "routePath" }
        };
        if (query.DepartAt is { } departAt) request["departAt"] = departAt;

        return SendAsync(HttpMethod.Post, "route/directions", RouteVersion, [], request,
            root => ParseRoute(root, query), cancellationToken);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, string version,
        IEnumerable<(string Key, string Value)> parameters, object? payload,
        Func<JsonElement, T> parse, CancellationToken ct)
    {
        try
        {
            var query = string.Join("&", parameters.Prepend(("api-version", version))
                .Select(pair => Uri.EscapeDataString(pair.Item1) + "=" + Uri.EscapeDataString(pair.Item2)));
            using var request = new HttpRequestMessage(method, new Uri(Origin, path + "?" + query));
            var accessToken = await _getAccessToken(ct);
            if (string.IsNullOrWhiteSpace(accessToken)) throw new MapsUnavailableException();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("x-ms-client-id", _accountId);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/geo+json"));
            if (payload is not null) request.Content = JsonContent.Create(payload);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                || (int)response.StatusCode >= 500)
                throw new MapsUnavailableException();
            if (!response.IsSuccessStatusCode) throw new MapsProviderException();
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, ct);
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var json = await JsonDocument.ParseAsync(stream,
                new JsonDocumentOptions { MaxDepth = 32 }, ct);
            return parse(json.RootElement);
        }
        catch (HttpRequestException)
        {
            throw new MapsUnavailableException();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            throw new MapsProviderException();
        }
    }

    private static Place ParseSearchPlace(JsonElement item)
    {
        var address = item.GetProperty("address");
        var formatted = OptionalText(address, "freeformAddress");
        var name = item.TryGetProperty("poi", out var poi) ? OptionalText(poi, "name") : null;
        var position = item.GetProperty("position");
        var coordinate = new Coordinate(position.GetProperty("lat").GetDecimal(), position.GetProperty("lon").GetDecimal());
        MapsValidator.ValidateCoordinate(coordinate);
        return new Place(OptionalText(item, "id"), name ?? formatted ?? throw new MapsProviderException(),
            formatted, coordinate, OptionalText(address, "countryCode"), OptionalText(item, "type"));
    }

    private static Place? ParseFirstFeature(JsonElement root, string? countryFallback)
    {
        var features = root.GetProperty("features");
        if (features.GetArrayLength() == 0) return null;
        var feature = features[0];
        var properties = feature.GetProperty("properties");
        var address = properties.GetProperty("address");
        var formatted = OptionalText(address, "formattedAddress") ?? throw new MapsProviderException();
        var country = address.TryGetProperty("countryRegion", out var region) ? OptionalText(region, "iso") : null;
        var position = Position(feature.GetProperty("geometry").GetProperty("coordinates"));
        return new Place(OptionalText(feature, "id"), formatted, formatted, position, country ?? countryFallback,
            OptionalText(properties, "type"));
    }

    private DirectionsResult? ParseRoute(JsonElement root, DirectionsQuery query)
    {
        var features = root.GetProperty("features");
        if (features.GetArrayLength() == 0) return null;
        foreach (var feature in features.EnumerateArray())
        {
            var properties = feature.GetProperty("properties");
            if (OptionalText(properties, "type") != "RoutePath") continue;
            var geometry = feature.GetProperty("geometry");
            var parts = geometry.GetProperty("coordinates");
            var lines = OptionalText(geometry, "type") switch
            {
                "LineString" => new[] { parts },
                "MultiLineString" => parts.EnumerateArray().ToArray(),
                _ => throw new MapsProviderException()
            };
            var coordinates = new List<decimal[]>();
            foreach (var line in lines)
            {
                var first = true;
                foreach (var point in line.EnumerateArray())
                {
                    var position = Position(point);
                    decimal[] pair = [position.Longitude, position.Latitude];
                    if (first && coordinates.Count > 0)
                    {
                        if (!coordinates[^1].SequenceEqual(pair)) throw new MapsProviderException();
                    }
                    else
                    {
                        coordinates.Add(pair);
                    }
                    first = false;
                }
                if (first) throw new MapsProviderException();
            }
            if (coordinates.Count < 2) throw new MapsProviderException();
            return new DirectionsResult(query.Origin, query.Destination,
                PositiveInteger(properties, "distanceInMeters"), PositiveInteger(properties, "durationInSeconds"),
                new RouteGeometry("LineString", coordinates.ToArray()), "azure-maps", _clock.GetUtcNow().ToUniversalTime());
        }
        throw new MapsProviderException();
    }

    private static int PositiveInteger(JsonElement properties, string name)
    {
        var value = properties.GetProperty(name).GetDecimal();
        if (value <= 0 || value > int.MaxValue) throw new MapsProviderException();
        return (int)Math.Ceiling(value);
    }

    private static Coordinate Position(JsonElement coordinates)
    {
        if (coordinates.GetArrayLength() is < 2 or > 3) throw new MapsProviderException();
        var point = new Coordinate(coordinates[1].GetDecimal(), coordinates[0].GetDecimal());
        MapsValidator.ValidateCoordinate(point);
        return point;
    }

    private static string? OptionalText(JsonElement element, string field) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static string Invariant(IFormattable value) => value.ToString(null, CultureInfo.InvariantCulture);
}
