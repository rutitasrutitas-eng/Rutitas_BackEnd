using System.Text;
using System.Text.Json;

namespace Rutitas.Application.Vehicles;

// Candidate HTTP/service contracts for the driver vehicle registry. The selector DTO is
// exactly the agreed VehiclePublic shape: no owner, status, review data or documents.
public sealed record VehiclePublicDto(
    string VehicleId, string Make, string Model, string Color, int EnabledPassengerSeats);

public sealed record OwnedVehicleDto(
    string VehicleId, string Make, string Model, string Color,
    int DeclaredPassengerSeats, int EnabledPassengerSeats, string Status, long Version);

public sealed record AdminVehicleDto(
    string VehicleId, string OwnerUserId, string Make, string Model, string Color,
    int DeclaredPassengerSeats, int EnabledPassengerSeats, string Status, long Version);

public sealed record RegisterVehicle(string Make, string Model, string Color, int DeclaredPassengerSeats);

public sealed record UpdateVehicle(
    long ExpectedVersion, string? Make, string? Model, string? Color, int? DeclaredPassengerSeats);

public sealed record AccreditVehicle(
    long ExpectedVersion, string Status, int? EnabledPassengerSeats, string? ReviewNote);

public sealed class VehicleRuleException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

// Strict parser: rejects duplicate members, unknown members, explicit nulls, wrong value
// kinds and bodies over 64 KiB before any persistence is attempted. Fields a driver must
// not control (owner, status, enabledPassengerSeats, reviewer) are simply not accepted.
public static class VehicleJsonInput
{
    private const int MaxBodyBytes = 65536;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static RegisterVehicle ParseRegister(string json)
    {
        using var document = ParseDocument(json);
        var root = document.RootElement;
        RequireOnly(root, "make", "model", "color", "declaredPassengerSeats");
        var make = RequiredString(root, "make");
        var model = RequiredString(root, "model");
        var color = RequiredString(root, "color");
        var declared = RequiredInt(root, "declaredPassengerSeats");
        if (!AllowedText(make, 80) || !AllowedText(model, 80) || !AllowedText(color, 60)
            || declared is < 1 or > 4)
            throw Invalid();
        return new RegisterVehicle(make.Trim(), model.Trim(), color.Trim(), declared);
    }

    public static UpdateVehicle ParseUpdate(string json)
    {
        using var document = ParseDocument(json);
        var root = document.RootElement;
        RequireOnly(root, "expectedVersion", "make", "model", "color", "declaredPassengerSeats");
        var version = RequiredInt64(root, "expectedVersion");
        var make = OptionalString(root, "make", 80);
        var model = OptionalString(root, "model", 80);
        var color = OptionalString(root, "color", 60);
        var declared = OptionalInt(root, "declaredPassengerSeats");
        if (version < 1 || make is null && model is null && color is null && declared is null)
            throw Invalid();
        if (declared is < 1 or > 4)
            throw Invalid();
        return new UpdateVehicle(version, make, model, color, declared);
    }

    public static AccreditVehicle ParseAccreditation(string json)
    {
        using var document = ParseDocument(json);
        var root = document.RootElement;
        RequireOnly(root, "expectedVersion", "status", "enabledPassengerSeats", "reviewNote");
        var version = RequiredInt64(root, "expectedVersion");
        var status = RequiredString(root, "status");
        var enabled = OptionalInt(root, "enabledPassengerSeats");
        var note = OptionalString(root, "reviewNote", 500);
        if (version < 1 || status is not ("verified" or "rejected" or "inactive"))
            throw Invalid();
        if (status == "verified" && enabled is null)
            throw Invalid();
        if (enabled is < 1 or > 4)
            throw Invalid();
        return new AccreditVehicle(version, status, enabled, note);
    }

    private static JsonDocument ParseDocument(string json)
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > MaxBodyBytes)
            throw Invalid();
        try
        {
            return JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException)
        {
            throw Invalid();
        }
    }

    private static void RequireOnly(JsonElement root, params string[] allowed)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Invalid();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!names.Add(property.Name) || !allowed.Contains(property.Name, StringComparer.Ordinal)
                || property.Value.ValueKind == JsonValueKind.Null)
                throw Invalid();
        }
    }

    private static string RequiredString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw Invalid();
        return value.GetString()!;
    }

    private static string? OptionalString(JsonElement root, string name, int max)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.String) throw Invalid();
        var text = value.GetString()!;
        if (!AllowedText(text, max)) throw Invalid();
        return text.Trim();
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

    private static bool AllowedText(string text, int max) =>
        text.Trim().Length is >= 1 && text.Trim().Length <= max;

    private static VehicleRuleException Invalid() => new(400, "INVALID_REQUEST");
}
