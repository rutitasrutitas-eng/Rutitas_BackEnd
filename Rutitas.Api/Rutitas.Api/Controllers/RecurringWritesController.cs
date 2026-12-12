using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using Rutitas.Api.Controllers;
using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Application.RecurringTrips;
using Rutitas.Domain.Entities;
using Rutitas.Domain.RecurringBookings;
using Rutitas.Domain.RecurringTrips;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Controllers;

// Candidate product surface for the four remaining recurring writes:
//   PATCH  /api/v1/trips/{tripInstanceId}            (EDIT only)
//   POST   /api/v1/trips/{tripInstanceId}/cancel
//   POST   /api/v1/trips/{tripInstanceId}/bookings
//   POST   /api/v1/bookings/{bookingId}/cancel
// Each operation has its own default-off flag. Rescheduling is additionally gated by
// Recurring:EnableTripReschedule and uses separate idempotent PREPARED/CANCEL/ACTIVATE
// or DISCARD commands. Existing bookings are cancelled with the original, never transferred.
[Authorize]
[EnableRateLimiting("routes")]
[Route("api/v1")]
public sealed class RecurringWritesController(IMongoDatabase database,
    MongoPublicationQueries publications, MongoRecurringMutationStore store,
    MongoIdempotencyCredentialStore idempotency,
    IVehicleEligibilityAuthority vehicles, IUserRepository users, TimeProvider clock,
    IHostEnvironment environment, IConfiguration configuration,
    ILogger<RecurringWritesController> logger) : ControllerBase
{
    private static readonly Regex IdempotencyKeyPattern =
        new(@"\A[A-Za-z0-9._~-]{32,2048}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record MutationResult(int Status, object? Payload, string? Code);

    [HttpPatch("trips/{tripInstanceId}")]
    public async Task<IActionResult> UpdateTrip(string tripInstanceId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableTripEdit")
            && !configuration.GetValue<bool>("Recurring:EnableTripReschedule"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!TripScheduleRules.ValidId(tripInstanceId) || Request.Query.Count != 0
            || !IsJson() || Request.ContentLength > 65536)
            return Error(400, "INVALID_REQUEST");
        if (!TryIdempotencyKey(out var credential)) return Error(400, "INVALID_IDEMPOTENCY_KEY");

        TripEditRequest input;
        byte[] body;
        try
        {
            body = await ReadBodyAsync(ct);
            input = RecurringMutationJsonInput.ParseEdit(StrictUtf8.GetString(body));
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or DecoderFallbackException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        if (input.Command is "ACTIVATE" or "DISCARD"
            && !configuration.GetValue<bool>("Recurring:EnableTripReschedule"))
            return Error(409, "RESCHEDULE_NOT_ENABLED");
        if (input.Command == "EDIT" && !configuration.GetValue<bool>("Recurring:EnableTripEdit"))
            return Error(404, "NOT_FOUND");

        return await ExecuteAsync(actor, "UPDATE_TRIP", tripInstanceId, credential, body,
            (session, now, token) => ChangeTripAsync(actor, tripInstanceId, input, session, now, token), ct);
    }

    [HttpPost("trips/{tripInstanceId}/cancel")]
    public async Task<IActionResult> CancelTrip(string tripInstanceId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableTripCancel"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!TripScheduleRules.ValidId(tripInstanceId) || Request.Query.Count != 0
            || !IsJson() || Request.ContentLength > 65536)
            return Error(400, "INVALID_REQUEST");
        if (!TryIdempotencyKey(out var credential)) return Error(400, "INVALID_IDEMPOTENCY_KEY");

        TripCancelRequest input;
        byte[] body;
        try
        {
            body = await ReadBodyAsync(ct);
            input = RecurringMutationJsonInput.ParseCancel(StrictUtf8.GetString(body));
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or DecoderFallbackException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        if (input.ReasonCode == "RESCHEDULE"
            && !configuration.GetValue<bool>("Recurring:EnableTripReschedule"))
            return Error(409, "RESCHEDULE_NOT_ENABLED");

        return await ExecuteAsync(actor, "CANCEL_TRIP", tripInstanceId, credential, body,
            (session, now, token) => CancelTripAsync(actor, tripInstanceId, input, session, now, token), ct);
    }

    [HttpPost("trips/{tripInstanceId}/bookings")]
    public async Task<IActionResult> CreateBooking(string tripInstanceId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableBookingCreate"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!TripScheduleRules.ValidId(tripInstanceId) || Request.Query.Count != 0
            || !IsJson() || Request.ContentLength > 65536)
            return Error(400, "INVALID_REQUEST");
        if (!TryIdempotencyKey(out var credential)) return Error(400, "INVALID_IDEMPOTENCY_KEY");

        BookingCreateRequest input;
        byte[] body;
        try
        {
            body = await ReadBodyAsync(ct);
            input = RecurringMutationJsonInput.ParseBooking(StrictUtf8.GetString(body));
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or DecoderFallbackException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        return await ExecuteAsync(actor, "CREATE_BOOKING", tripInstanceId, credential, body,
            (session, now, token) => CreateBookingAsync(actor, tripInstanceId, input, session, now, token), ct);
    }

    [HttpPost("bookings/{bookingId}/cancel")]
    public async Task<IActionResult> CancelBooking(string bookingId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableBookingCancel"))
            return Error(404, "NOT_FOUND");
        if (!TryActor(out var actor)) return Error(401, "UNAUTHENTICATED");
        if (!TripScheduleRules.ValidId(bookingId) || Request.Query.Count != 0
            || Request.ContentLength is > 0 || Request.ContentType is not null)
            return Error(400, "INVALID_REQUEST");
        if (!TryIdempotencyKey(out var credential)) return Error(400, "INVALID_IDEMPOTENCY_KEY");

        var body = (byte[]?)null;
        return await ExecuteAsync(actor, "CANCEL_BOOKING", bookingId, credential, body,
            (session, now, token) => CancelBookingAsync(actor, bookingId, session, now, token), ct);
    }

    private async Task<IActionResult> ExecuteAsync(string actor, string operation, string resource,
        string credential, byte[]? body,
        Func<IClientSessionHandle, DateTimeOffset, CancellationToken, Task<MutationResult>> mutate,
        CancellationToken ct)
    {
        var binding = new CommandBinding(actor, environment.EnvironmentName, operation, resource,
            CandidateCommandFingerprint.Compute(operation, resource, body));
        if (!CandidateKeyRules.ValidBinding(binding))
            return Error(400, "INVALID_REQUEST");
        var intentId = IdempotencyCredentialRules.DeriveMutationIntentId(actor,
            environment.EnvironmentName, credential);
        var credentialHash = IdempotencyCredentialRules.Hash(credential);
        var now = clock.GetUtcNow();
        try
        {
            using var session = await database.Client.StartSessionAsync(cancellationToken: ct);
            var receipt = await session.WithTransactionAsync(async (transaction, token) =>
            {
                var replay = await store.FindReceiptInTransactionAsync(
                    transaction, intentId, binding, now, token);
                if (replay is not null) return replay;

                var issued = await idempotency.FindInTransactionAsync(
                    transaction, credentialHash, token);
                MongoIdempotencyCredentialStore.Verify(issued, credentialHash, binding, now);

                MutationResult result;
                try
                {
                    result = await mutate(transaction, now, token);
                }
                catch (PublicationRuleException ex) when (ex.Status is 400 or 409)
                {
                    result = new MutationResult(ex.Status, null, ex.Code);
                }

                var payload = result.Payload is null ? null : JsonSerializer.Serialize(result.Payload, Json);
                await store.RecordResultInTransactionAsync(transaction, intentId, binding,
                    result.Status, payload, result.Code, now, token);
                return new RecurringMutationReceipt(result.Status, payload, result.Code, false);
            }, new TransactionOptions(readConcern: ReadConcern.Snapshot,
                readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority), ct);

            Response.Headers["Idempotency-Replayed"] = receipt.Replayed ? "true" : "false";
            if (receipt.Code is not null) return Error(receipt.Status, receipt.Code);
            if (receipt.Status == 204) return NoContent();
            return new ContentResult
            {
                StatusCode = receipt.Status,
                ContentType = "application/json",
                Content = receipt.Payload
            };
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException or InvalidOperationException
            or JsonException)
        {
            logger.LogWarning(ex, "Recurring write {Operation} on {Resource} failed", operation, resource);
            return Error(503, "RESULT_UNKNOWN");
        }
    }

    private Task<MutationResult> ChangeTripAsync(string actor, string tripId, TripEditRequest input,
        IClientSessionHandle session, DateTimeOffset now, CancellationToken ct) =>
        input.Command == "EDIT"
            ? EditAsync(actor, tripId, input, session, now, ct)
            : TransitionPreparedTripAsync(actor, tripId, input, session, now, ct);

    private async Task<MutationResult> EditAsync(string actor, string tripId, TripEditRequest input,
        IClientSessionHandle session, DateTimeOffset now, CancellationToken ct)
    {
        var current = await store.FindOwnedTripInTransactionAsync(session, actor, tripId, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        if (current.Version != input.ExpectedVersion)
            throw new PublicationRuleException("VERSION_CONFLICT", 409);
        if (current.Status != "SCHEDULED" || current.Departure <= now)
            throw new PublicationRuleException("TRIP_NOT_EDITABLE", 409);
        if (current.Occupied != 0)
            throw new PublicationRuleException("TRIP_HAS_ACTIVE_BOOKINGS", 409);

        var publication = await publications.FindOwnedEntityInTransactionAsync(
            session, actor, current.Publication, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        if (publication.Status != "PUBLISHED")
            throw new PublicationRuleException("NOT_FOUND", 404);

        var fields = input.Fields;
        var serviceDate = fields.ServiceDate ?? current.ServiceDate;
        var departureLocal = fields.DepartureLocalTime ?? current.DepartureLocalTime;
        var capacity = fields.Capacity ?? current.Capacity;
        var duration = fields.OperationalDurationMinutes ?? current.Duration;
        var wait = fields.WaitMinutes ?? current.Wait;
        var price = fields.PricePerSeat ?? current.Price;
        var vehicleId = fields.VehicleId ?? current.VehicleId;
        var pickupIds = fields.PickupPointIds
            ?? current.Pickups.Select(point => point.PickupPointId).ToArray();

        if (price.Currency != "MXN" || !TripScheduleRules.ValidId(vehicleId)
            || pickupIds.Length is < 1 or > 20
            || pickupIds.Any(id => !TripScheduleRules.ValidId(id))
            || pickupIds.Distinct(StringComparer.Ordinal).Count() != pickupIds.Length)
            throw new PublicationRuleException("INVALID_REQUEST", 400);

        var eligibility = await vehicles.ResolveAsync(actor, vehicleId, capacity, ct);
        if (!eligibility.IsEligible || eligibility.Vehicle is not { } vehicle)
            throw new PublicationRuleException("VEHICLE_NOT_ELIGIBLE", 409);
        if (!TripScheduleRules.ValidLimits(capacity, current.Occupied,
                vehicle.EnabledPassengerSeats, price.AmountMinor, duration, wait))
            throw new PublicationRuleException("VEHICLE_NOT_ELIGIBLE", 409);

        DateTimeOffset departure;
        try
        {
            departure = TripScheduleRules.ResolveDeparture(serviceDate, departureLocal,
                TripScheduleRules.PilotZone);
        }
        catch (ArgumentException)
        {
            throw new PublicationRuleException("TIME_INVALID", 400);
        }
        if (departure <= now.AddMinutes(TripScheduleRules.BookingCutoffMinutes)
            || departure > now.AddDays(TripScheduleRules.HorizonDays))
            throw new PublicationRuleException("TIME_INVALID", 400);

        var day = DateOnly.ParseExact(serviceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            .DayOfWeek.ToString()[..3].ToUpperInvariant();
        if (publication.Recurring && !publication.Days.Contains(day))
            throw new PublicationRuleException("TIME_INVALID", 400);

        var pickups = publication.PickupPoints
            .Where(point => pickupIds.Contains(point.PickupPointId, StringComparer.Ordinal))
            .OrderBy(point => point.Order)
            .ToArray();
        if (pickups.Length != pickupIds.Length)
            throw new PublicationRuleException("INVALID_REQUEST", 400);

        await store.LockGuardsInTransactionAsync(session, actor,
            new[] { current.VehicleId, vehicleId }, ct);
        var candidate = current with
        {
            ServiceDate = serviceDate,
            DepartureLocalTime = departureLocal,
            Departure = departure,
            Capacity = capacity,
            Duration = duration,
            Wait = wait,
            Price = price,
            VehicleId = vehicleId,
            Vehicle = new IsolatedTripVehicle(vehicleId, vehicle.Make, vehicle.Model,
                vehicle.Color, vehicle.EnabledPassengerSeats),
            Pickups = pickups
        };

        var conflicts = await store.FindPotentialConflictsInTransactionAsync(
            session, actor, vehicleId, current.Publication, ct);
        foreach (var row in conflicts.Where(row => row.Id != current.Id))
        {
            if (row.Publication == current.Publication && row.Departure == departure)
                throw new PublicationRuleException("DUPLICATE_TRIP_OCCURRENCE", 409);
            if (row.Status == "SCHEDULED" && TripScheduleRules.Incompatible(
                    new TripWindow(row.Owner, row.VehicleId, row.Departure, row.Duration),
                    new TripWindow(candidate.Owner, candidate.VehicleId, candidate.Departure,
                        candidate.Duration)))
                throw new PublicationRuleException(
                    row.Owner == actor ? "DRIVER_SCHEDULE_CONFLICT" : "VEHICLE_SCHEDULE_CONFLICT", 409);
        }

        if (JsonSerializer.Serialize(current, Json) == JsonSerializer.Serialize(candidate, Json))
            return new MutationResult(200,
                FunctionalTripsController.ProjectTrip(current, actor, CandidateBookingReason.None), null);

        candidate = candidate with
        {
            Version = current.Version + 1,
            ConditionsVersion = current.ConditionsVersion + 1
        };
        await store.ReplaceTripInTransactionAsync(session, current, candidate, ct);
        logger.LogInformation("Trip {TripId} edited by owner {OwnerId}", tripId, actor);
        return new MutationResult(200,
            FunctionalTripsController.ProjectTrip(candidate, actor, CandidateBookingReason.None), null);
    }

    private async Task<MutationResult> TransitionPreparedTripAsync(string actor, string tripId,
        TripEditRequest input, IClientSessionHandle session, DateTimeOffset now, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("Recurring:EnableTripReschedule"))
            throw new PublicationRuleException("RESCHEDULE_NOT_ENABLED", 409);

        var current = await store.FindOwnedTripInTransactionAsync(session, actor, tripId, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        if (current.Version != input.ExpectedVersion || current.Version >= RecurringMutationJsonInput.MaxVersion)
            throw new PublicationRuleException("VERSION_CONFLICT", 409);

        if (input.Command == "DISCARD")
        {
            if (current.Status != "PREPARED")
                throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE", 409);
            await store.LockGuardsInTransactionAsync(session, actor, [current.VehicleId], ct);
            var active = await store.FindActiveBookingsInTransactionAsync(session, current.Id, ct);
            if (current.Occupied != 0 || active.Length != 0)
                throw new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED", 409);
            var discarded = current with { Status = "DISCARDED", Version = current.Version + 1 };
            await store.ReplaceTripInTransactionAsync(session, current, discarded, ct);
            return new MutationResult(200,
                FunctionalTripsController.ProjectTrip(discarded, actor, CandidateBookingReason.BookingClosed), null);
        }

        if (input.Command != "ACTIVATE" || current.Status != "PREPARED" || current.Replaces is null)
            throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE", 409);

        var original = await store.FindOwnedTripInTransactionAsync(session, actor, current.Replaces, ct)
            ?? throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE", 409);
        if (original.Status != "CANCELLED" || original.CancelReason != "RESCHEDULE"
            || original.Replacement != current.Id || original.Publication != current.Publication)
            throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE", 409);

        await store.LockGuardsInTransactionAsync(session, actor,
            [original.VehicleId, current.VehicleId], ct);
        var activeBookings = await store.FindActiveBookingsInTransactionAsync(session, current.Id, ct);
        if (current.Occupied != 0 || activeBookings.Length != 0)
            throw new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED", 409);

        var candidate = await RevalidatePreparedTripAsync(actor, current, now, session, ct);
        var conflicts = await store.FindPotentialConflictsInTransactionAsync(
            session, actor, candidate.VehicleId, candidate.Publication, ct);
        foreach (var row in conflicts.Where(row => row.Id != current.Id))
        {
            if (row.Publication == candidate.Publication && row.Departure == candidate.Departure)
                throw new PublicationRuleException("DUPLICATE_TRIP_OCCURRENCE", 409);
            if (row.Status == "SCHEDULED" && TripScheduleRules.Incompatible(
                    new TripWindow(row.Owner, row.VehicleId, row.Departure, row.Duration),
                    new TripWindow(candidate.Owner, candidate.VehicleId, candidate.Departure,
                        candidate.Duration)))
                throw new PublicationRuleException(
                    row.Owner == actor ? "DRIVER_SCHEDULE_CONFLICT" : "VEHICLE_SCHEDULE_CONFLICT", 409);
        }

        var activated = candidate with
        {
            Status = "SCHEDULED",
            Version = current.Version + 1,
            ConditionsVersion = current.ConditionsVersion + 1
        };
        await store.ReplaceTripInTransactionAsync(session, current, activated, ct);
        logger.LogInformation("Prepared trip {TripId} activated by owner {OwnerId}", tripId, actor);
        return new MutationResult(200,
            FunctionalTripsController.ProjectTrip(activated, actor, CandidateBookingReason.None), null);
    }

    private async Task<FunctionalTripsController.TripRow> RevalidatePreparedTripAsync(string actor,
        FunctionalTripsController.TripRow prepared, DateTimeOffset now,
        IClientSessionHandle session, CancellationToken ct)
    {
        var publication = await publications.FindOwnedEntityInTransactionAsync(
            session, actor, prepared.Publication, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        if (publication.Status != "PUBLISHED")
            throw new PublicationRuleException("NOT_FOUND", 404);

        var user = await users.GetByIdAsync(actor, ct);
        if (user is null || user.Status != "active")
            throw new PublicationRuleException("UNAUTHENTICATED", 401);

        var eligibility = await vehicles.ResolveAsync(actor, prepared.VehicleId, prepared.Capacity, ct);
        if (!eligibility.IsEligible || eligibility.Vehicle is not { } vehicle
            || !TripScheduleRules.ValidLimits(prepared.Capacity, 0,
                vehicle.EnabledPassengerSeats, prepared.Price.AmountMinor, prepared.Duration, prepared.Wait))
            throw new PublicationRuleException("VEHICLE_NOT_ELIGIBLE", 409);

        DateTimeOffset departure;
        try
        {
            departure = TripScheduleRules.ResolveDeparture(prepared.ServiceDate,
                prepared.DepartureLocalTime, TripScheduleRules.PilotZone);
        }
        catch (ArgumentException)
        {
            throw new PublicationRuleException("TIME_INVALID", 400);
        }
        if (departure <= now.AddMinutes(TripScheduleRules.BookingCutoffMinutes)
            || departure > now.AddDays(TripScheduleRules.HorizonDays))
            throw new PublicationRuleException("TIME_INVALID", 400);

        var day = DateOnly.ParseExact(prepared.ServiceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            .DayOfWeek.ToString()[..3].ToUpperInvariant();
        if (publication.Recurring && !publication.Days.Contains(day))
            throw new PublicationRuleException("TIME_INVALID", 400);

        var pickupIds = prepared.Pickups.Select(point => point.PickupPointId).ToArray();
        var pickups = publication.PickupPoints
            .Where(point => pickupIds.Contains(point.PickupPointId, StringComparer.Ordinal))
            .OrderBy(point => point.Order).ToArray();
        if (pickups.Length != pickupIds.Length)
            throw new PublicationRuleException("INVALID_REQUEST", 400);

        return prepared with
        {
            Departure = departure,
            Origin = publication.Origin,
            Destination = publication.Destination,
            Pickups = pickups,
            Vehicle = new IsolatedTripVehicle(vehicle.VehicleId, vehicle.Make, vehicle.Model,
                vehicle.Color, vehicle.EnabledPassengerSeats),
            DriverPublicId = actor,
            DriverName = user.DisplayName
        };
    }

    private async Task<MutationResult> CancelTripAsync(string actor, string tripId,
        TripCancelRequest input, IClientSessionHandle session, DateTimeOffset now, CancellationToken ct)
    {
        var current = await store.FindOwnedTripInTransactionAsync(session, actor, tripId, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        if (current.Version != input.ExpectedVersion)
            throw new PublicationRuleException("VERSION_CONFLICT", 409);
        FunctionalTripsController.TripRow? replacement = null;
        if (input.ReasonCode == "RESCHEDULE")
        {
            if (!configuration.GetValue<bool>("Recurring:EnableTripReschedule"))
                throw new PublicationRuleException("RESCHEDULE_NOT_ENABLED", 409);
            replacement = await store.FindOwnedTripInTransactionAsync(
                session, actor, input.ReplacementTripInstanceId!, ct)
                ?? throw new PublicationRuleException("NOT_FOUND", 404);
            if (replacement.Id == current.Id || replacement.Status != "PREPARED"
                || replacement.Replaces != current.Id || replacement.Publication != current.Publication
                || replacement.PreparedAt is null || replacement.Occupied != 0)
                throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE", 409);
            var replacementBookings = await store.FindActiveBookingsInTransactionAsync(
                session, replacement.Id, ct);
            if (replacementBookings.Length != 0)
                throw new PublicationRuleException("REPLACEMENT_NOT_ACTIVATABLE", 409);
        }
        if (current.Status != "SCHEDULED" || current.Departure <= now)
            throw new PublicationRuleException("CANCELLATION_NOT_ALLOWED", 409);

        if (input.ReasonCode == "RESCHEDULE")
        {
            // A cancellation and every active-booking transition share one Mongo transaction.
            // The new trip remains PREPARED until a distinct ACTIVATE command succeeds.
        }

        await store.LockGuardsInTransactionAsync(session, actor,
            replacement is null ? [current.VehicleId] : [current.VehicleId, replacement.VehicleId], ct);
        var active = await store.FindActiveBookingsInTransactionAsync(session, current.Id, ct);
        if (active.Length > 4 || active.Sum(booking => booking.Seats) != current.Occupied
            || active.Select(booking => booking.Passenger).Distinct(StringComparer.Ordinal).Count()
                != active.Length)
            throw new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED", 409);

        var changed = current with
        {
            Status = "CANCELLED",
            Occupied = 0,
            Version = current.Version + 1,
            CancelledAt = now,
            CancelReason = input.ReasonCode,
            Replacement = replacement?.Id
        };
        await store.ReplaceTripInTransactionAsync(session, current, changed, ct);
        foreach (var booking in active)
            await store.MarkBookingCancelledInTransactionAsync(session, booking, now,
                input.ReasonCode, ct);

        logger.LogInformation("Trip {TripId} cancelled by owner {OwnerId}; {Count} bookings cancelled",
            tripId, actor, active.Length);
        return new MutationResult(200, new
        {
            tripInstanceId = changed.Id,
            status = changed.Status,
            version = changed.Version,
            cancelledAtUtc = now.UtcDateTime,
            reasonCode = input.ReasonCode,
            cancelledBookings = active.Length,
            eventsRecorded = active.Length
        }, null);
    }

    private async Task<MutationResult> CreateBookingAsync(string actor, string tripId,
        BookingCreateRequest request, IClientSessionHandle session, DateTimeOffset now,
        CancellationToken ct)
    {
        var trip = await store.FindTripInTransactionAsync(session, tripId, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        if (trip.Owner == actor)
            throw new PublicationRuleException("FORBIDDEN", 403);
        if (await publications.FindAsync(actor, trip.Publication, ct) is null)
            throw new PublicationRuleException("NOT_FOUND", 404);

        var user = await users.GetByIdAsync(actor, ct);
        if (user is null || user.Status != "active")
            throw new PublicationRuleException("UNAUTHENTICATED", 401);

        await store.LockGuardsInTransactionAsync(session, trip.Owner, new[] { trip.VehicleId }, ct);
        trip = await store.FindTripInTransactionAsync(session, tripId, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        var active = await store.FindActiveBookingsInTransactionAsync(session, trip.Id, ct);
        if (active.Length > 4 || active.Sum(booking => booking.Seats) != trip.Occupied
            || active.Select(booking => booking.Passenger).Distinct(StringComparer.Ordinal).Count()
                != active.Length)
            throw new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED", 409);

        var eligibility = await vehicles.ResolveAsync(trip.Owner, trip.VehicleId, trip.Capacity, ct);
        var facts = new BookingTripFacts(trip.Id, trip.Owner, trip.Status == "SCHEDULED",
            trip.Departure, trip.Capacity, trip.Occupied, true, eligibility.IsEligible,
            trip.ConditionsVersion, trip.Price.AmountMinor,
            trip.Pickups.Select(point => point.PickupPointId).ToArray());
        var plan = BookingRules.PlanReserve(actor, true, facts,
            new CandidateBookingRequest(request.Seats, request.PickupPointId,
                request.AcceptedConditionsVersion),
            active.Any(booking => booking.Passenger == actor), now);
        RequireBookingDecision(plan.Decision);
        if (trip.Version >= BookingRules.MaxVersion)
            throw new PublicationRuleException("VERSION_CONFLICT", 409);

        var price = plan.PriceSnapshot!;
        var pickup = trip.Pickups.Single(point => point.PickupPointId == request.PickupPointId);
        var booking = new FunctionalTripsController.BookingRow(Guid.NewGuid().ToString("N"),
            trip.Id, actor, request.Seats, "CONFIRMED", now.UtcDateTime, null,
            new FunctionalTripsController.AcceptedSnapshot(trip.ConditionsVersion,
                trip.Departure.UtcDateTime, trip.Origin, trip.Destination, pickup, trip.Price,
                new PublicationMoney(price.TotalMinor, "MXN"), request.Seats,
                new FunctionalTripsController.DriverProjection(trip.DriverPublicId, trip.DriverName),
                trip.Vehicle, now.UtcDateTime));

        await store.ReplaceTripInTransactionAsync(session, trip,
            trip with { Occupied = trip.Occupied + request.Seats, Version = trip.Version + 1 }, ct);
        await store.InsertBookingInTransactionAsync(session, booking, ct);
        logger.LogInformation("Booking {BookingId} created for trip {TripId} by {PassengerId}",
            booking.Id, tripId, actor);
        return new MutationResult(201, FunctionalTripsController.PassengerView(booking), null);
    }

    private async Task<MutationResult> CancelBookingAsync(string actor, string bookingId,
        IClientSessionHandle session, DateTimeOffset now, CancellationToken ct)
    {
        var booking = await store.FindBookingForPassengerInTransactionAsync(
            session, bookingId, actor, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        var trip = await store.FindTripInTransactionAsync(session, booking.Trip, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);

        await store.LockGuardsInTransactionAsync(session, trip.Owner, new[] { trip.VehicleId }, ct);
        booking = await store.FindBookingForPassengerInTransactionAsync(session, bookingId, actor, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);
        trip = await store.FindTripInTransactionAsync(session, booking.Trip, ct)
            ?? throw new PublicationRuleException("NOT_FOUND", 404);

        var active = await store.FindActiveBookingsInTransactionAsync(session, trip.Id, ct);
        if (active.Length > 4 || active.Sum(item => item.Seats) != trip.Occupied
            || active.Select(item => item.Passenger).Distinct(StringComparer.Ordinal).Count()
                != active.Length)
            throw new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED", 409);

        var facts = new BookingTripFacts(trip.Id, trip.Owner, trip.Status == "SCHEDULED",
            trip.Departure, trip.Capacity, trip.Occupied, true, true, trip.ConditionsVersion,
            trip.Price.AmountMinor, trip.Pickups.Select(point => point.PickupPointId).ToArray());
        var plan = BookingRules.PlanCancel(actor, true, facts,
            new CandidateBookingFacts(booking.Id, booking.Trip, booking.Passenger,
                booking.Status == "CONFIRMED" ? CandidateBookingState.Confirmed
                    : CandidateBookingState.Cancelled,
                booking.Seats), now);
        RequireBookingDecision(plan.Decision);
        if (trip.Version >= BookingRules.MaxVersion)
            throw new PublicationRuleException("VERSION_CONFLICT", 409);

        await store.ReplaceTripInTransactionAsync(session, trip,
            trip with { Occupied = trip.Occupied - plan.RestoreSeats, Version = trip.Version + 1 }, ct);
        await store.MarkBookingCancelledInTransactionAsync(session, booking, now,
            "PASSENGER_CANCELLED", ct);
        logger.LogInformation("Booking {BookingId} cancelled by {PassengerId}", bookingId, actor);
        return new MutationResult(204, null, null);
    }

    private static void RequireBookingDecision(CandidateReservationDecision decision)
    {
        if (decision == CandidateReservationDecision.Allowed) return;
        throw decision switch
        {
            CandidateReservationDecision.InvalidRequest
                or CandidateReservationDecision.UnknownPickupPoint =>
                new PublicationRuleException("INVALID_REQUEST", 400),
            CandidateReservationDecision.NotFound => new PublicationRuleException("NOT_FOUND", 404),
            CandidateReservationDecision.NotEligible =>
                new PublicationRuleException("FORBIDDEN", 403),
            CandidateReservationDecision.ConditionsChanged =>
                new PublicationRuleException("CONDITIONS_CHANGED", 409),
            CandidateReservationDecision.DuplicateActiveBooking =>
                new PublicationRuleException("DUPLICATE_ACTIVE_BOOKING", 409),
            CandidateReservationDecision.InsufficientSeats =>
                new PublicationRuleException("INSUFFICIENT_SEATS", 409),
            CandidateReservationDecision.BookingClosed =>
                new PublicationRuleException("BOOKING_CLOSED", 409),
            CandidateReservationDecision.OutsideHorizon =>
                new PublicationRuleException("OUTSIDE_HORIZON", 409),
            CandidateReservationDecision.HistoricalCapacityUnresolved =>
                new PublicationRuleException("HISTORICAL_CAPACITY_UNRESOLVED", 409),
            CandidateReservationDecision.AlreadyCancelled =>
                new PublicationRuleException("CANCELLATION_NOT_ALLOWED", 409),
            _ => new PublicationRuleException("TRIP_NOT_BOOKABLE", 409)
        };
    }

    private bool TryActor(out string actor)
    {
        var subjects = User.FindAll("sub").Select(claim => claim.Value).ToArray();
        actor = subjects.Length == 1 ? subjects[0] : string.Empty;
        return User.Identity?.IsAuthenticated == true && subjects.Length == 1
            && !string.IsNullOrWhiteSpace(actor);
    }

    private bool IsJson() => string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(),
        "application/json", StringComparison.OrdinalIgnoreCase);

    private bool TryIdempotencyKey(out string credential)
    {
        credential = string.Empty;
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var values)
            || values.Count != 1 || values[0] is not { } value
            || !IdempotencyKeyPattern.IsMatch(value))
            return false;
        credential = value;
        return true;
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

    private IActionResult Error(int status, string code)
    {
        var result = new ObjectResult(new
        {
            type = "about:blank",
            title = "Recurring write unavailable",
            status,
            traceId = HttpContext.TraceIdentifier,
            code
        })
        { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
