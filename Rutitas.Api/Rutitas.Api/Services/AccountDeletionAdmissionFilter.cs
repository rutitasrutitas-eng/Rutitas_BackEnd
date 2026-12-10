using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Rutitas.Api.Services;

public sealed class AccountDeletionAdmissionFilter(
    IAccountDeletionAdmission admission,
    ImmediateAccountDeletion? immediateDeletion = null) : IActionFilter
{
    public void OnActionExecuting(
        ActionExecutingContext context)
    {
        if (immediateDeletion is { Enabled: true } || admission.CanSchedule)
            return;

        context.HttpContext.Response.Headers.CacheControl =
            "no-store";

        context.Result = new ObjectResult(
            new ProblemDetails
            {
                Title = "Account deletion temporarily unavailable.",
                Status = 503
            })
        {
            StatusCode = 503,
            ContentTypes = { "application/problem+json" }
        };
    }

    public void OnActionExecuted(
        ActionExecutedContext context)
    {
    }
}
