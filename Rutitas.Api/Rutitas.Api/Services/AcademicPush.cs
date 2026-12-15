using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;

namespace Rutitas.Api.Services;

// Academic variant only (ASPNETCORE_ENVIRONMENT=Testing + Push:Academic:Enabled): real FCM
// delivery on top of the M-08 registration, which stays the single source of truth for
// ownership, revocation and ETag. Nothing here is registered in Release or Production.
//
// Flow: a confirmed business write records outbox rows in the SAME Mongo transaction
// (no event on rollback, none on idempotent replay). After commit a dispatcher claims each row
// atomically, resolves the recipient's live M-08 bindings, re-checks the session, and makes one
// FCM HTTP v1 request per installation (no automatic retries). FCM errors never touch business
// state, capacity or the HTTP response of the original operation.
public sealed class AcademicPushOptions
{
    public const string Section = "Push:Academic";
    internal const string InstallationsCollection = "push_p1_testing_installations";
    internal const string DestinationsCollection = "push_academic_destinations";
    internal const string OutboxCollection = "push_academic_outbox";

    public required string ProjectId { get; init; }
    public required byte[] DestinationKey { get; init; }

    internal static AcademicPushOptions? TryCreate(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>(Section + ":Enabled")) return null;
        if (!environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("Academic push is restricted to Testing.");

        var project = configuration[Section + ":ProjectId"];
        if (project != "rutitas-f0e06")
            throw new InvalidOperationException("Academic push requires the authorized Firebase project.");

        byte[] key;
        try { key = Convert.FromBase64String(configuration[Section + ":DestinationKey"] ?? ""); }
        catch (FormatException) { key = []; }
        if (key.Length != 32)
            throw new InvalidOperationException("Academic push requires a 32-byte destination key.");

        return new AcademicPushOptions { ProjectId = project, DestinationKey = key };
    }
}

// One pending notification for one account, recorded inside the business transaction.
public sealed record AcademicPushEvent(string Type, string ResourceId, string RecipientAccountId);

internal static class AcademicPushTypes
{
    // Contract v1 catalog (PUSH-001.1 section 4) plus the passenger cancellation used by Rutitas.
    internal const string SeatRequested = "SEAT_REQUESTED";
    internal const string ReservationCancelled = "RESERVATION_CANCELLED";
    internal const string TripCancelled = "TRIP_CANCELLED";
    internal const string Challenge = "PUSH_CHALLENGE";

    internal static TimeSpan Ttl(string type) =>
        type == SeatRequested ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(60);
}

internal static class AcademicPushHash
{
    internal static string Sha256Hex(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

// Encrypted, recoverable destination for one live M-08 binding (contract section 3: token
// encrypted at rest, digest kept for matching). Also keeps the session id (jti), encrypted,
// so a revoked session is never notified even if its binding was not deleted (offline logout).
public sealed class AcademicPushDestinations(IMongoDatabase database, AcademicPushOptions options)
{
    private readonly IMongoCollection<BsonDocument> _rows =
        database.GetCollection<BsonDocument>(AcademicPushOptions.DestinationsCollection)
            .WithWriteConcern(WriteConcern.WMajority).WithReadConcern(ReadConcern.Majority);

    internal async Task SaveAsync(string installationId, string bindingId, string etag, string accountRef,
        string fcmToken, string jti, CancellationToken ct)
    {
        var document = new BsonDocument
        {
            { "_id", installationId },
            { "BindingId", bindingId },
            { "ETag", etag },
            { "AccountRef", accountRef },
            { "DestinationDigest", AcademicPushHash.Sha256Hex(fcmToken) },
            { "Token", Seal(fcmToken, installationId + "|token") },
            { "Session", Seal(jti, installationId + "|session") },
            { "UpdatedAtUtc", DateTime.UtcNow }
        };
        await _rows.ReplaceOneAsync(new BsonDocument("_id", installationId), document,
            new ReplaceOptions { IsUpsert = true }, ct);
    }

    internal Task DeleteAsync(string installationId, CancellationToken ct) =>
        _rows.DeleteOneAsync(new BsonDocument("_id", installationId), ct);

    internal async Task<BsonDocument?> FindAsync(string installationId, CancellationToken ct) =>
        await _rows.Find(new BsonDocument("_id", installationId)).FirstOrDefaultAsync(ct);

    internal string Open(BsonDocument row, string field) =>
        Unseal(row[field].AsBsonBinaryData.Bytes, row["_id"].AsString + "|" + (field == "Token" ? "token" : "session"));

    private BsonBinaryData Seal(string plain, string context)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var input = Encoding.UTF8.GetBytes(plain);
        var output = new byte[12 + 16 + input.Length];
        using var aes = new AesGcm(options.DestinationKey, 16);
        aes.Encrypt(nonce, input, output.AsSpan(28), output.AsSpan(12, 16), Encoding.UTF8.GetBytes(context));
        nonce.CopyTo(output, 0);
        return new BsonBinaryData(output);
    }

    private string Unseal(byte[] sealedValue, string context)
    {
        var plain = new byte[sealedValue.Length - 28];
        using var aes = new AesGcm(options.DestinationKey, 16);
        aes.Decrypt(sealedValue.AsSpan(0, 12), sealedValue.AsSpan(28), sealedValue.AsSpan(12, 16), plain,
            Encoding.UTF8.GetBytes(context));
        return Encoding.UTF8.GetString(plain);
    }
}

public sealed class AcademicPushOutbox(IMongoDatabase database)
{
    private readonly IMongoCollection<BsonDocument> _rows =
        database.GetCollection<BsonDocument>(AcademicPushOptions.OutboxCollection);

    // Must be called with the business transaction's session.
    internal async Task RecordInTransactionAsync(IClientSessionHandle session,
        IReadOnlyCollection<AcademicPushEvent> events, DateTimeOffset now, CancellationToken ct)
    {
        if (events.Count == 0) return;
        var documents = events.Select(item =>
        {
            var eventId = "evt-" + Guid.NewGuid().ToString("N");
            return new BsonDocument
            {
                { "_id", eventId },
                { "Type", item.Type },
                { "ResourceId", item.ResourceId },
                { "Recipient", item.RecipientAccountId },
                { "Status", "PENDING" },
                { "OccurredAtUtc", now.UtcDateTime },
                { "ExpiresAtUtc", now.Add(AcademicPushTypes.Ttl(item.Type)).UtcDateTime },
                { "LeaseUntilUtc", DateTime.MinValue },
                { "Accepted", 0 }, { "Suppressed", 0 }, { "Failed", 0 }
            };
        });
        await _rows.InsertManyAsync(session, documents, cancellationToken: ct);
    }
}

public enum FcmSendOutcome { Accepted, Unregistered, Failed }

// FCM HTTP v1 with a short-lived OAuth token from the developer's gcloud ADC session
// (impersonating Security's dedicated service account). One request, no retry.
public sealed class FcmHttpV1Client(HttpClient http, AcademicPushOptions options,
    Func<CancellationToken, Task<string>> accessToken)
{
    public async Task<FcmSendOutcome> SendAsync(string token, IReadOnlyDictionary<string, string> data,
        TimeSpan ttl, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://fcm.googleapis.com/v1/projects/{options.ProjectId}/messages:send")
        {
            Content = JsonContent.Create(new
            {
                message = new
                {
                    token,
                    data,
                    android = new { priority = "high", ttl = $"{(int)ttl.TotalSeconds}s" }
                }
            })
        };
        request.Headers.Authorization = new("Bearer", await accessToken(ct));
        using var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return FcmSendOutcome.Accepted;
        if (response.StatusCode is HttpStatusCode.NotFound) return FcmSendOutcome.Unregistered;
        if (response.StatusCode is HttpStatusCode.BadRequest)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (body.Contains("UNREGISTERED", StringComparison.Ordinal)) return FcmSendOutcome.Unregistered;
        }
        return FcmSendOutcome.Failed;
    }
}

public sealed class AcademicPushDispatcher(
    IMongoDatabase database,
    AcademicPushDestinations destinations,
    FcmHttpV1Client fcm,
    ITokenRevocationRepository revocations,
    IUserRepository users,
    TimeProvider clock,
    ILogger<AcademicPushDispatcher> logger)
{
    private readonly IMongoCollection<BsonDocument> _outbox =
        database.GetCollection<BsonDocument>(AcademicPushOptions.OutboxCollection)
            .WithWriteConcern(WriteConcern.WMajority);
    private readonly IMongoCollection<BsonDocument> _installations =
        database.GetCollection<BsonDocument>(AcademicPushOptions.InstallationsCollection)
            .WithReadConcern(ReadConcern.Majority);
    private readonly SemaphoreSlim _single = new(1, 1);

    // Called after commit (fire-and-forget) and by the periodic worker for leftovers.
    public void Kick() => _ = Task.Run(async () =>
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await DispatchPendingAsync(budget.Token); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning("Academic push dispatch failed: {Failure}", ex.GetType().Name);
        }
    });

    public async Task DispatchPendingAsync(CancellationToken ct)
    {
        if (!await _single.WaitAsync(0, ct)) return; // one dispatcher per process
        try
        {
            for (var i = 0; i < 50; i++)
            {
                var now = clock.GetUtcNow().UtcDateTime;
                // Atomic claim with a lease: only one process sends a given event.
                var row = await _outbox.FindOneAndUpdateAsync(
                    new BsonDocument { { "Status", "PENDING" }, { "LeaseUntilUtc", new BsonDocument("$lt", now) } },
                    new BsonDocument("$set", new BsonDocument
                        { { "Status", "SENDING" }, { "LeaseUntilUtc", now.AddMinutes(2) } }),
                    new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After }, ct);
                if (row is null) return;
                await DeliverAsync(row, ct);
            }
        }
        finally
        {
            _single.Release();
        }
    }

    private async Task DeliverAsync(BsonDocument row, CancellationToken ct)
    {
        int accepted = 0, suppressed = 0, failed = 0;
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = row["ExpiresAtUtc"].ToUniversalTime();
        var recipient = row["Recipient"].AsString;
        var user = await users.GetByIdAsync(recipient, ct);

        if (expires > now && user is { Status: "active" })
        {
            // M-08 is authoritative: only live bindings of this exact account are candidates.
            var bindings = await _installations.Find(new BsonDocument
            {
                { "Binding.AccountRef", AcademicPushHash.Sha256Hex(recipient) }
            }).ToListAsync(ct);

            foreach (var installation in bindings)
            {
                if (!installation["Binding"].IsBsonDocument) continue; // revoked (Binding = null)
                var binding = installation["Binding"].AsBsonDocument;
                var destination = await destinations.FindAsync(installation["_id"].AsString, ct);
                if (destination is null
                    || !destination["BindingId"].Equals(binding["BindingId"])
                    || !destination["ETag"].Equals(binding["ETag"])
                    || !destination["DestinationDigest"].Equals(binding["DestinationDigest"]))
                {
                    suppressed++;
                    continue;
                }

                var jti = destinations.Open(destination, "Session");
                if (AcademicPushHash.Sha256Hex(jti) != binding["SessionRef"].AsString
                    || await revocations.IsRevokedAsync(jti, ct))
                {
                    suppressed++; // revoked or different session (A -> B on the same phone)
                    continue;
                }

                var data = new Dictionary<string, string>
                {
                    ["schemaVersion"] = "1",
                    ["eventId"] = row["_id"].AsString,
                    ["type"] = row["Type"].AsString,
                    ["resourceId"] = row["ResourceId"].AsString,
                    ["bindingId"] = binding["BindingId"].AsString,
                    ["occurredAtUtc"] = row["OccurredAtUtc"].ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                    ["expiresAtUtc"] = expires.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
                };
                var outcome = await SafeSendAsync(destinations.Open(destination, "Token"), data,
                    expires - now, ct);
                if (outcome == FcmSendOutcome.Accepted) accepted++; else failed++;
            }
        }
        else
        {
            suppressed++;
        }

        var status = accepted > 0 ? "ACCEPTED" : failed > 0 ? "FAILED" : "SUPPRESSED";
        await _outbox.UpdateOneAsync(new BsonDocument { { "_id", row["_id"] }, { "Status", "SENDING" } },
            new BsonDocument("$set", new BsonDocument
            {
                { "Status", status }, { "Accepted", accepted }, { "Suppressed", suppressed },
                { "Failed", failed }, { "FinishedAtUtc", clock.GetUtcNow().UtcDateTime }
            }), cancellationToken: ct);
        // Evidence without personal data: event id, type and counts only.
        logger.LogInformation("Academic push {EventId} {Type}: {Status} accepted={Accepted} suppressed={Suppressed} failed={Failed}",
            row["_id"].AsString, row["Type"].AsString, status, accepted, suppressed, failed);
    }

    private async Task<FcmSendOutcome> SafeSendAsync(string token, Dictionary<string, string> data,
        TimeSpan ttl, CancellationToken ct)
    {
        try
        {
            return await fcm.SendAsync(token, data, ttl, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
            or TaskCanceledException)
        {
            return FcmSendOutcome.Failed;
        }
    }

    // P1 proof of possession: the challenge nonce reaches only the device that holds the token.
    public async Task<bool> SendChallengeAsync(string fcmToken, string installationId, string challengeId,
        string nonce, CancellationToken ct)
    {
        var outcome = await SafeSendAsync(fcmToken, new Dictionary<string, string>
        {
            ["schemaVersion"] = "1",
            ["type"] = AcademicPushTypes.Challenge,
            ["installationId"] = installationId,
            ["challengeId"] = challengeId,
            ["nonce"] = nonce
        }, TimeSpan.FromMinutes(5), ct);
        return outcome == FcmSendOutcome.Accepted;
    }
}

internal sealed class AcademicPushWorker(AcademicPushDispatcher dispatcher, ILogger<AcademicPushWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try { await dispatcher.DispatchPendingAsync(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Academic push worker batch failed: {Failure}", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

internal static class AcademicPushRegistration
{
    internal static void Add(IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient("Push.Fcm", client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        // Resolved lazily so Release/Production never needs these settings.
        services.AddSingleton(sp => new AcademicPushHolder(AcademicPushOptions.TryCreate(
            sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>())));
        if (!configuration.GetValue<bool>(AcademicPushOptions.Section + ":Enabled")) return;

        services.AddSingleton(sp => sp.GetRequiredService<AcademicPushHolder>().Options
            ?? throw new InvalidOperationException("Academic push is not configured."));
        services.AddSingleton<AcademicPushDestinations>();
        services.AddSingleton<AcademicPushOutbox>();
        services.AddSingleton(sp =>
        {
            var gcloud = LocalCliTokenSource.GcloudAdc(sp.GetRequiredService<TimeProvider>());
            return new FcmHttpV1Client(sp.GetRequiredService<IHttpClientFactory>().CreateClient("Push.Fcm"),
                sp.GetRequiredService<AcademicPushOptions>(), gcloud.GetTokenAsync);
        });
        services.AddSingleton<AcademicPushDispatcher>();
        services.AddHostedService<AcademicPushWorker>();
    }
}

internal sealed record AcademicPushHolder(AcademicPushOptions? Options);
