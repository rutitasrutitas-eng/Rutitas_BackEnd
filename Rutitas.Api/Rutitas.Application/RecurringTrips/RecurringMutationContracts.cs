using System.Globalization;
using System.Text;
using System.Text.Json;
using Rutitas.Domain.Entities;

namespace Rutitas.Application.RecurringTrips;

// Candidate product contracts for recurring writes. Rescheduling is a separate,
// default-off three-step protocol: create PREPARED, cancel the original with
// RESCHEDULE, then ACTIVATE or DISCARD with a fresh idempotency intent per step.
public sealed record TripEditFields(
    string? ServiceDate,
    string? DepartureLocalTime,
    int? Capacity,
    int? OperationalDurationMinutes,
    int? WaitMinutes,
    PublicationMoney? PricePerSeat,
    string? VehicleId,
    string[]? PickupPointIds);

public sealed record TripEditRequest(long ExpectedVersion, string Command, TripEditFields Fields);

public sealed record TripCancelRequest(long ExpectedVersion, string ReasonCode,
    string? ReplacementTripInstanceId);

public sealed record BookingCreateRequest(int Seats, string PickupPointId,
    long AcceptedConditionsVersion);

// Strict parsers: duplicate or unknown members, explicit nulls, wrong kinds and bodies
// over 64 KiB are rejected before any persistence. Cross-field rules that need server
// facts are revalidated inside the write transaction.
public static class RecurringMutationJsonInput
{
    public const long MaxVersion = 9007199254740991L;
    private const int MaxBodyBytes = 65536;

    private static readonly string[] EditMembers =
    [
        "expectedVersion", "command", "serviceDate", "departureLocalTime", "capacity",
        "operationalDurationMinutes", "waitMinutes", "pricePerSeat", "vehicleId", "pickupPointIds"
    ];

    private static readonly string[] CancelReasons =
        ["DRIVER_UNAVAILABLE", "VEHICLE_UNAVAILABLE", "RESCHEDULE", "OTHER"];

    private static readonly string[] CancelMembers =
        ["expectedVersion", "reasonCode", "replacementTripInstanceId"];

    public static TripEditRequest ParseEdit(string json)
    {
        using var document = ParseDocument(json, 8);
        var root = document.RootElement;
        var names = Members(root);
        if (names.Any(name => !EditMembers.Contains(name, StringComparer.Ordinal))
            || !names.Contains("expectedVersion") || !names.Contains("command"))
            throw Invalid();

        var version = RequiredInt64(root, "expectedVersion");
        if (version is < 1 or > MaxVersion) throw Invalid();
        var command = RequiredString(root, "command");
        if (command is "ACTIVATE" or "DISCARD")
        {
            if (!names.SetEquals(["expectedVersion", "command"])) throw Invalid();
            return new TripEditRequest(version, command,
                new TripEditFields(null, null, null, null, null, null, null, null));
        }
        if (command != "EDIT") throw Invalid();
        if (names.Count < 3) throw Invalid();

        ValidateDate(OptionalString(root, "serviceDate"));
        ValidateTime(OptionalString(root, "departureLocalTime"));
        var capacity = OptionalInt(root, "capacity");
        if (capacity is < 1 or > 4) throw Invalid();
        var duration = OptionalInt(root, "operationalDurationMinutes");
        if (duration is < 5 or > 240) throw Invalid();
        var wait = OptionalInt(root, "waitMinutes");
        if (wait is < 0 or > 10) throw Invalid();

        PublicationMoney? price = null;
        if (root.TryGetProperty("pricePerSeat", out var money))
        {
            if (money.ValueKind != JsonValueKind.Object) throw Invalid();
            var moneyNames = Members(money);
            if (moneyNames.Count != 2 || !moneyNames.Contains("amountMinor")
                || !moneyNames.Contains("currency"))
                throw Invalid();
            var amount = RequiredInt(money, "amountMinor");
            var currency = RequiredString(money, "currency");
            if (amount is < 0 or > 10000 || currency != "MXN") throw Invalid();
            price = new PublicationMoney(amount, currency);
        }

        var vehicleId = OptionalString(root, "vehicleId");
        if (vehicleId is not null && !Rutitas.Domain.RecurringTrips.TripScheduleRules.ValidId(vehicleId))
            throw Invalid();

        string[]? pickups = null;
        if (root.TryGetProperty("pickupPointIds", out var array))
        {
            if (array.ValueKind != JsonValueKind.Array) throw Invalid();
            pickups = array.EnumerateArray().Select(item =>
            {
                if (item.ValueKind != JsonValueKind.String) throw Invalid();
                var id = item.GetString()!;
                if (!Rutitas.Domain.RecurringTrips.TripScheduleRules.ValidId(id)) throw Invalid();
                return id;
            }).ToArray();
            if (pickups.Length is < 1 or > 20
                || pickups.Distinct(StringComparer.Ordinal).Count() != pickups.Length)
                throw Invalid();
        }

        return new TripEditRequest(version, command,
            new TripEditFields(OptionalString(root, "serviceDate"),
                OptionalString(root, "departureLocalTime"), capacity, duration, wait, price,
                vehicleId, pickups));
    }

    public static TripCancelRequest ParseCancel(string json)
    {
        using var document = ParseDocument(json, 4);
        var root = document.RootElement;
        var names = Members(root);
        if (names.Any(name => !CancelMembers.Contains(name, StringComparer.Ordinal))
            || !names.Contains("expectedVersion") || !names.Contains("reasonCode"))
            throw Invalid();

        var version = RequiredInt64(root, "expectedVersion");
        if (version is < 1 or > MaxVersion) throw Invalid();
        var reason = RequiredString(root, "reasonCode");
        if (!CancelReasons.Contains(reason, StringComparer.Ordinal)) throw Invalid();

        var replacement = OptionalString(root, "replacementTripInstanceId");
        if (reason == "RESCHEDULE")
        {
            if (replacement is null
                || !Rutitas.Domain.RecurringTrips.TripScheduleRules.ValidId(replacement))
                throw Invalid();
        }
        else if (replacement is not null)
        {
            throw Invalid();
        }

        return new TripCancelRequest(version, reason, replacement);
    }

    public static BookingCreateRequest ParseBooking(string json)
    {
        using var document = ParseDocument(json, 4);
        var root = document.RootElement;
        var names = Members(root);
        if (names.Count != 3 || !names.SetEquals(["seats", "pickupPointId", "acceptedConditionsVersion"]))
            throw Invalid();

        var seats = RequiredInt(root, "seats");
        if (seats is < 1 or > 4) throw Invalid();
        var pickup = RequiredString(root, "pickupPointId");
        if (!Rutitas.Domain.RecurringTrips.TripScheduleRules.ValidId(pickup)) throw Invalid();
        var version = RequiredInt64(root, "acceptedConditionsVersion");
        if (version is < 1 or > MaxVersion) throw Invalid();
        return new BookingCreateRequest(seats, pickup, version);
    }

    private static HashSet<string> Members(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Invalid();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!names.Add(property.Name) || property.Value.ValueKind == JsonValueKind.Null)
                throw Invalid();
        }
        return names;
    }

    private static JsonDocument ParseDocument(string json, int maxDepth)
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > MaxBodyBytes) throw Invalid();
        try
        {
            return JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = maxDepth });
        }
        catch (JsonException)
        {
            throw Invalid();
        }
    }

    private static void ValidateDate(string? value)
    {
        if (value is null) return;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
            throw Invalid();
    }

    private static void ValidateTime(string? value)
    {
        if (value is null) return;
        if (!TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
            throw Invalid();
    }

    private static string RequiredString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw Invalid();
        return value.GetString()!;
    }

    private static string? OptionalString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.String) throw Invalid();
        return value.GetString();
    }

    private static int RequiredInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out var number))
            throw Invalid();
        return number;
    }

    private static int? OptionalInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out _) ? RequiredInt(root, name) : null;

    private static long RequiredInt64(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out var number))
            throw Invalid();
        return number;
    }

    private static ArgumentException Invalid() => new("INVALID_REQUEST");
}
