using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MongoDB.Driver;
using Rutitas.Infrastructure.Repositories;
using static Rutitas.Infrastructure.Repositories.PushRegistrationCommitService;

namespace Rutitas.Api.Services;

// The isolated lab host must supply this service. It is deliberately absent
// from the application defaults; there is no public nonce retrieval route.
public interface IPushP1LabMailbox
{
    void Deliver(string destinationDigest, string challengeId, string nonce);
}

internal static class PushP1LabEndpoints
{
    private const string Feature = "Push:EnableP1RegistrationLab";

    internal static void Map(WebApplication app)
    {
        if (!app.Environment.IsEnvironment("Testing") || !app.Configuration.GetValue<bool>(Feature))
            return;

        // Reject shared or remote Mongo even when the experiment is enabled.
        var connection = app.Configuration["MongoDb:ConnectionString"];
        if (connection?.StartsWith("mongodb://", StringComparison.OrdinalIgnoreCase) != true)
            throw new InvalidOperationException("P1 lab Mongo configuration is required.");
        var url = new MongoUrl(connection);
        var databaseName = app.Configuration["MongoDb:DatabaseName"];
        // Academic variant: real FCM destinations on the isolated academic database.
        var academic = app.Services.GetRequiredService<AcademicPushHolder>().Options is not null;
        if (url.Servers.Any(server =>
                server.Host is not ("localhost" or "127.0.0.1" or "::1")) ||
            !(databaseName?.StartsWith("rutitas_push_p1_test_", StringComparison.Ordinal) == true ||
              (academic && databaseName == "rutitas_academico")))
            throw new InvalidOperationException("P1 lab requires isolated loopback MongoDB.");

        var mailbox = app.Services.GetService<IPushP1LabMailbox>();
        var dispatcher = academic ? app.Services.GetRequiredService<AcademicPushDispatcher>() : null;
        var destinations = academic ? app.Services.GetRequiredService<AcademicPushDestinations>() : null;
        if (mailbox is null && dispatcher is null)
            throw new InvalidOperationException("P1 lab requires a challenge mailbox.");
        var clock = app.Services.GetRequiredService<TimeProvider>();
        var store = new MongoPushRegistrationCommitStore(app.Services.GetRequiredService<IMongoDatabase>());
        var flow = new PushP1ChallengeFlow(clock);
        var commit = new PushRegistrationCommitService(store, clock);
        var endpoints = app.MapGroup("/api/v1/me/push-devices/{installationId}")
            .RequireAuthorization().ExcludeFromDescription();
        endpoints.AddEndpointFilter((context, next) => context.HttpContext.Request.IsHttps
            ? next(context)
            : ValueTask.FromResult<object?>(Error(context.HttpContext, 400, "INVALID_REQUEST")));

        endpoints.MapPost("/challenges", async (HttpContext http, string installationId) =>
        {
            if (ReadScope(http, installationId) is not { } scope || !ReadKey(http, out var key))
                return Error(http, 400, "INVALID_REQUEST");
            var bytes = await ReadBody(http);
            if (bytes is null)
                return Error(http, 413, "BODY_TOO_LARGE");
            using var document = Parse(bytes);
            var body = document?.RootElement ?? default;
            if (!Fields(body, "purpose", "publicKey", "fcmToken", "bodySha256", "precondition") ||
                !ReadString(body, "purpose", out var purpose) ||
                !ReadString(body, "publicKey", out var encodedKey) || !Decode(encodedKey, 256, out var spki) ||
                !ReadString(body, "fcmToken", out var token) ||
                !(academic ? RealToken(token) : token.StartsWith("SYNTHETIC-", StringComparison.Ordinal)) ||
                Encoding.UTF8.GetByteCount(token) > 4096 ||
                !ReadString(body, "bodySha256", out var bodyHash) || !LowerDigest(bodyHash) ||
                !ReadString(body, "precondition", out var precondition))
                return Error(http, 400, "INVALID_REQUEST");

            var current = await store.ReadAsync(scope.Installation, http.RequestAborted);
            var binding = current?.Binding;
            var keyDigest = Digest(spki);
            if (purpose != (binding is null ? "create" : "update") ||
                (binding is not null && (binding.AccountRef != scope.Account ||
                    binding.SessionRef != scope.Session || binding.KeyDigest != keyDigest)))
                return Error(http, 409, "DEVICE_CONFLICT");
            if (precondition != (binding?.ETag ?? "*"))
                return Error(http, 412, "STALE_REVISION");

            var destination = Digest(Encoding.UTF8.GetBytes(token));
            var context = new PushP1ChallengeFlow.Context(scope, key, binding?.BindingId,
                binding is null ? 0 : current!.Revision, destination, keyDigest, bodyHash, precondition);
            (string Id, string Nonce)? fresh = null;
            var start = flow.Start(context, spki, (challenge, nonce) =>
            {
                if (dispatcher is null) mailbox!.Deliver(destination, challenge, nonce);
                else fresh = (challenge, nonce); // sent below, outside the flow lock
            });
            // Academic P1 mailbox: the nonce travels only to the presented FCM token.
            if (fresh is { } delivery && dispatcher is not null &&
                !await dispatcher.SendChallengeAsync(token, installationId, delivery.Id, delivery.Nonce,
                    http.RequestAborted))
                return Error(http, 503, "SERVICE_UNAVAILABLE");
            return start.Challenge is { } issued
                ? Results.Json(new
                {
                    challengeId = issued.ChallengeId,
                    expiresAtUtc = issued.Expires.UtcDateTime,
                    context = new
                    {
                        environment = "Testing", accountRef = scope.Account, sessionRef = scope.Session,
                        installationId, bindingRef = context.BindingId ?? "NONE",
                        generation = context.Generation.ToString(CultureInfo.InvariantCulture),
                        destinationDigest = destination, keyDigest, purpose, idempotencyKey = key,
                        precondition, bodySha256 = bodyHash
                    }
                }, statusCode: 202)
                : Error(http, start.Status, P1Error(start.Status, "DEVICE_CONFLICT"));
        });

        endpoints.MapPost("/challenges/{challengeId}/confirm", async (HttpContext http, string installationId, string challengeId) =>
        {
            if (ReadScope(http, installationId) is not { } scope || !ReadKey(http, out var key))
                return Error(http, 400, "INVALID_REQUEST");
            var bytes = await ReadBody(http);
            if (bytes is null)
                return Error(http, 413, "BODY_TOO_LARGE");
            using var document = Parse(bytes);
            var body = document?.RootElement ?? default;
            if (!Fields(body, "signature") || !ReadString(body, "signature", out var encoded) ||
                !Decode(encoded, 96, out var signature))
                return Error(http, 400, "INVALID_REQUEST");
            var result = flow.Confirm(scope, key, challengeId, signature);
            return result.Ticket is { } ticket
                ? Results.Json(new { proofTicket = ticket.Value, expiresAtUtc = ticket.Expires.UtcDateTime })
                : Error(http, result.Status, P1Error(result.Status, "PROOF_REJECTED"));
        });

        endpoints.MapPut("", async (HttpContext http, string installationId) =>
        {
            if (ReadScope(http, installationId) is not { } scope || !ReadKey(http, out var key) ||
                !Header(http, "X-Push-Proof", out var ticket))
                return Error(http, 400, "INVALID_REQUEST");
            var create = http.Request.Headers.ContainsKey("If-None-Match");
            var update = http.Request.Headers.ContainsKey("If-Match");
            if (!create && !update)
                return Error(http, 428, "PRECONDITION_REQUIRED");
            if (create == update || !Header(http, create ? "If-None-Match" : "If-Match", out var precondition) ||
                (create ? precondition != "*" : !StrongTag(precondition)))
                return Error(http, 400, "INVALID_REQUEST");
            var body = await ReadBody(http);
            if (body is null)
                return Error(http, 413, "BODY_TOO_LARGE");
            var reply = await commit.PutAsync(scope, key, ticket, precondition, body,
                flow.GetProof(scope, key, ticket), http.RequestAborted);
            if (destinations is not null && reply is { Status: 200 or 201, ETag: { } etag, Body: { } json })
                await RememberDestinationAsync(destinations, http, installationId, scope, etag, json, body);
            return ToHttp(http, reply);
        });

        endpoints.MapDelete("", async (HttpContext http, string installationId) =>
        {
            if (ReadScope(http, installationId) is not { } scope)
                return Error(http, 400, "INVALID_REQUEST");
            if (!http.Request.Headers.ContainsKey("If-Match"))
                return Error(http, 428, "PRECONDITION_REQUIRED");
            if (!Header(http, "If-Match", out var etag) || !StrongTag(etag))
                return Error(http, 400, "INVALID_REQUEST");
            var reply = await commit.DeleteAsync(scope, etag, http.RequestAborted);
            // Purge the recoverable destination once M-08 no longer holds a binding for it.
            if (destinations is not null && reply.Status == 204 &&
                await store.ReadAsync(scope.Installation, http.RequestAborted) is { Binding: null })
                await destinations.DeleteAsync(installationId, http.RequestAborted);
            return ToHttp(http, reply);
        });
    }

    // Real FCM registration tokens: opaque printable ASCII without spaces (contract: 1-4096 bytes).
    private static bool RealToken(string token) =>
        token.Length is > 0 and <= 4096 && token.All(c => c is > ' ' and <= '~') &&
        !token.StartsWith("SYNTHETIC-", StringComparison.Ordinal);

    private static async Task RememberDestinationAsync(AcademicPushDestinations destinations, HttpContext http,
        string installationId, Scope scope, string etag, string replyJson, byte[] body)
    {
        using var reply = JsonDocument.Parse(replyJson);
        using var request = JsonDocument.Parse(body);
        var jti = http.User.FindFirst("jti")?.Value;
        if (string.IsNullOrEmpty(jti)) return;
        await destinations.SaveAsync(installationId,
            reply.RootElement.GetProperty("bindingId").GetString()!, etag, scope.Account,
            request.RootElement.GetProperty("fcmToken").GetString()!, jti,
            // Not tied to the client connection: a lost response must not lose the destination.
            new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
    }

    private static Scope? ReadScope(HttpContext http, string installation)
    {
        var account = http.User.FindFirst("sub")?.Value;
        var session = http.User.FindFirst("jti")?.Value;
        return string.IsNullOrEmpty(account) || string.IsNullOrEmpty(session) || !Uuid(installation, out var id)
            ? null : new(Digest(Encoding.UTF8.GetBytes(account)), Digest(Encoding.UTF8.GetBytes(session)), id);
    }

    private static bool ReadKey(HttpContext http, out Guid key)
    {
        key = default;
        return Header(http, "Idempotency-Key", out var text) && Uuid(text, out key);
    }

    private static bool Uuid(string text, out Guid id) =>
        Guid.TryParseExact(text, "D", out id) && text == id.ToString("D") && text[14] == '4' &&
        text[19] is '8' or '9' or 'a' or 'b';

    private static bool Header(HttpContext http, string name, out string value)
    {
        var items = http.Request.Headers[name];
        value = items.Count == 1 ? items[0] ?? "" : "";
        return value.Length is > 0 and <= 128;
    }

    private static bool StrongTag(string value) => value.Length >= 3 && value[0] == '"' && value[^1] == '"' &&
        value[1..^1].All(c => c is >= '!' and <= '~' and not '"');

    private static async Task<byte[]?> ReadBody(HttpContext http)
    {
        var buffer = new byte[8193];
        var count = await http.Request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, http.RequestAborted);
        return count == buffer.Length ? null : buffer[..count];
    }

    private static JsonDocument? Parse(byte[] body)
    {
        try { return JsonDocument.Parse(body); }
        catch (JsonException) { return null; }
    }

    private static bool Fields(JsonElement element, params string[] names) =>
        element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Select(p => p.Name)
            .Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static bool ReadString(JsonElement body, string name, out string value)
    {
        var property = body.GetProperty(name);
        value = property.ValueKind == JsonValueKind.String ? property.GetString() ?? "" : "";
        return value.Length > 0;
    }

    private static bool Decode(string text, int limit, out byte[] bytes)
    {
        bytes = [];
        if (text.Length > (limit * 4 + 2) / 3 || text.Any(c =>
                !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            return false;
        try
        {
            var padded = text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '=');
            bytes = Convert.FromBase64String(padded);
            return bytes.Length is > 0 && bytes.Length <= limit &&
                   Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') == text;
        }
        catch (FormatException) { return false; }
    }

    private static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static bool LowerDigest(string text) => text.Length == 64 && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static string P1Error(int status, string conflict) => status switch
    {
        400 => "INVALID_REQUEST", 410 => "PROOF_EXPIRED", 429 => "RATE_LIMITED", _ => conflict
    };

    private static IResult ToHttp(HttpContext http, Reply reply)
    {
        if (reply.Status == 204)
            return Results.NoContent();
        if (reply.ETag is not { } etag)
            return Error(http, reply.Status, reply.Code ?? "SERVICE_UNAVAILABLE");
        http.Response.Headers.ETag = etag;
        http.Response.Headers.CacheControl = "no-store";
        return Results.Text(reply.Body, "application/json", Encoding.UTF8, reply.Status);
    }

    private static IResult Error(HttpContext http, int status, string code) =>
        Results.Json(new { error = new { code, message = code, requestId = http.TraceIdentifier } }, statusCode: status);
}
