using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Api.Services;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;

namespace Rutitas.Api.Controllers;

// Candidate C08 surface:
//   POST /api/v1/idempotency/keys
//   GET  /api/v1/idempotency/keys/{intentId}          (C08-R1, read-only)
//   GET  /api/v1/idempotency/operations/{intentId}    (C08-R2, read-only)
// Server-side, secret-backed and gated by independent default-off flags. Recovery never
// creates an intent, reissues or rotates a credential, repeats a mutation or extends
// admission. Revocation is not part of the candidate contract and remains open.
[Authorize]
[EnableRateLimiting("routes")]
[Route("api/v1/idempotency")]
public sealed class IdempotencyController(MongoIdempotencyCredentialStore store,
    IdempotencyRecoveryService recovery,
    IConfiguration configuration, TimeProvider clock, IHostEnvironment environment,
    ILogger<IdempotencyController> logger) : ControllerBase
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [HttpPost("keys")]
    public async Task<IActionResult> Issue(CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableIdempotencyIssue"))
            return Error(404, "NOT_FOUND");

        if (!TryAccount(out var account))
            return Error(401, "UNAUTHENTICATED");

        if (Request.Query.Count != 0 || Request.ContentLength > 16384
            || !string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(), "application/json",
                StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");

        IdempotencyIssueRequest input;
        try
        {
            using var buffer = new MemoryStream();
            await Request.Body.CopyToAsync(buffer, ct);
            if (buffer.Length > 16384) return Error(400, "INVALID_REQUEST");
            input = IdempotencyCredentialRules.Parse(StrictUtf8.GetString(buffer.ToArray()));
        }
        catch (Exception ex) when (ex is ArgumentException or DecoderFallbackException)
        {
            return Error(400, "INVALID_REQUEST");
        }

        var secret = configuration["Recurring:IdempotencyKeySecret"];
        if (secret is null || secret.Length < IdempotencyCredentialRules.MinimumSecretLength)
        {
            logger.LogError("Idempotency issuance is enabled without a usable secret.");
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }

        string credential;
        try
        {
            credential = IdempotencyCredentialRules.Derive(secret, account,
                environment.EnvironmentName, input);
        }
        catch (InvalidOperationException)
        {
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }
        var hash = IdempotencyCredentialRules.Hash(credential);
        var now = clock.GetUtcNow();
        try
        {
            var existing = await store.FindByIntentAsync(account, environment.EnvironmentName,
                input.IntentId, ct);
            if (existing is not null)
                return ReplayIssue(input.IntentId, credential, existing);

            var document = new BsonDocument
            {
                { "_id", hash },
                { "account", account },
                { "environment", environment.EnvironmentName },
                { "intentId", input.IntentId.ToString("D") },
                { "operation", input.Operation },
                { "resource", input.ResourceId is null ? BsonNull.Value : new BsonString(input.ResourceId) },
                { "fingerprint", input.Fingerprint },
                { "issuedAtUtc", now.UtcDateTime },
                { "admissionExpiresAtUtc", now.Add(IdempotencyCredentialRules.Admission).UtcDateTime }
            };
            try
            {
                await store.InsertAsync(document, ct);
            }
            catch (PublicationRuleException ex) when (ex.Code == "IDEMPOTENCY_INTENT_CONFLICT")
            {
                var raced = await store.FindByIntentAsync(account, environment.EnvironmentName,
                    input.IntentId, ct);
                if (raced is null)
                    return Error(409, "IDEMPOTENCY_INTENT_CONFLICT");
                return ReplayIssue(input.IntentId, credential, raced);
            }
            logger.LogInformation("Idempotency credential issued for intent {IntentId}", input.IntentId);
            return Ok(Result(input.IntentId, credential, document));
        }
        catch (PublicationRuleException ex)
        {
            return Error(ex.Status, ex.Code);
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Idempotency credential issuance failed");
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }
    }

    private IActionResult ReplayIssue(Guid intentId, string credential, BsonDocument document)
    {
        if (!document.TryGetValue("_id", out var digest) || !digest.IsString)
            return Error(409, "IDEMPOTENCY_CREDENTIAL_UNAVAILABLE");
        if (!IdempotencyCredentialRules.DigestMatches(credential, digest.AsString))
            return Error(409, "IDEMPOTENCY_INTENT_CONFLICT");

        var admissionError = IdempotencyRecoveryService.CheckAdmission(document, clock.GetUtcNow(),
            out _, out _);
        return admissionError is null
            ? Ok(Result(intentId, credential, document))
            : Error(409, admissionError);
    }

    private static object Result(Guid intentId, string credential, BsonDocument document) => new
    {
        intentId = intentId.ToString("D"),
        idempotencyKey = credential,
        issuedAtUtc = document["issuedAtUtc"].AsBsonDateTime.ToUniversalTime().ToString("O"),
        admissionExpiresAtUtc = document["admissionExpiresAtUtc"].AsBsonDateTime
            .ToUniversalTime().ToString("O")
    };

    [HttpGet("keys/{intentId}")]
    [EnableRateLimiting("idempotency-recovery")]
    public async Task<IActionResult> RecoverKey(string intentId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableIdempotencyKeyRecovery"))
            return Error(404, "NOT_FOUND");
        if (!TryAccount(out var account)) return Error(401, "UNAUTHENTICATED");
        if (Request.Query.Count != 0
            || !IdempotencyCredentialRules.TryParseIntentId(intentId, out var intent))
            return Error(400, "INVALID_REQUEST");

        var secret = configuration["Recurring:IdempotencyKeySecret"];
        if (secret is null || secret.Length < IdempotencyCredentialRules.MinimumSecretLength)
        {
            logger.LogError("Idempotency recovery is enabled without a usable secret.");
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }

        try
        {
            var outcome = await recovery.RecoverKeyAsync(account, environment.EnvironmentName,
                intent, secret, ct);
            return outcome.Value is IdempotencyIssueResult result
                ? Ok(result)
                : Error(outcome.Status, outcome.Code ?? "TEMPORARILY_UNAVAILABLE");
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException)
        {
            logger.LogWarning(ex, "Idempotency credential recovery failed");
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }
    }

    [HttpGet("operations/{intentId}")]
    [EnableRateLimiting("idempotency-recovery")]
    public async Task<IActionResult> RecoverOperation(string intentId, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!configuration.GetValue<bool>("Recurring:EnableIdempotencyResultQuery"))
            return Error(404, "NOT_FOUND");
        if (!TryAccount(out var account)) return Error(401, "UNAUTHENTICATED");
        if (Request.Query.Count != 0
            || !IdempotencyCredentialRules.TryParseIntentId(intentId, out var intent))
            return Error(400, "INVALID_REQUEST");

        var secret = configuration["Recurring:IdempotencyKeySecret"];
        if (secret is null || secret.Length < IdempotencyCredentialRules.MinimumSecretLength)
        {
            logger.LogError("Idempotency recovery is enabled without a usable secret.");
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }

        try
        {
            var outcome = await recovery.RecoverResultAsync(account, environment.EnvironmentName,
                intent, secret, ct);
            return outcome.Value is IdempotencyOperationResult result
                ? Ok(result)
                : Error(outcome.Status, outcome.Code ?? "TEMPORARILY_UNAVAILABLE");
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException)
        {
            logger.LogWarning(ex, "Idempotency result recovery failed");
            return Error(503, "TEMPORARILY_UNAVAILABLE");
        }
    }

    private bool TryAccount(out string account)
    {
        var subjects = User.FindAll("sub").Select(claim => claim.Value).ToArray();
        account = subjects.Length == 1 ? subjects[0] : string.Empty;
        return User.Identity?.IsAuthenticated == true && subjects.Length == 1
            && !string.IsNullOrWhiteSpace(account);
    }

    private IActionResult Error(int status, string code)
    {
        var result = new ObjectResult(new
        {
            type = "about:blank",
            title = "Idempotency unavailable",
            status,
            traceId = HttpContext.TraceIdentifier,
            code
        })
        { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
