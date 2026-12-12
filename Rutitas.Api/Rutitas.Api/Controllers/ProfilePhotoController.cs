using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MongoDB.Driver;
using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;

namespace Rutitas.Api.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("moderation-image")]
[Route("api/v1/users/me/photo")]
public sealed class ProfilePhotoController(ProfilePhotoRuntime runtime) : ControllerBase
{
    private const int MaxImageBytes = 4 * 1024 * 1024;
    private const int MaxRequestBytes = MaxImageBytes + 65536;

    [HttpPut]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [ModerationBodyLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes, ValueCountLimit = 2,
        ValueLengthLimit = 1024, MemoryBufferThreshold = MaxRequestBytes)]
    public Task<IActionResult> Replace(CancellationToken ct) => Run(async (account, session) =>
    {
        var form = await Request.ReadFormAsync(ct);
        if (form.Count != 0 || form.Files.Count != 1 || form.Files[0].Name != "image")
            return Problem(statusCode: 400, title: "Invalid photo request.");

        var file = form.Files[0];
        if (file.Length > MaxImageBytes) return Problem(statusCode: 413, title: "Photo too large.");
        if (file.Length <= 0) return Problem(statusCode: 400, title: "Invalid photo.");
        if (file.ContentType is not ("image/jpeg" or "image/png"))
            return Problem(statusCode: 415, title: "Unsupported photo format.");

        using var input = file.OpenReadStream();
        var bytes = new byte[(int)file.Length];
        await input.ReadExactlyAsync(bytes, ct);
        var result = await runtime.Upload!.UploadAsync(account, session, bytes, file.ContentType, ct);
        return result is not null
            ? Ok(result)
            : Problem(statusCode: 422, title: "Profile photo rejected.",
                extensions: new Dictionary<string, object?> { ["code"] = "PHOTO_POLICY_REJECTED" });
    }, ct);

    [HttpGet]
    public Task<IActionResult> GetPhoto(CancellationToken ct) => Run(async (account, session) =>
    {
        var photo = await runtime.Store!.ReadAsync(account, session, ct);
        return photo is null ? NotFound() : File(photo.Bytes, photo.ContentType);
    }, ct);

    [HttpDelete]
    public Task<IActionResult> Remove(CancellationToken ct) => Run(async (account, session) =>
    {
        await runtime.Store!.RemoveAsync(account, session, ct);
        return NoContent();
    }, ct);

    private async Task<IActionResult> Run(Func<string, long, Task<IActionResult>> action, CancellationToken ct)
    {
        if (runtime.Upload is null) return NotFound();
        var account = User.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(account) || !long.TryParse(User.FindFirst("sessionVersion")?.Value,
            NumberStyles.None, CultureInfo.InvariantCulture, out var session) || session < 1)
            return Unauthorized();

        try
        {
            return await action(account, session);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (ImageContentValidationException ex)
        {
            return Problem(title: "Photo validation failed.", statusCode: ex.Failure switch
            {
                ImageValidationFailure.TooLarge => 413,
                ImageValidationFailure.UnsupportedFormat => 415,
                ImageValidationFailure.Busy => 503,
                _ => 400
            });
        }
        catch (BadHttpRequestException ex)
        {
            return Problem(statusCode: ex.StatusCode == 413 ? 413 : 400, title: "Invalid photo request.");
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            return Problem(statusCode: 400, title: "Invalid photo request.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is MongoException or TimeoutException
            or HttpRequestException or InvalidOperationException or ModerationUnavailableException or OperationCanceledException)
        {
            return Problem(statusCode: 503, title: "Profile photos unavailable.");
        }
    }
}
