using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Controllers;

// Explicit test-host dependencies; no product DI registration.
public interface IIsolatedIssuePolicy
{
    bool IsActive(string actor);
    int AccessStatus(CommandBinding binding); // 200, 403 or 404 from trusted synthetic facts
    bool TryConsume(string actor, DateTimeOffset now);
    string ActiveKid { get; }
    byte[]? ResolveKey(string kid);
}

[NonController]
[Authorize]
[Route("api/v1/idempotency/keys")]
public sealed class IsolatedIdempotencyController(IsolatedC08IntentLedger ledger,
    IIsolatedIssuePolicy policy, TimeProvider clock, IWebHostEnvironment environment) : ControllerBase
{
    private const int MaxBody = 4096;
    [HttpPost]
    public async Task<IActionResult> Issue(CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!environment.IsEnvironment("Testing")) return Error(503, "TEMPORARILY_UNAVAILABLE");
        var subjects = User.FindAll("sub").Select(c => c.Value).ToArray();
        if (User.Identity?.IsAuthenticated != true || subjects.Length != 1 || !policy.IsActive(subjects[0]))
            return Error(401, "UNAUTHENTICATED");
        var actor = subjects[0];
        if (!policy.TryConsume(actor, clock.GetUtcNow())) return Error(429, "RATE_LIMITED");
        if (Request.Query.Count != 0 || !string.Equals(Request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");
        if (Request.ContentLength > MaxBody) return Error(400, "LIMIT_EXCEEDED");
        Guid id;
        CommandBinding binding;
        try
        {
            using var bytes = new MemoryStream();
            var buffer = new byte[1024];
            while (true)
            {
                var read = await Request.Body.ReadAsync(buffer.AsMemory(), ct);
                if (read == 0) break;
                if (bytes.Length + read > MaxBody) return Error(400, "LIMIT_EXCEEDED");
                bytes.Write(buffer, 0, read);
            }
            using var document = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) return Error(400, "INVALID_REQUEST");
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in document.RootElement.EnumerateObject())
            {
                if (p.Name is not ("intentId" or "operation" or "resourceId" or "fingerprint") ||
                    p.Value.ValueKind != JsonValueKind.String || !fields.TryAdd(p.Name, p.Value.GetString()!))
                    return Error(400, "INVALID_REQUEST");
            }
            if (!fields.TryGetValue("intentId", out var rawId) || !Guid.TryParseExact(rawId, "D", out id) || id == Guid.Empty ||
                !fields.TryGetValue("operation", out var operation) || !fields.TryGetValue("fingerprint", out var fingerprint))
                return Error(400, "INVALID_REQUEST");
            binding = new(actor, "testing", operation, fields.GetValueOrDefault("resourceId"), fingerprint);
            if (!CandidateKeyRules.ValidBinding(binding)) return Error(400, "INVALID_REQUEST");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException) { return Error(400, "INVALID_REQUEST"); }
        var access = CheckAccess(binding);
        if (access is not null) return access;
        try
        {
            // Explicit POST intent. No automatic renewal or retry on an uncertain acknowledgement.
            // This lab never purges intent rows; a new empty lab is a separate synthetic scope.
            var result = await ledger.IssueNewSyntheticAsync(id, binding, actor, "testing", true,
                policy.ActiveKid, policy.ResolveKey, clock.GetUtcNow(), ct);
            access = CheckAccess(binding);
            if (access is not null) return access;
            if ((result.State is SyntheticIssuanceState.Issued or SyntheticIssuanceState.Recovered) &&
                result.Credential is not null && result.Metadata is { } metadata)
            {
                // Recheck clock/key before returning, without claiming any business operation.
                if (CandidateKeyRules.Evaluate(result.Credential, binding, clock.GetUtcNow(), policy.ResolveKey,
                    new(EvidenceState.Missing)) != KeyDecision.AdmitCandidate)
                    return Error(409, "RESULT_UNKNOWN");
                return Ok(new { intentId = id, idempotencyKey = result.Credential,
                    issuedAtUtc = DateTimeOffset.FromUnixTimeSeconds(metadata.Issued).UtcDateTime,
                    admissionExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(metadata.Expires).UtcDateTime });
            }
            return result.State switch
            {
                SyntheticIssuanceState.Conflict => Error(409, "IDEMPOTENCY_KEY_REUSED"),
                SyntheticIssuanceState.Expired => Error(409, "IDEMPOTENCY_KEY_EXPIRED"),
                SyntheticIssuanceState.Unauthorized => Error(403, "FORBIDDEN"),
                _ => Error(503, "RESULT_UNKNOWN")
            };
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException)
        { return Error(503, "RESULT_UNKNOWN"); }
    }
    private IActionResult? CheckAccess(CommandBinding binding)
    {
        if (!policy.IsActive(binding.Account)) return Error(401, "UNAUTHENTICATED");
        return policy.AccessStatus(binding) switch
        {
            200 => null,
            403 => Error(403, "FORBIDDEN"),
            404 => Error(404, "NOT_FOUND"),
            _ => Error(503, "TEMPORARILY_UNAVAILABLE")
        };
    }
    private ObjectResult Error(int status, string code)
    {
        var result = new ObjectResult(new { type = "about:blank", title = "Idempotency request unavailable",
            status, traceId = HttpContext.TraceIdentifier, code }) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
