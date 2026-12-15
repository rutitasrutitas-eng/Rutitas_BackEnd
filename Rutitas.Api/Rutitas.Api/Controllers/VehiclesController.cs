using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Rutitas.Application.Vehicles;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Domain.Vehicles;

namespace Rutitas.Api.Controllers;

// Driver-facing vehicle registry. The account always comes from the validated JWT and the
// owner can never set status or accredited seats. `scope=eligible` is the selector used by
// Ame; it returns only verified, owned vehicles and an empty `items` array is valid.
[Authorize]
[EnableRateLimiting("routes")]
[Route("api/v1/vehicles")]
public sealed class VehiclesController(IVehicleRegistry registry, IUserRepository users,
    TimeProvider clock, IConfiguration configuration, ILogger<VehiclesController> logger)
    : ControllerBase
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [HttpGet("me")]
    public async Task<IActionResult> ListMine([FromQuery] string? scope = "eligible",
        CancellationToken ct = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Vehicles:EnableReads"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!await IsActiveAsync(actor, ct)) return Error(401, "UNAUTHENTICATED");
        if (!OnlyQueryKeys("scope") || scope is not ("eligible" or "all"))
            return Error(400, "INVALID_REQUEST");

        var rows = await registry.ListOwnedAsync(actor, scope == "eligible", ct);
        if (scope == "eligible")
        {
            return Ok(new
            {
                items = rows.Select(row => new VehiclePublicDto(row.VehicleId, row.Make, row.Model,
                    row.Color, row.EnabledPassengerSeats)).ToArray()
            });
        }
        return Ok(new
        {
            items = rows.Select(row => new OwnedVehicleDto(row.VehicleId, row.Make, row.Model,
                row.Color, row.DeclaredPassengerSeats, row.EnabledPassengerSeats, row.Status,
                row.Version)).ToArray()
        });
    }

    [HttpPost]
    public async Task<IActionResult> Register(CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Vehicles:EnableWrites"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!await IsActiveAsync(actor, ct)) return Error(401, "UNAUTHENTICATED");
        if (Request.Query.Count != 0
            || !string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(), "application/json",
                StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");

        RegisterVehicle input;
        try
        {
            input = VehicleJsonInput.ParseRegister(StrictUtf8.GetString(await ReadBodyAsync(ct)));
        }
        catch (VehicleRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or DecoderFallbackException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        var moderated = await ModerateAsync([input.Make, input.Model, input.Color], ct);
        if (moderated is not null) return moderated;

        var row = await registry.RegisterAsync(actor, input.Make, input.Model, input.Color,
            input.DeclaredPassengerSeats, clock.GetUtcNow(), ct);
        logger.LogInformation("Vehicle {VehicleId} registered for owner {OwnerId}", row.VehicleId, actor);
        return new JsonResult(ToOwned(row)) { StatusCode = 201 };
    }

    [HttpPatch("{vehicleId}")]
    public async Task<IActionResult> Update(string vehicleId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Vehicles:EnableWrites"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!await IsActiveAsync(actor, ct)) return Error(401, "UNAUTHENTICATED");
        if (!TripScheduleRules.ValidId(vehicleId) || Request.Query.Count != 0
            || !string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(), "application/json",
                StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");

        UpdateVehicle input;
        try
        {
            input = VehicleJsonInput.ParseUpdate(StrictUtf8.GetString(await ReadBodyAsync(ct)));
        }
        catch (VehicleRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or DecoderFallbackException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        var moderated = await ModerateAsync([input.Make, input.Model, input.Color], ct);
        if (moderated is not null) return moderated;

        var result = await registry.UpdateAsync(actor, vehicleId, input.ExpectedVersion,
            input.Make, input.Model, input.Color, input.DeclaredPassengerSeats, clock.GetUtcNow(), ct);
        if (!result.Ok) return MapWriteFailure(result);
        logger.LogInformation("Vehicle {VehicleId} updated by owner {OwnerId}", vehicleId, actor);
        return Ok(ToOwned(result.Vehicle!));
    }

    [HttpDelete("{vehicleId}")]
    public async Task<IActionResult> Revoke(string vehicleId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Vehicles:EnableWrites"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!await IsActiveAsync(actor, ct)) return Error(401, "UNAUTHENTICATED");
        if (!TripScheduleRules.ValidId(vehicleId) || Request.Query.Count != 0
            || Request.ContentLength > 0)
            return Error(400, "INVALID_REQUEST");

        var result = await registry.RevokeAsync(actor, vehicleId, clock.GetUtcNow(), ct);
        if (!result.Ok) return MapWriteFailure(result);
        logger.LogInformation("Vehicle {VehicleId} revoked by owner {OwnerId}", vehicleId, actor);
        return Ok(ToOwned(result.Vehicle!));
    }

    private static OwnedVehicleDto ToOwned(VehicleRecord row) => new(
        row.VehicleId, row.Make, row.Model, row.Color, row.DeclaredPassengerSeats,
        row.EnabledPassengerSeats, row.Status, row.Version);

    private bool TryActor(out string actor)
    {
        var subjects = User.FindAll("sub").Select(claim => claim.Value).ToArray();
        actor = subjects.Length == 1 ? subjects[0] : string.Empty;
        return User.Identity?.IsAuthenticated == true
            && subjects.Length == 1 && !string.IsNullOrWhiteSpace(actor)
            && TripScheduleRules.ValidId(actor);
    }

    private async Task<bool> IsActiveAsync(string actor, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(actor, ct);
        return user is not null && user.Status == "active";
    }

    private IActionResult MapWriteFailure(VehicleWriteResult result) => result.Decision switch
    {
        VehicleWriteDecision.NotFound => Error(404, "NOT_FOUND"),
        VehicleWriteDecision.VersionConflict => Error(409, "VERSION_CONFLICT"),
        VehicleWriteDecision.NotEditable => Error(409, "VEHICLE_NOT_EDITABLE"),
        VehicleWriteDecision.InvalidSeats => Error(400, "INVALID_SEATS"),
        _ => Error(400, "INVALID_REQUEST")
    };

    // Mandatory server-side text moderation (control 19). Returns null when the
    // write may proceed; otherwise the problem response, before anything persists.
    private async Task<IActionResult?> ModerateAsync(string?[] fields, CancellationToken ct)
    {
        if (TextWriteModeration.From(HttpContext) is not { } moderation) return null;
        var verdict = await moderation.EvaluateAsync(ModerationContext.VehicleDescription, fields, ct);
        return verdict switch
        {
            TextWriteVerdict.Allowed => null,
            TextWriteVerdict.Rejected => Error(422, "TEXT_POLICY_REJECTED"),
            _ => Error(503, "MODERATION_UNAVAILABLE")
        };
    }

    private bool OnlyQueryKeys(params string[] allowed) =>
        Request.Query.All(pair => allowed.Contains(pair.Key, StringComparer.Ordinal));

    private async Task<byte[]> ReadBodyAsync(CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            var read = await Request.Body.ReadAsync(chunk, ct);
            if (read == 0) break;
            if (buffer.Length + read > 65536) throw new VehicleRuleException(400, "LIMIT_EXCEEDED");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private IActionResult Error(int status, string code)
    {
        var result = new ObjectResult(new
        {
            type = "about:blank",
            title = "Vehicle request unavailable",
            status,
            traceId = HttpContext.TraceIdentifier,
            code
        })
        { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
