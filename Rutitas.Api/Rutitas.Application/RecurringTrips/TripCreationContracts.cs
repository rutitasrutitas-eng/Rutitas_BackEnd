using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;

namespace Rutitas.Application.RecurringTrips;

// Service-boundary candidate for POST /api/v1/published-routes/{publishedRouteId}/trips.
// Shape mirrors CreateTripInstanceRequest of the v0.3 candidate contract. Policy limits
// (capacity, price, horizon, recurrence) are enforced by the caller against the vehicle
// source and the publication, not by this parser.
public sealed record CreateTripInstance(
    string ServiceDate,
    string DepartureLocalTime,
    int Capacity,
    int OperationalDurationMinutes,
    int WaitMinutes,
    PublicationMoney PricePerSeat,
    string VehicleId,
    ImmutableArray<string> PickupPointIds,
    string Mode,
    string? ReplacesTripInstanceId);

// Strict candidate parser: rejects nulls, duplicate members, unknown members and wrong
// value kinds before any persistence is attempted.
public static class TripCreationJsonInput
{
    private static readonly HashSet<string> Required = new(StringComparer.Ordinal)
    {
        "serviceDate", "departureLocalTime", "capacity", "operationalDurationMinutes",
        "waitMinutes", "pricePerSeat", "vehicleId", "pickupPointIds", "mode"
    };

    public static CreateTripInstance Parse(string json)
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > 65536) throw Invalid();
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid();

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw Invalid();
                if (!Required.Contains(property.Name) && property.Name != "replacesTripInstanceId")
                    throw Invalid();
                if (property.Value.ValueKind == JsonValueKind.Null) throw Invalid();
            }
            if (!Required.IsSubsetOf(names)) throw Invalid();

            foreach (var name in new[] { "serviceDate", "departureLocalTime", "vehicleId", "mode" })
                if (root.GetProperty(name).ValueKind != JsonValueKind.String) throw Invalid();

            foreach (var name in new[] { "capacity", "operationalDurationMinutes", "waitMinutes" })
                if (root.GetProperty(name).ValueKind != JsonValueKind.Number
                    || !root.GetProperty(name).TryGetInt32(out _)) throw Invalid();

            var pickup = root.GetProperty("pickupPointIds");
            if (pickup.ValueKind != JsonValueKind.Array
                || pickup.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String))
                throw Invalid();
            var pickupIds = pickup.EnumerateArray().Select(x => x.GetString()!).ToImmutableArray();

            var money = root.GetProperty("pricePerSeat");
            if (money.ValueKind != JsonValueKind.Object
                || money.EnumerateObject().Count() != 2
                || !money.TryGetProperty("amountMinor", out var amount)
                || amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt32(out var amountMinor)
                || !money.TryGetProperty("currency", out var currency)
                || currency.ValueKind != JsonValueKind.String)
                throw Invalid();

            string? replaces = null;
            if (root.TryGetProperty("replacesTripInstanceId", out var replacement))
            {
                if (replacement.ValueKind != JsonValueKind.String) throw Invalid();
                replaces = replacement.GetString();
            }

            var mode = root.GetProperty("mode").GetString();
            if (mode is not ("SCHEDULED" or "PREPARED")
                || (mode == "PREPARED") != names.Contains("replacesTripInstanceId")
                || (replaces is not null && !Rutitas.Domain.RecurringTrips.TripScheduleRules.ValidId(replaces)))
                throw Invalid();

            return new CreateTripInstance(
                root.GetProperty("serviceDate").GetString()!,
                root.GetProperty("departureLocalTime").GetString()!,
                root.GetProperty("capacity").GetInt32(),
                root.GetProperty("operationalDurationMinutes").GetInt32(),
                root.GetProperty("waitMinutes").GetInt32(),
                new PublicationMoney(amountMinor, currency.GetString()!),
                root.GetProperty("vehicleId").GetString()!,
                pickupIds,
                mode!,
                replaces);
        }
        catch (JsonException) { throw Invalid(); }
    }

    private static PublicationRuleException Invalid() => new("INVALID_REQUEST", 400);
}
