using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Rutitas.Api.Services;
using Rutitas.Application.Moderation;

namespace Rutitas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/moderation")]
public sealed class ModerationController(
    ContentSafetyRuntime runtime)
    : ControllerBase
{
    [HttpPost("text")]
    [Consumes("application/json")]
    [EnableRateLimiting("moderation-text")]
    [RequestSizeLimit(32768)]
    [ModerationBodyLimit(32768)]
    public async Task<IActionResult> ModerateText(
        [FromBody] ModerationTextDto request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        if (!runtime.Enabled || runtime.Service is null)
        {
            return Problem(
                title: "Moderation unavailable.",
                statusCode: 503);
        }

        var ownerId = User.FindFirst("sub")?.Value;

        var versionClaim =
            User.FindFirst("sessionVersion")?.Value;

        if (string.IsNullOrWhiteSpace(ownerId) ||
            !long.TryParse(
                versionClaim,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var sessionVersion) ||
            sessionVersion < 1)
        {
            return Problem(
                title: "Operation not authorized.",
                statusCode: 403);
        }

        var context = request.Context switch
        {
            "profile_description" =>
                ModerationContext.ProfileDescription,

            "vehicle_description" =>
                ModerationContext.VehicleDescription,

            "review" =>
                ModerationContext.Review,

            _ => (ModerationContext)0
        };

        if (!ModerationContexts.IsText(context) ||
            !ModerationTextValidation.IsValid(request.Text))
        {
            return Problem(
                title: "Invalid moderation request.",
                statusCode: 400);
        }

        try
        {
            // Internal synthetic resource, not a real
            // profile, vehicle or review identifier.
            var resourceId = Guid.NewGuid().ToString("N");

            var result = await runtime.Service
                .EvaluateSyntheticTextAsync(
                    new TextModerationRequest(
                        context, request.Text!),
                    ownerId,
                    sessionVersion,
                    resourceId,
                    1,
                    cancellationToken);

            var decision = result.Decision switch
            {
                ModerationDecision.Approved =>
                    "approved",

                ModerationDecision.Rejected =>
                    "rejected",

                ModerationDecision.PendingReview =>
                    "pending_review",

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
        catch (ArgumentException)
        {
            return Problem(
                title: "Invalid moderation request.",
                statusCode: 400);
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
    }
}
