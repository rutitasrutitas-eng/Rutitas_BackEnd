using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rutitas.Api.Maps;
using Rutitas.Application.Maps;

namespace Rutitas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/maps")]
public sealed class MapsController : ControllerBase
{
    private readonly IMapsProvider _provider;

    private readonly MapsRuntime _runtime;

    public MapsController(
        IMapsProvider provider,
        MapsRuntime runtime)
    {
        _provider = provider;
        _runtime = runtime;
    }

    [HttpGet("search")]
    public Task<IActionResult> Search(
        CancellationToken cancellationToken) =>
        Run(false, async () =>
        {
            var parameters = Request.Query;

            MapsRequestReader.ValidateQuery(
                parameters,
                "q", "limit", "countryCode",
                "latitude", "longitude");

            var query = new SearchQuery(
                MapsRequestReader.Value(
                    parameters, "q") ?? "",
                MapsRequestReader.Limit(parameters),
                MapsRequestReader.Value(
                    parameters, "countryCode", "MX")!,
                MapsRequestReader.Position(
                    parameters, false));

            MapsValidator.ValidateSearch(query);

            var result =
                await _runtime.ExecuteAsync(
                    token => _provider.SearchAsync(
                        query, token),
                    cancellationToken);

            MapsOutputValidator.ValidateSearch(
                result, query, _runtime.Provider);

            return Ok(new
            {
                provider = _runtime.Provider,
                items = result
            });
        });

    [HttpGet("geocode")]
    public Task<IActionResult> Geocode(
        CancellationToken cancellationToken) =>
        Run(false, async () =>
        {
            var parameters = Request.Query;

            MapsRequestReader.ValidateQuery(
                parameters,
                "address", "countryCode");

            var address =
                MapsRequestReader.Value(
                    parameters, "address") ?? "";

            var country =
                MapsRequestReader.Value(
                    parameters, "countryCode", "MX")!;

            MapsValidator.ValidateGeocode(
                address, country);

            var result =
                await _runtime.ExecuteAsync(
                    token => _provider.GeocodeAsync(
                        address, country, token),
                    cancellationToken);

            if (result is null)
                return Failure(404);

            MapsOutputValidator.ValidatePlace(
                result, _runtime.Provider, requireProviderId: false);

            if (result.CountryCode != country)
                throw new MapsProviderException();

            return Ok(result);
        });

    [HttpGet("reverse-geocode")]
    public Task<IActionResult> ReverseGeocode(
        CancellationToken cancellationToken) =>
        Run(false, async () =>
        {
            var parameters = Request.Query;

            MapsRequestReader.ValidateQuery(
                parameters,
                "latitude", "longitude");

            var position =
                MapsRequestReader.Position(
                    parameters, true)!;

            var result =
                await _runtime.ExecuteAsync(
                    token => _provider
                        .ReverseGeocodeAsync(
                            position, token),
                    cancellationToken);

            if (result is null)
                return Failure(404);

            MapsOutputValidator.ValidatePlace(
                result, _runtime.Provider, requireProviderId: false);

            return Ok(result);
        });

    [HttpPost("directions")]
    public Task<IActionResult> Directions(
        CancellationToken cancellationToken) =>
        Run(true, async () =>
        {
            MapsRequestReader.ValidateQuery(
                Request.Query);

            var query =
                await MapsRequestReader
                    .ReadDirectionsAsync(
                        Request,
                        cancellationToken);

            var result =
                await _runtime.ExecuteAsync(
                    token => _provider.DirectionsAsync(
                        query, token),
                    cancellationToken);

            if (result is null)
                return Failure(404);

            MapsOutputValidator.ValidateDirections(
                result, query, _runtime.Provider);

            return Ok(result);
        });

    private async Task<IActionResult> Run(
        bool directions,
        Func<Task<IActionResult>> action)
    {
        var subject =
            User.FindFirst("sub")?.Value;

        if (string.IsNullOrWhiteSpace(subject))
            return Failure(403);

        if (!_runtime.Enabled)
            return Failure(503);

        if (!_runtime.TryAdmit(
                subject,
                directions,
                out var retryAfter))
        {
            Response.Headers.RetryAfter =
                retryAfter.ToString(
                    System.Globalization
                        .CultureInfo.InvariantCulture);

            return Failure(429);
        }

        try
        {
            return await action();
        }
        catch (ArgumentException)
        {
            return Failure(400);
        }
        catch (JsonException)
        {
            return Failure(400);
        }
        catch (BadHttpRequestException ex)
        {
            return Failure(ex.StatusCode == 413 ? 413 : 400);
        }
        catch (MapsProviderException)
        {
            return Failure(502);
        }
        catch (MapsUnavailableException)
        {
            return Failure(503);
        }
        catch (TimeoutException)
        {
            return Failure(504);
        }
    }

    private ObjectResult Failure(int status) =>
        Problem(
            statusCode: status,
            title: status switch
            {
                400 => "Invalid maps request.",
                403 => "Forbidden.",
                404 => "Maps result not found.",
                413 => "Maps request body too large.",
                429 => "Too many requests.",
                502 => "Invalid maps provider response.",
                503 => "Maps unavailable.",
                504 => "Maps provider timeout.",
                _ => "Maps request failed."
            });
}
