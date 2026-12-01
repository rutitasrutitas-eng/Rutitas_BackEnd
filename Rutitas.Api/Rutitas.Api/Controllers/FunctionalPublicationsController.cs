using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringIdempotency;
using Rutitas.Application.RecurringPublications;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Controllers;

// Deliberately absent from product MVC discovery and DI.
[NonController]
[Authorize]
[Route("api/v1/published-routes")]
public sealed class FunctionalPublicationsController(IMongoDatabase database, IsolatedC08IntentLedger ledger,
    IPublicationAuthority authority, IIsolatedIssuePolicy policy, TimeProvider clock, IWebHostEnvironment environment) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private sealed record Outcome(int Status, string? Payload, string? Code);
    private sealed class AuthorityChangedException : Exception { }
    private IsolatedFunctionalPublicationStore Store(IClientSessionHandle? session = null) => new(database, session);
    private PublicationService Service(IClientSessionHandle? session = null) => new(Store(session), authority);
    private string? Actor()
    {
        var ids = User.FindAll("sub").Select(x => x.Value).ToArray();
        return User.Identity?.IsAuthenticated == true && ids.Length == 1 && policy.IsActive(ids[0]) ? ids[0] : null;
    }
    private IActionResult Error(int status, string code)
    {
        var result = new ObjectResult(new { type = "about:blank", title = "Publication request unavailable",
            status, traceId = HttpContext.TraceIdentifier, code }) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
    private IActionResult? CheckAccess(CommandBinding binding) => !policy.IsActive(binding.Account)
        ? Error(401, "UNAUTHENTICATED") : policy.AccessStatus(binding) switch
        { 200 => null, 403 => Error(403, "FORBIDDEN"), 404 => Error(404, "NOT_FOUND"), _ => Error(503, "TEMPORARILY_UNAVAILABLE") };
    [HttpGet]
    public Task<IActionResult> List(string scope = "visible", int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        Read(async actor => await Service().ListAsync(actor, scope, page, pageSize, ct));
    [HttpGet("{publishedRouteId}")]
    public Task<IActionResult> Detail(string publishedRouteId, CancellationToken ct) =>
        Read(async actor => await Service().GetAsync(actor, publishedRouteId, ct));
    private async Task<IActionResult> Read(Func<string, Task<object>> action)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!environment.IsEnvironment("Testing")) return Error(503, "TEMPORARILY_UNAVAILABLE");
        var actor = Actor(); if (actor is null) return Error(401, "UNAUTHENTICATED");
        if (!ModelState.IsValid || Request.Query.Any(x => x.Value.Count != 1)) return Error(400, "INVALID_REQUEST");
        try
        {
            var value = await action(actor);
            return policy.IsActive(actor) ? Ok(value) : Error(401, "UNAUTHENTICATED");
        }
        catch (PublicationRuleException ex) { return Error(ex.Status, ex.Code); }
        catch (Exception ex) when (ex is MongoException or TimeoutException or InvalidOperationException or JsonException)
        { return Error(503, "TEMPORARILY_UNAVAILABLE"); }
    }
    [HttpPost]
    public Task<IActionResult> Create(CancellationToken ct) => Mutate("CREATE_PUBLICATION", null, ct);
    [HttpPatch("{publishedRouteId}")]
    public Task<IActionResult> Update(string publishedRouteId, CancellationToken ct) => Mutate("UPDATE_PUBLICATION", publishedRouteId, ct);
    private IActionResult Respond(Outcome outcome, bool replay)
    {
        Response.Headers["Idempotency-Replayed"] = replay ? "true" : "false";
        if (outcome.Code is not null) return Error(outcome.Status, outcome.Code);
        return new ContentResult { StatusCode = outcome.Status, ContentType = "application/json", Content = outcome.Payload };
    }
    private async Task<IActionResult> Mutate(string operation, string? resource, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!environment.IsEnvironment("Testing")) return Error(503, "TEMPORARILY_UNAVAILABLE");
        var actor = Actor(); if (actor is null) return Error(401, "UNAUTHENTICATED");
        if (!policy.TryConsume(actor, clock.GetUtcNow())) return Error(429, "RATE_LIMITED");
        if (Request.Query.Count != 0 || !string.Equals(Request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
            return Error(400, "INVALID_REQUEST");
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var keys) || keys.Count != 1 || keys[0] is not { Length: >= 32 and <= 2048 } credential)
            return Error(400, "INVALID_IDEMPOTENCY_KEY");
        if (Request.ContentLength > 65536) return Error(400, "LIMIT_EXCEEDED");
        byte[] body; CreatePublication? create = null; UpdatePublication? update = null; CommandBinding binding;
        try
        {
            using var bytes = new MemoryStream(); var buffer = new byte[4096];
            while (true)
            {
                int read = await Request.Body.ReadAsync(buffer.AsMemory(), ct); if (read == 0) break;
                if (bytes.Length + read > 65536) return Error(400, "LIMIT_EXCEEDED");
                bytes.Write(buffer, 0, read);
            }
            body = bytes.ToArray();
            var json = StrictUtf8.GetString(body);
            if (operation == "CREATE_PUBLICATION") create = PublicationJsonInput.ParseCreate(json);
            else update = PublicationJsonInput.ParseUpdate(json);
            binding = new(actor, "testing", operation, resource, CandidateCommandFingerprint.Compute(operation, resource, body));
            if (!CandidateKeyRules.ValidBinding(binding)) return Error(400, "INVALID_REQUEST");
        }
        catch (PublicationRuleException ex) { return Error(ex.Status, ex.Code); }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException) { return Error(400, "INVALID_REQUEST"); }
        try
        {
            // Construct guarded store before using any collection. Scope is local and disposable.
            var store = Store();
            var denied = CheckAccess(binding); if (denied is not null) return denied;
            var initial = CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey, new(EvidenceState.Missing));
            if (initial == KeyDecision.Invalid) return Error(400, "INVALID_IDEMPOTENCY_KEY");
            if (initial == KeyDecision.BindingMismatch) return Error(409, "IDEMPOTENCY_KEY_REUSED");
            var admission = await ledger.AdmitOrRecoverSyntheticAsync(credential, actor, "testing", true, operation, resource,
                body, policy.ResolveKey, clock.GetUtcNow(), ct);
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(credential))).ToLowerInvariant();
            if (admission.State == VerifiedSyntheticState.ReplayReference)
            {
                var row = await store.Results.Find(new BsonDocument { { "_id", admission.ResultReference! }, { "digest", digest },
                    { "actor", actor }, { "operation", operation }, { "resource", resource is null ? BsonNull.Value : new BsonString(resource) } }).FirstOrDefaultAsync(ct);
                denied = CheckAccess(binding); if (denied is not null) return denied;
                if (row is null || CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey,
                    new(EvidenceState.Missing)) == KeyDecision.Invalid) return Error(503, "RESULT_UNKNOWN");
                return Respond(new(row["status"].AsInt32, row["payload"].IsBsonNull ? null : row["payload"].AsString,
                    row["code"].IsBsonNull ? null : row["code"].AsString), true);
            }
            if (admission.State == VerifiedSyntheticState.ResultUnavailable) return Error(409, "IDEMPOTENCY_RESULT_UNAVAILABLE");
            if (admission.State == VerifiedSyntheticState.InProgress) return Error(409, "OPERATION_IN_PROGRESS");
            if (admission.State != VerifiedSyntheticState.Claimed || admission.Metadata is null || admission.Claim is null)
                return Error(409, "RESULT_UNKNOWN");
            var resultId = Guid.NewGuid();
            using var session = await database.Client.StartSessionAsync(cancellationToken: ct);
            var outcome = await session.WithTransactionAsync(async (s, token) =>
            {
                if (CheckAccess(binding) is not null || CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey,
                    new(EvidenceState.Missing)) != KeyDecision.AdmitCandidate) throw new AuthorityChangedException();
                Outcome value;
                try
                {
                    var service = Service(s);
                    var view = create is not null ? await service.CreateIsolatedAsync(actor, create, token)
                        : await service.UpdateIsolatedAsync(actor, resource!, update!, token);
                    value = new(create is not null ? 201 : 200, JsonSerializer.Serialize(view, JsonOptions), null);
                }
                catch (PublicationRuleException ex) when (ex.Status is 400 or 409)
                { value = new(ex.Status, null, ex.Code); }
                // Business result and ledger terminal evidence are committed together.
                if (!policy.IsActive(actor) || !await authority.IsActiveAsync(actor, token) ||
                    CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey,
                        new(EvidenceState.Missing)) != KeyDecision.AdmitCandidate) throw new AuthorityChangedException();
                await store.Results.InsertOneAsync(s, new BsonDocument { { "_id", resultId.ToString("D") }, { "digest", digest },
                    { "actor", actor }, { "operation", operation }, { "resource", resource is null ? BsonNull.Value : new BsonString(resource) },
                    { "status", value.Status }, { "payload", value.Payload is null ? BsonNull.Value : new BsonString(value.Payload) },
                    { "code", value.Code is null ? BsonNull.Value : new BsonString(value.Code) } }, cancellationToken: token);
                if (!await ledger.CompleteSyntheticInTransactionAsync(s, admission.Metadata!, admission.Claim.Value,
                    resultId, clock.GetUtcNow(), token)) throw new InvalidOperationException("Terminal evidence CAS failed.");
                return value;
            }, new TransactionOptions(readConcern: ReadConcern.Snapshot, readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority), ct);
            denied = CheckAccess(binding); if (denied is not null) return denied;
            if (CandidateKeyRules.Evaluate(credential, binding, clock.GetUtcNow(), policy.ResolveKey, new(EvidenceState.Missing)) == KeyDecision.Invalid)
                return Error(503, "RESULT_UNKNOWN");
            return Respond(outcome, false);
        }
        catch (PublicationRuleException ex) { return Error(ex.Status, ex.Code); }
        catch (Exception ex) when (ex is MongoException or TimeoutException or AuthorityChangedException or InvalidOperationException or JsonException)
        { return Error(503, "RESULT_UNKNOWN"); }
    }
}
