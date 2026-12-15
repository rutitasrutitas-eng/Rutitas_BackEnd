using Rutitas.Application.Moderation;

namespace Rutitas.Api.Services;

public enum TextWriteVerdict
{
    Allowed = 0,
    Rejected = 1,
    Unavailable = 2
}

// Mandatory server-side moderation for free text accepted by business
// writes (displayName, vehicle make/model/color). Disabled unless
// ContentSafety:EnforceTextWrites is true. When enforced it fails closed:
// rejected text yields Rejected, and pending review, provider failure,
// timeout or a missing runtime yield Unavailable. Callers must persist
// nothing unless the verdict is Allowed. Text is never logged.
public sealed class TextWriteModeration(
    ContentSafetyRuntime runtime,
    IConfiguration configuration,
    ILogger<TextWriteModeration> logger)
{
    public const string EnforceKey = "ContentSafety:EnforceTextWrites";

    public bool Enforced => configuration.GetValue<bool>(EnforceKey);

    public async Task<TextWriteVerdict> EvaluateAsync(
        ModerationContext context,
        IEnumerable<string?> fields,
        CancellationToken cancellationToken)
    {
        if (!Enforced)
        {
            return TextWriteVerdict.Allowed;
        }

        var parts = fields
            .Where(field => !string.IsNullOrWhiteSpace(field))
            .Select(field => field!.Trim())
            .Distinct(StringComparer.Ordinal) // one provider call per write, no repeats
            .ToArray();

        if (parts.Length == 0)
        {
            return TextWriteVerdict.Allowed;
        }

        if (runtime.Service is null)
        {
            logger.LogWarning(
                "Text write moderation enforced but unavailable for {Context}",
                context);
            return TextWriteVerdict.Unavailable;
        }

        try
        {
            var decision = await runtime.Service.EvaluateWriteTextAsync(
                new TextModerationRequest(context, string.Join('\n', parts)),
                cancellationToken);

            return decision switch
            {
                ModerationDecision.Approved => TextWriteVerdict.Allowed,
                ModerationDecision.Rejected => TextWriteVerdict.Rejected,
                _ => TextWriteVerdict.Unavailable
            };
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is ModerationUnavailableException
            or TimeoutException
            or InvalidModerationProviderResultException
            or ArgumentException)
        {
            logger.LogWarning(
                "Text write moderation failed closed for {Context}: {Failure}",
                context, ex.GetType().Name);
            return TextWriteVerdict.Unavailable;
        }
    }

    // Resolved per request so controllers keep their existing
    // constructors. Program.cs validates the registration at startup;
    // a controller without services (direct unit tests) is not enforced.
    public static TextWriteModeration? From(HttpContext? context) =>
        context?.RequestServices?.GetService<TextWriteModeration>();
}
