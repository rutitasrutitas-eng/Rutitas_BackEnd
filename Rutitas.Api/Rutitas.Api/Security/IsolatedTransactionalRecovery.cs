using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Security;

// Testing-only candidate. No production DI, worker, trip restoration or purge.
public sealed class IsolatedTransactionalRecovery : IRecoveryTokenRepository
{
    private readonly IMongoDatabase db;
    private readonly IsolatedAuthorizationRevisionStore guard;
    private readonly IMongoCollection<User> users;
    private readonly TimeProvider clock;
    private static readonly TransactionOptions Tx = new(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);

    public IsolatedTransactionalRecovery(IMongoDatabase db, IWebHostEnvironment environment, TimeProvider clock)
    {
        if (!environment.IsEnvironment("Testing")) throw new InvalidOperationException("Testing host required.");
        this.db = db; this.clock = clock;
        guard = new IsolatedAuthorizationRevisionStore(db);
        users = db.GetCollection<User>("users").WithReadPreference(ReadPreference.Primary)
            .WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
    }
    private static bool ValidHash(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit);
    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
    private static FilterDefinition<User> ServerFuture(string field) => new BsonDocument("$expr",
        new BsonDocument("$and", new BsonArray {
            new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", "$" + field), "date" }),
            new BsonDocument("$gt", new BsonArray { "$" + field, "$$NOW" })
        }));
    private static FilterDefinition<User> Bound(AuthorizationRevisionSnapshot current, long revision) =>
        Builders<User>.Filter.Eq(x => x.Id, current.UserId) &
        Builders<User>.Filter.Eq(x => x.Status, "pending_deletion") &
        Builders<User>.Filter.Eq(x => x.SessionVersion, current.SessionVersion) &
        Builders<User>.Filter.Eq(x => x.AuthorizationRevision, revision);
    private async Task<T> Run<T>(Func<IClientSessionHandle,CancellationToken,Task<T>> action, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var session = await db.Client.StartSessionAsync(cancellationToken: deadline.Token);
            return await session.WithTransactionAsync(action, Tx, deadline.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new MongoException("Recovery transaction not confirmed."); }
        catch (InvalidOperationException) { throw new MongoException("Recovery authority or transition invalid."); }
        catch (OverflowException) { throw new MongoException("Recovery authority overflow."); }
    }
    // The old signature does not carry a credential-verified snapshot. Never issue using it.
    public Task<bool> IssueAsync(string userId, string tokenHash, DateTime issuedAtUtc, DateTime expiresAtUtc, CancellationToken cancellationToken = default)
        => throw new MongoException("Verified recovery authority required.");

    public Task<bool> IssueVerifiedAsync(User verified, string tokenHash, DateTime issuedAtUtc, DateTime expiresAtUtc, CancellationToken ct)
    {
        if (!ValidHash(tokenHash) || issuedAtUtc.Kind != DateTimeKind.Utc || expiresAtUtc.Kind != DateTimeKind.Utc ||
            expiresAtUtc - issuedAtUtc != TimeSpan.FromSeconds(300)) return Task.FromResult(false);
        return Run(async (s, token) =>
        {
            var now = Now();
            var observed = await guard.ReadUserAsync(s, verified.Id, token);
            var current = observed.Authorization; var user = observed.User;
            // Password was verified by the existing controller. Reject stale credential snapshots,
            // including ABA across recovery/delete cycles and concurrent token rotations.
            if (current.Status != "pending_deletion" || current.SessionVersion != verified.SessionVersion ||
                current.Revision.Value != verified.AuthorizationRevision || user.Email != verified.Email ||
                user.PasswordHash != verified.PasswordHash || user.DeleteAfterUtc is null ||
                user.DeleteAfterUtc.Value <= now || expiresAtUtc <= now) return false;
            var revision = await guard.AcquireAsync(s, current, token);
            var filter = Bound(current, revision.Value) & Builders<User>.Filter.Gt(x => x.DeleteAfterUtc, now) & ServerFuture("DeleteAfterUtc");
            var result = await users.UpdateOneAsync(s, filter, Builders<User>.Update
                .Set(x => x.RecoveryTokenHash, tokenHash).Set(x => x.RecoveryTokenExpiresAtUtc, expiresAtUtc),
                new UpdateOptions { IsUpsert = false, Collation = Collation.Simple }, token);
            if (!result.IsAcknowledged || result.ModifiedCount != 1) throw new InvalidOperationException("Recovery issuance not confirmed.");
            return true;
        }, ct);
    }

    public async Task<User?> GetStatusAsync(string tokenHash, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (!ValidHash(tokenHash) || nowUtc.Kind != DateTimeKind.Utc) return null;
        var matches = await users.Find(Builders<User>.Filter.Eq(x => x.RecoveryTokenHash, tokenHash) &
            Builders<User>.Filter.Gt(x => x.RecoveryTokenExpiresAtUtc, nowUtc) & ServerFuture("RecoveryTokenExpiresAtUtc") &
            Builders<User>.Filter.In(x => x.Status, new[] { "pending_deletion", "deleting" }))
            .Limit(2).ToListAsync(cancellationToken);
        if (matches.Count > 1) throw new MongoException("Ambiguous recovery authority.");
        return matches.SingleOrDefault();
    }

    public Task<User?> CancelAsync(string tokenHash, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (!ValidHash(tokenHash) || nowUtc.Kind != DateTimeKind.Utc) return Task.FromResult<User?>(null);
        return Run<User?>(async (s, token) =>
        {
            var now = Now();
            var matches = await users.Find(s, Builders<User>.Filter.Eq(x => x.RecoveryTokenHash, tokenHash))
                .Limit(2).ToListAsync(token);
            if (matches.Count > 1) throw new InvalidOperationException("Ambiguous recovery authority.");
            if (matches.Count == 0) return null;
            var observed = await guard.ReadUserAsync(s, matches[0].Id, token);
            var current = observed.Authorization; var user = observed.User;
            if (current.Status != "pending_deletion" || user.RecoveryTokenHash != tokenHash ||
                user.RecoveryTokenExpiresAtUtc is null || user.RecoveryTokenExpiresAtUtc.Value <= now ||
                user.DeleteAfterUtc is null || user.DeleteAfterUtc.Value <= now) return null;
            var nextVersion = checked(current.SessionVersion + 1);
            var revision = await guard.AcquireAsync(s, current, token);
            var filter = Bound(current, revision.Value) & Builders<User>.Filter.Eq(x => x.RecoveryTokenHash, tokenHash) &
                Builders<User>.Filter.Gt(x => x.RecoveryTokenExpiresAtUtc, now) & Builders<User>.Filter.Gt(x => x.DeleteAfterUtc, now) &
                ServerFuture("RecoveryTokenExpiresAtUtc") & ServerFuture("DeleteAfterUtc");
            var result = await users.FindOneAndUpdateAsync(s, filter, Builders<User>.Update.Set(x => x.Status, "active")
                .Set(x => x.UpdatedAt, now).Inc(x => x.SessionVersion, 1L)
                .Unset(x => x.RecoveryTokenHash).Unset(x => x.RecoveryTokenExpiresAtUtc)
                .Unset(x => x.DeletionRequestedAtUtc).Unset(x => x.DeleteAfterUtc),
                new FindOneAndUpdateOptions<User> { IsUpsert = false, ReturnDocument = ReturnDocument.After, Collation = Collation.Simple }, token);
            if (result is null || result.Status != "active" || result.SessionVersion != nextVersion ||
                result.AuthorizationRevision != revision.Value || result.RecoveryTokenHash is not null || result.DeleteAfterUtc is not null)
                throw new InvalidOperationException("Recovery transition not confirmed.");
            return result;
        }, cancellationToken);
    }
}
