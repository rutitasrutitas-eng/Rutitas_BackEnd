using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

// Candidate for isolated Testing only. Not registered in the API or production DI.
// No TTL, migration or automatic deletion is performed by this component.
public sealed class IsolatedAuthControls : ITokenRevocationRepository
{
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);
    private readonly IMongoCollection<User> users;
    private readonly IMongoCollection<RevokedToken> revoked;
    public IsolatedAuthControls(IMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var settings = database.Client.Settings;
        if (!Regex.IsMatch(database.DatabaseNamespace.DatabaseName, @"\Arutitas_authrev019a_test_[a-f0-9]{32}\z", RegexOptions.CultureInvariant) ||
            !settings.Servers.Any() || !settings.Servers.All(x => x.Host == "127.0.0.1" && x.Port == 27032) ||
            !Regex.IsMatch(settings.ReplicaSetName ?? "", @"\Ars[a-f0-9]{12}\z", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Dedicated synthetic replica set required.");
        users = database.GetCollection<User>("users").WithWriteConcern(WriteConcern.WMajority);
        revoked = database.GetCollection<RevokedToken>("revoked_tokens")
            .WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority)
            .WithWriteConcern(WriteConcern.WMajority);
    }

    // Must complete before accepting registrations. Existing duplicates cause failure;
    // never repair or delete historical rows automatically.
    public async Task InitializeEmailIndexAsync(CancellationToken ct = default)
    {
        var index = new CreateIndexModel<User>(Builders<User>.IndexKeys.Ascending(x => x.Email),
            new CreateIndexOptions { Name = "ux_users_email", Unique = true, Collation = Collation.Simple });
        await users.Indexes.CreateOneAsync(index, cancellationToken: ct);
    }

    public static DateTime RetainThroughUtc(DateTime expiresAt)
    {
        if (expiresAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Expiration must be UTC.", nameof(expiresAt));
        return expiresAt.Add(ClockSkew);
    }

    public async Task RevokeAsync(string jti, DateTime expiresAt, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jti)) throw new ArgumentException("JTI required.", nameof(jti));
        var until = RetainThroughUtc(expiresAt);
        var filter = Builders<RevokedToken>.Filter.Eq(x => x.Jti, jti);
        var update = Builders<RevokedToken>.Update.Max(x => x.ExpiresAt, until)
            .SetOnInsert(x => x.RevokedAt, DateTime.UtcNow);
        // A concurrent upsert may encounter the unique _id. Retry only the existing row,
        // with no new identity and no shortening of the retention interval.
        UpdateResult result;
        try
        {
            result = await revoked.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true }, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            result = await revoked.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = false }, cancellationToken);
        }
        if (!result.IsAcknowledged || (result.MatchedCount != 1 && result.UpsertedId is null))
            throw new InvalidOperationException("Revocation persistence not confirmed.");
    }

    public async Task<bool> IsRevokedAsync(string jti, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jti)) return true;
        return await revoked.Find(x => x.Jti == jti).AnyAsync(cancellationToken);
    }
}
