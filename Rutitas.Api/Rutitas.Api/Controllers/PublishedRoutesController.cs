using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MongoDB.Driver;
using Rutitas.Api.Services;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Controllers;

[Authorize]
[EnableRateLimiting("routes")]
[Route("api/v1/published-routes")]
public sealed class PublishedRoutesController(MongoPublicationQueries publications, RecurringTripQueries recurring, IConfiguration configuration)
    : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> List([FromQuery] string scope = "visible", [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default) => Read(async actor =>
    {
        if (scope is not ("visible" or "mine") || !ValidPage(page, pageSize))
        {
            return Error(400, "INVALID_REQUEST");
        }

        return Ok(await publications.ListAsync(actor, scope == "mine", page, pageSize, ct));
    });

    [HttpGet("{publishedRouteId}/trips")]
    public Task<IActionResult> Trips(string publishedRouteId, [FromQuery] string? from,
        [FromQuery] string? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default) => Read(async actor =>
    {
        if (!TripScheduleRules.ValidId(publishedRouteId) || !ValidPage(page, pageSize)
            || !DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
            || !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)
            || last.DayNumber - first.DayNumber is < 0 or > 29)
            return Error(400, "INVALID_REQUEST");

        return Ok(await recurring.ListTripsAsync(actor, publishedRouteId, from!, to!, page, pageSize, ct));
    });

    [HttpGet("~/api/v1/trips/{tripInstanceId}")]
    public Task<IActionResult> Trip(string tripInstanceId, CancellationToken ct) => Read(async actor =>
        TripScheduleRules.ValidId(tripInstanceId)
            ? Ok(await recurring.GetTripAsync(actor, tripInstanceId, ct))
            : Error(400, "INVALID_REQUEST"));

    [HttpGet("~/api/v1/trips/{tripInstanceId}/bookings")]
    public Task<IActionResult> DriverBookings(string tripInstanceId, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default) => Read(async actor =>
        TripScheduleRules.ValidId(tripInstanceId) && ValidPage(page, pageSize)
            ? Ok(await recurring.ListBookingsAsync(actor, tripInstanceId, page, pageSize, ct))
            : Error(400, "INVALID_REQUEST"));

    [HttpGet("~/api/v1/bookings/me")]
    public Task<IActionResult> MyBookings([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default) => Read(async actor =>
        ValidPage(page, pageSize)
            ? Ok(await recurring.ListBookingsAsync(actor, null, page, pageSize, ct))
            : Error(400, "INVALID_REQUEST"));

    private static bool ValidPage(int page, int pageSize) =>
        page >= 1 && pageSize is >= 1 and <= 100 && (long)(page - 1) * pageSize <= int.MaxValue;

    [HttpGet("{publishedRouteId}")]
    public Task<IActionResult> Detail(string publishedRouteId, CancellationToken ct) => Read(async actor =>
    {
        if (publishedRouteId.Length is < 1 or > 64
            || publishedRouteId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
        {
            return Error(400, "INVALID_REQUEST");
        }

        var publication = await publications.FindAsync(actor, publishedRouteId, ct);
        return publication is null ? Error(404, "NOT_FOUND") : Ok(publication);
    });

    private async Task<IActionResult> Read(Func<string, Task<IActionResult>> action)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableReads"))
            return Error(404, "NOT_FOUND");

        var subjects = User.FindAll("sub").Select(claim => claim.Value).ToArray();
        if (User.Identity?.IsAuthenticated != true || subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0]))
            return Error(401, "UNAUTHENTICATED");

        if (!ModelState.IsValid || Request.Query.Any(parameter => parameter.Value.Count != 1))
            return Error(400, "INVALID_REQUEST");

        try
        {
            return await action(subjects[0]);
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException or InvalidOperationException
            or JsonException or KeyNotFoundException or FormatException or InvalidCastException)
        {
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }
    }

    private IActionResult Error(int status, string code)
    {
        var result = new ObjectResult(new { type = "about:blank", title = "Publication request unavailable",
            status, traceId = HttpContext.TraceIdentifier, code }) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
