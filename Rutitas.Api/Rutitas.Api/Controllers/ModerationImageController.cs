using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;

namespace Rutitas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/moderation")]
public sealed class ModerationImageController(
    ContentSafetyRuntime runtime)
    : ControllerBase
{
    private const int MaxImageBytes =
        4 * 1024 * 1024;

    private const int MaxRequestBytes =
        MaxImageBytes + 65536;

    [HttpPost("image")]
    [Consumes("multipart/form-data")]
    [EnableRateLimiting("moderation-image")]
    [RequestSizeLimit(MaxRequestBytes)]
    [ModerationBodyLimit(MaxRequestBytes)]
    [RequestFormLimits(
        MultipartBodyLengthLimit = MaxRequestBytes,
        ValueCountLimit = 4,
        ValueLengthLimit = 1024,
        KeyLengthLimit = 128,
        MultipartHeadersCountLimit = 8,
        MultipartHeadersLengthLimit = 4096,
        MemoryBufferThreshold = MaxRequestBytes)]
    public async Task<IActionResult> ModerateImage(
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        if (!runtime.Enabled ||
            runtime.ImageService is not { } service)
        {
            return Problem(
                title: "Moderation unavailable.",
                statusCode: 503);
        }

        var ownerId = User.FindFirst("sub")?.Value;

        if (string.IsNullOrWhiteSpace(ownerId) ||
            !long.TryParse(
                User.FindFirst("sessionVersion")?.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var sessionVersion) ||
            sessionVersion < 1)
        {
            return Problem(
                title: "Operation not authorized.",
                statusCode: 403);
        }

        if (Request.ContentLength > MaxRequestBytes)
        {
            return Problem(
                title: "Image request too large.",
                statusCode: 413);
        }

        if (!Request.HasFormContentType)
        {
            return Problem(
                title: "Unsupported media type.",
                statusCode: 415);
        }

        try
        {
            var form = await Request.ReadFormAsync(
                cancellationToken);

            // Do not accept ownerId, decision, resourceId,
            // external URLs or additional client fields.
            if (form.Count != 1 ||
                !form.TryGetValue("context", out var contexts) ||
                contexts.Count != 1 ||
                form.Files.Count != 1 ||
                form.Files[0].Name != "image")
            {
                return Problem(
                    title: "Invalid moderation request.",
                    statusCode: 400);
            }

            var context = contexts[0] switch
            {
                "profile_photo" =>
                    ModerationContext.ProfilePhoto,

                "vehicle_photo" =>
                    ModerationContext.VehiclePhoto,

                _ => (ModerationContext)0
            };

            if (!ModerationContexts.IsImage(context))
            {
                return Problem(
                    title: "Invalid moderation context.",
                    statusCode: 400);
            }

            var file = form.Files[0];

            if (file.Length > MaxImageBytes)
            {
                return Problem(
                    title: "Image too large.",
                    statusCode: 413);
            }

            if (file.Length <= 0)
            {
                return Problem(
                    title: "Invalid image.",
                    statusCode: 400);
            }

            if (file.ContentType is not
                ("image/jpeg" or "image/png"))
            {
                return Problem(
                    title: "Unsupported image format.",
                    statusCode: 415);
            }

            var bytes = new byte[(int)file.Length];

            using var input = file.OpenReadStream();

            await input.ReadExactlyAsync(
                bytes,
                cancellationToken);

            var result = await service
                .EvaluateSyntheticImageAsync(
                    new ImageModerationRequest(
                        context,
                        bytes,
                        file.ContentType),
                    ownerId,
                    sessionVersion,
                    Guid.NewGuid().ToString("N"),
                    1,
                    cancellationToken);

            var decision = result.Decision switch
            {
                ModerationDecision.Approved =>
                    "approved",

                ModerationDecision.PendingReview =>
                    "pending_review",

                ModerationDecision.Rejected =>
                    "rejected",

                _ => throw
                    new InvalidModerationProviderResultException()
            };

            return Ok(
                new ModerationResponseDto(
                    result.ModerationId,
                    decision,
                    result.PolicyVersion,
                    result.EvaluatedAtUtc));
        }
        catch (ImageContentValidationException exception)
        {
            var status = exception.Failure switch
            {
                ImageValidationFailure.TooLarge => 413,
                ImageValidationFailure.UnsupportedFormat => 415,
                ImageValidationFailure.Busy => 503,
                _ => 400
            };

            return Problem(
                title: "Image validation failed.",
                statusCode: status);
        }
        catch (InvalidModerationProviderResultException)
        {
            return Problem(
                title: "Invalid moderation provider response.",
                statusCode: 502);
        }
        catch (ModerationUnavailableException)
        {
            return Problem(
                title: "Moderation unavailable.",
                statusCode: 503);
        }
        catch (TimeoutException)
        {
            return Problem(
                title: "Moderation timed out.",
                statusCode: 504);
        }
        catch (BadHttpRequestException exception)
        {
            return Problem(
                title: "Invalid image request.",
                statusCode: exception.StatusCode == 413
                    ? 413
                    : 400);
        }
        catch (InvalidDataException)
        {
            return Problem(
                title: "Invalid multipart request.",
                statusCode: 400);
        }
        catch (EndOfStreamException)
        {
            return Problem(
                title: "Incomplete image request.",
                statusCode: 400);
        }
        catch (ArgumentException)
        {
            return Problem(
                title: "Invalid moderation request.",
                statusCode: 400);
        }
    }
}
