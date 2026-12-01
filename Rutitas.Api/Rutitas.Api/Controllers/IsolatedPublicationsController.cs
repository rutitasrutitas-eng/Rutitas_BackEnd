using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rutitas.Application.RecurringPublications;

namespace Rutitas.Api.Controllers;

// Deliberately NOT discoverable by MVC. No DI registration or connected writes.
[NonController]
[Authorize]
[Route("api/v1/published-routes")]
public sealed class IsolatedPublicationsController(PublicationService service) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> List(string scope = "visible", int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default) => Read(async actor =>
            await service.ListAsync(actor, scope, page, pageSize, cancellationToken));

    [HttpGet("{publishedRouteId}")]
    public Task<IActionResult> Detail(string publishedRouteId, CancellationToken cancellationToken = default) =>
        Read(async actor => await service.GetAsync(actor, publishedRouteId, cancellationToken));

    [HttpPost]
    public IActionResult CreateDisabled() => WritesDisabled();

    [HttpPatch("{publishedRouteId}")]
    public IActionResult UpdateDisabled(string publishedRouteId) => WritesDisabled();

    private IActionResult WritesDisabled()
    {
        Response.Headers["Cache-Control"] = "no-store";
        return Error(503, "TEMPORARILY_UNAVAILABLE");
    }

    private async Task<IActionResult> Read(Func<string, Task<object>> operation)
    {
        Response.Headers["Cache-Control"] = "no-store";
        // Do not infer an actor from request inputs or multiple conflicting subjects.
        var subjects = User.FindAll("sub").Select(x => x.Value).ToArray();
        if (User.Identity?.IsAuthenticated != true || subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0]))
            return Error(401, "UNAUTHENTICATED");
        if (!ModelState.IsValid || Request.Query.Any(x => x.Value.Count > 1))
            return Error(400, "INVALID_REQUEST");
        try { return Ok(await operation(subjects[0])); }
        catch (PublicationRuleException ex) { return Error(ex.Status, ex.Code); }
    }

    private ObjectResult Error(int status, string code)
    {
        var result = new ObjectResult(new { type = "about:blank", title = "Publication request unavailable",
            status, traceId = HttpContext.TraceIdentifier, code }) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
