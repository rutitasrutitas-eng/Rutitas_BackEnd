using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Security;

public interface IIsolatedDeletionProbe
{
    void OnAttempt();
    Task BeforeCasAsync(CancellationToken ct);
}

// Experimental account transition ONLY. No trip/booking reconciliation or purge.
// Registered exclusively in the synthetic HTTP test host.
public sealed class IsolatedTransactionalDeletion
{
    private readonly IMongoDatabase database;
    private readonly IsolatedAuthorizationRevisionStore guard;
    private readonly IMongoCollection<User> users;
    private readonly IMongoCollection<RevokedToken> revoked;
    private readonly IOptionsMonitor<JwtBearerOptions> jwtOptions;
    private readonly IIsolatedDeletionProbe? probe;

    public IsolatedTransactionalDeletion(IMongoDatabase database,
        IOptionsMonitor<JwtBearerOptions> jwtOptions, IWebHostEnvironment environment,
        IIsolatedDeletionProbe? probe = null)
    {
        if (!environment.IsEnvironment("Testing")) throw new InvalidOperationException("Testing host required.");
        this.database = database;
        this.jwtOptions = jwtOptions;
        this.probe = probe;
        guard = new IsolatedAuthorizationRevisionStore(database);
        users = database.GetCollection<User>("users").WithReadPreference(ReadPreference.Primary)
            .WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
        revoked = database.GetCollection<RevokedToken>("revoked_tokens").WithReadPreference(ReadPreference.Primary)
            .WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
    }

    public async Task<User?> ScheduleAsync(string rawToken, string expectedSubject, long expectedVersion,
        DateTime requestedAtUtc, CancellationToken ct)
    {
        if (requestedAtUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC required.", nameof(requestedAtUtc));
        // Store and return the same millisecond precision supported by BSON DateTime.
        var requested = DateTimeOffset.FromUnixTimeMilliseconds(new DateTimeOffset(requestedAtUtc).ToUnixTimeMilliseconds()).UtcDateTime;
        var deleteAfter = requested.AddDays(7);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var session = await database.Client.StartSessionAsync(cancellationToken: deadline.Token);
        return await session.WithTransactionAsync<User?>(async (s, token) =>
        {
            probe?.OnAttempt();
            var authority = IsolatedTransactionalLogout.ValidateAuthority(rawToken, jwtOptions);
            if (authority is null || !string.Equals(authority.Subject, expectedSubject, StringComparison.Ordinal) ||
                authority.SessionVersion != expectedVersion) return null;
            var current = await guard.ReadAsync(s, authority.Subject, token);
            if (current.Status != "active" || current.SessionVersion != authority.SessionVersion ||
                await revoked.Find(s, x => x.Jti == authority.Jti).AnyAsync(token)) return null;
            _ = checked(current.SessionVersion + 1);
            if (probe is not null) await probe.BeforeCasAsync(token);
            var revision = await guard.AcquireAsync(s, current, token);
            var filter = Builders<User>.Filter.Eq(x => x.Id, authority.Subject) &
                Builders<User>.Filter.Eq(x => x.Status, "active") &
                Builders<User>.Filter.Eq(x => x.SessionVersion, current.SessionVersion) &
                Builders<User>.Filter.Eq(x => x.AuthorizationRevision, revision.Value);
            var update = Builders<User>.Update.Set(x => x.Status, "pending_deletion")
                .Set(x => x.DeletionRequestedAtUtc, requested)
                .Set(x => x.DeleteAfterUtc, deleteAfter)
                .Set(x => x.UpdatedAt, requested)
                .Inc(x => x.SessionVersion, 1L);
            var result = await users.FindOneAndUpdateAsync(s, filter, update,
                new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.After, IsUpsert = false, Collation = Collation.Simple }, token);
            if (result is null || result.AuthorizationRevision != revision.Value ||
                result.SessionVersion != checked(current.SessionVersion + 1) || result.Status != "pending_deletion" ||
                result.DeletionRequestedAtUtc != requested || result.DeleteAfterUtc != deleteAfter)
                throw new InvalidOperationException("Deletion transition mismatch; abort transaction.");
            return result;
        }, new TransactionOptions(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority), deadline.Token);
    }
}
