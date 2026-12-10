using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Domain.Entities;

namespace Rutitas.Api.Services;

public sealed class ImmediateAccountDeletion(IMongoDatabase database)
{
    public const string EnabledKey = "AccountDeletion:EnableImmediateTesting";
    public const string DatabasePrefix = "rutitas_delete_immediate_test_";

    private static readonly HashSet<string> AccountOnlyCollections =
        new(StringComparer.Ordinal) { "users", "revoked_tokens", "routes" };

    public static bool IsIsolatedMongoConnection(string? connectionString) =>
        Uri.TryCreate(connectionString, UriKind.Absolute, out var uri) &&
        uri.Scheme == "mongodb" && uri.Host == "127.0.0.1" &&
        uri.UserInfo.Length == 0 &&
        uri.Query == "?directConnection=true&replicaSet=rs0";

    public async Task<bool> TryDeleteAsync(
        string userId,
        long sessionVersion,
        CancellationToken cancellationToken)
    {
        if (!ObjectId.TryParse(userId, out _) ||
            !database.DatabaseNamespace.DatabaseName.StartsWith(DatabasePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        using var collections = await database.ListCollectionNamesAsync(cancellationToken: cancellationToken);
        foreach (var name in await collections.ToListAsync(cancellationToken))
        {
            if (!AccountOnlyCollections.Contains(name) &&
                await database.GetCollection<BsonDocument>(name)
                    .WithReadPreference(ReadPreference.Primary)
                    .WithReadConcern(ReadConcern.Majority)
                    .Find(FilterDefinition<BsonDocument>.Empty)
                    .AnyAsync(cancellationToken))
            {
                return false;
            }
        }

        // The isolated host allows no writes to dependent collections.
        // Deleting the user also invalidates all sessions at the JWT validation boundary.
        var users = database.GetCollection<User>("users")
            .WithWriteConcern(WriteConcern.WMajority);
        var result = await users.DeleteOneAsync(
            user => user.Id == userId && user.Status == "active" &&
                user.SessionVersion == sessionVersion,
            cancellationToken);
        return result.DeletedCount == 1;
    }
}
