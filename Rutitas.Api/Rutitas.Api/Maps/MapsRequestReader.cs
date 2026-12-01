using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Rutitas.Application.Maps;

namespace Rutitas.Api.Maps;

public static class MapsRequestReader
{
    public const int MaxBodyBytes = 16 * 1024;

    public static void ValidateQuery(
        IQueryCollection query,
        params string[] allowed)
    {
        foreach (var pair in query)
        {
            if (!allowed.Contains(
                    pair.Key,
                    StringComparer.Ordinal) ||
                pair.Value.Count != 1 ||
                string.IsNullOrWhiteSpace(
                    pair.Value[0]))
            {
                throw new ArgumentException(
                    "Invalid query parameters.");
            }
        }
    }

    public static string? Value(
        IQueryCollection query,
        string name,
        string? fallback = null)
    {
        return query.TryGetValue(
            name,
            out var value)
                ? value[0]
                : fallback;
    }

    public static decimal Number(
        IQueryCollection query,
        string name)
    {
        var text = Value(query, name);

        if (!decimal.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var number))
        {
            throw new ArgumentException(
                "Invalid numeric parameter.");
        }

        return number;
    }

    public static int Limit(
        IQueryCollection query)
    {
        if (!int.TryParse(
                Value(query, "limit", "5"),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var limit))
        {
            throw new ArgumentException(
                "Invalid limit.");
        }

        return limit;
    }

    public static Coordinate? Position(
        IQueryCollection query,
        bool required)
    {
        var latitude =
            query.ContainsKey("latitude");

        var longitude =
            query.ContainsKey("longitude");

        if (!latitude && !longitude && !required)
            return null;

        if (!latitude || !longitude)
        {
            throw new ArgumentException(
                "Both coordinates are required.");
        }

        var position = new Coordinate(
            Number(query, "latitude"),
            Number(query, "longitude"));

        MapsValidator.ValidateCoordinate(position);

        return position;
    }

    public static async Task<DirectionsQuery>
        ReadDirectionsAsync(
            HttpRequest request,
            CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(
                request.ContentType,
                out var media) ||
            !string.Equals(
                media.MediaType,
                "application/json",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "JSON body required.");
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            throw new ArgumentException(
                "Request body too large.");
        }

        using var body = new MemoryStream();

        var buffer = new byte[4096];

        while (true)
        {
            var remaining =
                MaxBodyBytes + 1 - (int)body.Length;

            var read = await request.Body.ReadAsync(
                buffer.AsMemory(
                    0,
                    Math.Min(buffer.Length, remaining)),
                cancellationToken);

            if (read == 0)
                break;

            body.Write(buffer, 0, read);

            if (body.Length > MaxBodyBytes)
            {
                throw new ArgumentException(
                    "Request body too large.");
            }
        }

        // Reject invalid UTF-8 before parsing JSON.
        _ = new System.Text.UTF8Encoding(false, true)
            .GetCharCount(
                body.GetBuffer(),
                0,
                (int)body.Length);

        body.Position = 0;

        using var document =
            await JsonDocument.ParseAsync(
                body,
                new JsonDocumentOptions
                {
                    MaxDepth = 12
                },
                cancellationToken);

        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException(
                "Invalid directions request.");
        }

        try
        {
            RejectDuplicateProperties(root);
        }
        catch (InvalidOperationException)
        {
            throw new JsonException("Invalid JSON property.");
        }

        if (root.TryGetProperty(
                "waypoints",
                out var waypoints) &&
            waypoints.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException(
                "Invalid waypoints.");
        }

        var dto =
            root.Deserialize<DirectionsRequestDto>()
            ?? throw new ArgumentException(
                "Invalid directions request.");

        var model = dto.ToModel();

        MapsValidator.ValidateDirections(model);

        return model;
    }

    private static void RejectDuplicateProperties(
        JsonElement element)
    {
        if (element.ValueKind ==
            JsonValueKind.Object)
        {
            var names = new HashSet<string>(
                StringComparer.Ordinal);

            foreach (var property in
                element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException(
                        "Duplicate JSON property.");
                }

                RejectDuplicateProperties(
                    property.Value);
            }
        }
        else if (element.ValueKind ==
                 JsonValueKind.Array)
        {
            foreach (var child in
                element.EnumerateArray())
            {
                RejectDuplicateProperties(child);
            }
        }
    }
}
