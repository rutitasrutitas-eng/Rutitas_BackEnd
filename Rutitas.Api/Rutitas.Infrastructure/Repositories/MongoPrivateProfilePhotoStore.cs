using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Moderation;

namespace Rutitas.Infrastructure.Repositories;

public sealed class MongoPrivateProfilePhotoStore(
    IMongoDatabase database, AzurePrivatePhotoBlobs blobs, TimeProvider clock) : IPrivateProfilePhotoStore
{
    private readonly IMongoCollection<User> _users = database.GetCollection<User>("users");
    private readonly IMongoCollection<BsonDocument> _cleanup = CleanupCollection(database);

    public async Task<ProfilePhotoMetadata> ReplaceAsync(string accountId, long sessionVersion,
        ValidatedImage image, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = budget.Token;
        var id = Guid.NewGuid();
        var key = id.ToString("N");
        var activeSession = ActiveSession(accountId, sessionVersion);
        if (!await _users.Find(activeSession).AnyAsync(ct))
            throw new UnauthorizedAccessException();

        // Register the object before PUT so an interrupted upload can be collected.
        var cleanupAfter = clock.GetUtcNow().AddMinutes(15).UtcDateTime;
        await _cleanup.InsertOneAsync(new BsonDocument { { "_id", key }, { "dueAt", cleanupAfter } },
            cancellationToken: ct);
        await blobs.PutAsync(id, image, ct);

        var photo = new StoredProfilePhoto(key, clock.GetUtcNow().UtcDateTime, image.ContentType, image.Content.Length);
        using var session = await database.Client.StartSessionAsync(cancellationToken: ct);
        await session.WithTransactionAsync(async (transaction, token) =>
        {
            var stage = await _cleanup.DeleteOneAsync(transaction,
                new BsonDocument { { "_id", key }, { "dueAt", new BsonDocument("$gt", clock.GetUtcNow().UtcDateTime) } },
                cancellationToken: token);
            if (stage.DeletedCount != 1)
                throw new InvalidOperationException("Profile photo staging expired.");

            var previous = await _users.FindOneAndUpdateAsync(transaction, activeSession,
                Builders<User>.Update.Set(x => x.ProfilePhoto, photo), cancellationToken: token);
            if (previous is null) throw new UnauthorizedAccessException();
            await EnqueueAsync(_cleanup, transaction, previous.ProfilePhoto, photo.UpdatedAtUtc, token);
            return true;
        }, new TransactionOptions(writeConcern: WriteConcern.WMajority), ct);

        return new(photo.PhotoId, photo.UpdatedAtUtc, photo.ContentType, photo.SizeBytes);
    }

    public async Task<PrivatePhotoContent?> ReadAsync(string accountId, long sessionVersion, CancellationToken ct)
    {
        var activeSession = ActiveSession(accountId, sessionVersion);
        var user = await _users.Find(activeSession).FirstOrDefaultAsync(ct);
        if (user is null) throw new UnauthorizedAccessException();
        if (user.ProfilePhoto is not { } photo) return null;

        var content = await blobs.GetAsync(Guid.ParseExact(photo.PhotoId, "N"), ct);
        if (content is null || content.ContentType != photo.ContentType || content.Bytes.Length != photo.SizeBytes)
            throw new InvalidOperationException("Active profile photo is unavailable.");

        if (!await _users.Find(activeSession & Builders<User>.Filter.Eq(x => x.ProfilePhoto!.PhotoId, photo.PhotoId))
            .AnyAsync(ct))
            throw new InvalidOperationException("Profile photo changed during download.");

        return content;
    }

    public async Task RemoveAsync(string accountId, long sessionVersion, CancellationToken ct)
    {
        using var session = await database.Client.StartSessionAsync(cancellationToken: ct);
        await session.WithTransactionAsync(async (transaction, token) =>
        {
            var previous = await _users.FindOneAndUpdateAsync(transaction, ActiveSession(accountId, sessionVersion),
                Builders<User>.Update.Unset(x => x.ProfilePhoto), cancellationToken: token);
            if (previous is null) throw new UnauthorizedAccessException();
            await EnqueueAsync(_cleanup, transaction, previous.ProfilePhoto, clock.GetUtcNow().UtcDateTime, token);
            return true;
        }, new TransactionOptions(writeConcern: WriteConcern.WMajority), ct);
    }

    public async Task<int> DrainCleanupAsync(CancellationToken ct)
    {
        var due = new BsonDocument("dueAt", new BsonDocument("$lte", clock.GetUtcNow().UtcDateTime));
        var jobs = await _cleanup.Find(due).Sort(new BsonDocument("dueAt", 1)).Limit(25).ToListAsync(ct);
        var removed = 0;
        foreach (var job in jobs)
        {
            var id = new BsonDocument("_id", job["_id"]);
            try
            {
                await blobs.DeleteAsync(Guid.ParseExact(job["_id"].AsString, "N"), ct);
                await _cleanup.DeleteOneAsync(id, ct);
                removed++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested
                && ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
            {
                await _cleanup.UpdateOneAsync(id, new BsonDocument("$set",
                    new BsonDocument("dueAt", clock.GetUtcNow().AddMinutes(5).UtcDateTime)), cancellationToken: ct);
            }
        }
        return removed;
    }

    internal static IMongoCollection<BsonDocument> CleanupCollection(IMongoDatabase database) =>
        database.GetCollection<BsonDocument>("profilePhotoCleanup").WithWriteConcern(WriteConcern.WMajority);

    internal static async Task EnqueueAsync(IMongoCollection<BsonDocument> queue, IClientSessionHandle session,
        StoredProfilePhoto? photo, DateTime dueAtUtc, CancellationToken ct)
    {
        if (photo is null) return;
        await queue.UpdateOneAsync(session, new BsonDocument("_id", photo.PhotoId),
            new BsonDocument("$setOnInsert", new BsonDocument("dueAt", dueAtUtc)),
            new UpdateOptions { IsUpsert = true }, ct);
    }

    private static FilterDefinition<User> ActiveSession(string accountId, long sessionVersion) =>
        Builders<User>.Filter.Where(x => x.Id == accountId && x.Status == "active" && x.SessionVersion == sessionVersion);
}
