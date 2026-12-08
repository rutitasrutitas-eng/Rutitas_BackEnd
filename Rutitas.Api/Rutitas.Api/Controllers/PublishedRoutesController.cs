using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Controllers;

[Authorize]
[EnableRateLimiting("routes")]
[Route("api/v1/published-routes")]
public sealed class PublishedRoutesController(MongoPublicationQueries publications, RecurringTripQueries recurring,
    IMongoDatabase database, IPublicationAuthority authority, TimeProvider clock,
    IHostEnvironment environment, IConfiguration configuration)
    : ControllerBase
{
    private static readonly Regex IdempotencyKeyPattern = new(@"\A[A-Za-z0-9._~-]{32,2048}\z",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex ResourceIdPattern = new(@"\A[A-Za-z0-9_-]{1,64}\z",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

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

    [HttpPost]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        // Writes stay disabled unless the runtime explicitly opts in. Reads use their own
        // independent flag, so enabling writes never turns reads on (and vice versa).
        if (!configuration.GetValue<bool>("Recurring:EnableWrites"))
            return Error(404, "NOT_FOUND");

        var subjects = User.FindAll("sub").Select(claim => claim.Value).ToArray();
        if (User.Identity?.IsAuthenticated != true || subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0]))
            return Error(401, "UNAUTHENTICATED");
        var actor = subjects[0];

        if (Request.Query.Count != 0
            || !string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(), "application/json",
                StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var keyValues)
            || keyValues.Count != 1 || keyValues[0] is not { } credential
            || !IdempotencyKeyPattern.IsMatch(credential))
            return Error(400, "INVALID_IDEMPOTENCY_KEY");
        if (Request.ContentLength > 65536)
            return Error(400, "LIMIT_EXCEEDED");

        CreatePublication input;
        byte[] body;
        try
        {
            body = await ReadBodyAsync(ct);
            input = PublicationJsonInput.ParseCreate(StrictUtf8.GetString(body));
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        var binding = new CommandBinding(actor, environment.EnvironmentName, "CREATE_PUBLICATION", null,
            CandidateCommandFingerprint.Compute("CREATE_PUBLICATION", null, body));
        if (!CandidateKeyRules.ValidBinding(binding))
            return Error(400, "INVALID_REQUEST");

        var intentId = DeriveIntentId(actor, environment.EnvironmentName, credential);
        try
        {
            var prepared = PublicationService.PrepareCreation(actor, input);
            if (!await authority.CanWriteAsync(actor, prepared, ct))
                return Error(403, "FORBIDDEN");

            var now = clock.GetUtcNow();
            using var session = await database.Client.StartSessionAsync(cancellationToken: ct);
            var receipt = await session.WithTransactionAsync(async (transaction, token) =>
            {
                // Recheck current authorization in the same unit as the write.
                if (!await authority.CanWriteAsync(actor, prepared, token))
                    throw new PublicationRuleException("FORBIDDEN", 403);
                return await publications.RecordCreationInTransactionAsync(
                    transaction, intentId, binding, prepared, now, token);
            }, new TransactionOptions(readConcern: ReadConcern.Snapshot,
                readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority), ct);

            PublicationView view;
            if (receipt.Replayed)
            {
                var stored = await publications.FindOwnedEntityAsync(actor, receipt.PublicationId, ct);
                if (stored is null) return Error(503, "RESULT_UNKNOWN");
                view = PublicationService.ToOwnerView(stored, true);
            }
            else
            {
                view = PublicationService.ToOwnerView(prepared, true);
            }

            Response.Headers["Idempotency-Replayed"] = receipt.Replayed ? "true" : "false";
            return new JsonResult(view) { StatusCode = 201 };
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException or InvalidOperationException
            or JsonException or KeyNotFoundException)
        {
            return Error(503, "RESULT_UNKNOWN");
        }
    }

    [HttpPatch("{publishedRouteId}")]
    public async Task<IActionResult> Update(string publishedRouteId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableWrites"))
            return Error(404, "NOT_FOUND");

        var subjects = User.FindAll("sub").Select(claim => claim.Value).ToArray();
        if (User.Identity?.IsAuthenticated != true || subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0]))
            return Error(401, "UNAUTHENTICATED");
        var actor = subjects[0];

        if (!ResourceIdPattern.IsMatch(publishedRouteId) || Request.Query.Count != 0
            || !string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(), "application/json",
                StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var keyValues)
            || keyValues.Count != 1 || keyValues[0] is not { } credential
            || !IdempotencyKeyPattern.IsMatch(credential))
            return Error(400, "INVALID_IDEMPOTENCY_KEY");
        if (Request.ContentLength > 65536)
            return Error(400, "LIMIT_EXCEEDED");

        UpdatePublication input;
        byte[] body;
        try
        {
            body = await ReadBodyAsync(ct);
            input = PublicationJsonInput.ParseUpdate(StrictUtf8.GetString(body));
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        var binding = new CommandBinding(actor, environment.EnvironmentName, "UPDATE_PUBLICATION", publishedRouteId,
            CandidateCommandFingerprint.Compute("UPDATE_PUBLICATION", publishedRouteId, body));
        if (!CandidateKeyRules.ValidBinding(binding))
            return Error(400, "INVALID_REQUEST");

        var intentId = DeriveIntentId(actor, environment.EnvironmentName, credential);
        try
        {
            var now = clock.GetUtcNow();
            using var session = await database.Client.StartSessionAsync(cancellationToken: ct);
            var receipt = await session.WithTransactionAsync(async (transaction, token) =>
            {
                var replayed = await publications.FindUpdateReceiptInTransactionAsync(
                    transaction, intentId, binding, now, token);
                if (replayed is not null) return replayed;
                var current = await publications.FindOwnedEntityInTransactionAsync(transaction, actor,
                    publishedRouteId, token) ?? throw new PublicationRuleException("NOT_FOUND", 404);
                var (changed, _) = PublicationService.PrepareUpdate(actor, current, input);
                if (!await authority.CanWriteAsync(actor, changed, token))
                    throw new PublicationRuleException("FORBIDDEN", 403);
                return await publications.RecordUpdateInTransactionAsync(
                    transaction, intentId, binding, current, changed, now, token);
            }, new TransactionOptions(readConcern: ReadConcern.Snapshot,
                readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority), ct);

            var stored = await publications.FindOwnedEntityAsync(actor, receipt.PublicationId, ct);
            if (stored is null) return Error(503, "RESULT_UNKNOWN");
            Response.Headers["Idempotency-Replayed"] = receipt.Replayed ? "true" : "false";
            return new JsonResult(PublicationService.ToOwnerView(stored, true)) { StatusCode = 200 };
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException or InvalidOperationException
            or JsonException or KeyNotFoundException)
        {
            return Error(503, "RESULT_UNKNOWN");
        }
    }

    private async Task<byte[]> ReadBodyAsync(CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            var read = await Request.Body.ReadAsync(chunk, ct);
            if (read == 0) break;
            if (buffer.Length + read > 65536)
                throw new PublicationRuleException("LIMIT_EXCEEDED", 400);
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static Guid DeriveIntentId(string actor, string environment, string credential)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{actor}\n{environment}\n{credential}"));
        return new Guid(digest.AsSpan(0, 16));
    }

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
