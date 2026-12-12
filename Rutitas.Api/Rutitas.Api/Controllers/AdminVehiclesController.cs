using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Vehicles;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Domain.Vehicles;

namespace Rutitas.Api.Controllers;

// Authorized accreditation surface. In Testing this operation is performed by the
// designated reviewer (Ulises) with an administrative account; a driver account is never
// allowed to verify its own vehicle. The flag stays off by default and the database role
// is checked in addition to the JWT role claim.
[Authorize]
[EnableRateLimiting("routes")]
[Route("api/v1/admin/vehicles")]
public sealed class AdminVehiclesController(IVehicleRegistry registry, IUserRepository users,
    TimeProvider clock, IConfiguration configuration, ILogger<AdminVehiclesController> logger)
    : ControllerBase
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Vehicles:EnableAccreditation"))
            return Error(404, "NOT_FOUND");
        if (!await IsAuthorizedAsync(ct)) return Error(403, "FORBIDDEN");
        if (!OnlyQueryKeys("status", "page", "pageSize")
            || status is not null && status is not ("pending_review" or "verified" or "rejected" or "inactive")
            || page < 1 || pageSize is < 1 or > 100
            || (long)(page - 1) * pageSize > int.MaxValue)
            return Error(400, "INVALID_REQUEST");

        var (items, total) = await registry.ListForReviewAsync(status, page, pageSize, ct);
        return Ok(new
        {
            items = items.Select(row => new AdminVehicleDto(row.VehicleId, row.OwnerId, row.Make,
                row.Model, row.Color, row.DeclaredPassengerSeats, row.EnabledPassengerSeats,
                row.Status, row.Version)).ToArray(),
            page,
            pageSize,
            total
        });
    }

    [HttpPatch("{vehicleId}/accreditation")]
    public async Task<IActionResult> Accredit(string vehicleId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Vehicles:EnableAccreditation"))
            return Error(404, "NOT_FOUND");
        if (!await IsAuthorizedAsync(ct)) return Error(403, "FORBIDDEN");
        if (!TripScheduleRules.ValidId(vehicleId) || Request.Query.Count != 0
            || !string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(), "application/json",
                StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");

        AccreditVehicle input;
        try
        {
            input = VehicleJsonInput.ParseAccreditation(StrictUtf8.GetString(await ReadBodyAsync(ct)));
        }
        catch (VehicleRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or DecoderFallbackException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        var reviewer = Actor();
        var result = await registry.AccreditAsync(reviewer, vehicleId, input.ExpectedVersion,
            input.Status, input.EnabledPassengerSeats, input.ReviewNote, clock.GetUtcNow(), ct);
        if (!result.Ok) return MapWriteFailure(result);
        logger.LogInformation("Vehicle {VehicleId} accredited as {Status} by {ReviewerId}",
            vehicleId, input.Status, reviewer);
        var row = result.Vehicle!;
        return Ok(new AdminVehicleDto(row.VehicleId, row.OwnerId, row.Make, row.Model, row.Color,
            row.DeclaredPassengerSeats, row.EnabledPassengerSeats, row.Status, row.Version));
    }

    private string Actor()
    {
        var subjects = User.FindAll("sub").Select(claim => claim.Value).ToArray();
        return subjects.Length == 1 ? subjects[0] : string.Empty;
    }

    private async Task<bool> IsAuthorizedAsync(CancellationToken ct)
    {
        var roles = User.FindAll("role").Select(claim => claim.Value).ToArray();
        if (User.Identity?.IsAuthenticated != true || roles.Length != 1 || roles[0] != "admin")
            return false;
        var actor = Actor();
        if (!TripScheduleRules.ValidId(actor)) return false;
        var user = await users.GetByIdAsync(actor, ct);
        return user is not null && user.Status == "active" && user.Role == "admin";
    }

    private IActionResult MapWriteFailure(VehicleWriteResult result) => result.Decision switch
    {
        VehicleWriteDecision.NotFound => Error(404, "NOT_FOUND"),
        VehicleWriteDecision.VersionConflict => Error(409, "VERSION_CONFLICT"),
        VehicleWriteDecision.NotEditable => Error(409, "VEHICLE_NOT_EDITABLE"),
        VehicleWriteDecision.InvalidSeats => Error(400, "INVALID_SEATS"),
        _ => Error(400, "INVALID_REQUEST")
    };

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
            title = "Vehicle review unavailable",
            status,
            traceId = HttpContext.TraceIdentifier,
            code
        })
        { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
