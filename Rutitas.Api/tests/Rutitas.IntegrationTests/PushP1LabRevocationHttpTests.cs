using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

using static Rutitas.IntegrationTests.PushP1LabReplayHttpTests;

namespace Rutitas.IntegrationTests;

public sealed class PushP1LabRevocationHttpTests
{
    [PushP1MongoFact]
    public Task RepeatedDeleteOnlyRevokesOnce() => ExerciseDeleteAsync(async (rows, a, _, installation) =>
    {
        await rows.InsertOneAsync(Binding(a, installation, "\"a\""));
        await DeleteAsync(a, installation, "\"a\"", HttpStatusCode.NoContent);
        await DeleteAsync(a, installation, "\"a\"", HttpStatusCode.NoContent);
        var state = await rows.Find(new BsonDocument("_id", installation)).SingleAsync();
        Assert.True(state["Binding"].IsBsonNull);
        Assert.Equal(2L, state["Revision"].ToInt64());
    });

    [PushP1MongoFact]
    public Task StaleDeleteLeavesOwnedBindingUnchanged() => ExerciseDeleteAsync(async (rows, a, _, installation) =>
    {
        var original = Binding(a, installation, "\"current\"");
        await rows.InsertOneAsync(original);
        await DeleteAsync(a, installation, "\"stale\"", HttpStatusCode.PreconditionFailed);
        Assert.Equal(original, await rows.Find(new BsonDocument("_id", installation)).SingleAsync());
    });

    [PushP1MongoFact]
    public Task DeletePreservesAnotherInstallationOfSameAccount() => ExerciseDeleteAsync(async (rows, a, _, installation) =>
    {
        var other = Guid.NewGuid().ToString("D");
        var original = Binding(a, other, "\"other\"");
        await rows.InsertManyAsync([Binding(a, installation, "\"a\""), original]);
        await DeleteAsync(a, installation, "\"a\"", HttpStatusCode.NoContent);
        Assert.True((await rows.Find(new BsonDocument("_id", installation)).SingleAsync())["Binding"].IsBsonNull);
        Assert.Equal(original, await rows.Find(new BsonDocument("_id", other)).SingleAsync());
    });

    [PushP1MongoFact]
    public Task LateDeleteFromAPreservesBindingOfB() => ExerciseDeleteAsync(async (rows, a, b, installation) =>
    {
        var original = Binding(a, installation, "\"a\"");
        await rows.InsertOneAsync(original);
        await DeleteAsync(b, installation, "\"a\"", HttpStatusCode.NoContent);
        Assert.Equal(original, await rows.Find(new BsonDocument("_id", installation)).SingleAsync());
        await DeleteAsync(a, installation, "\"a\"", HttpStatusCode.NoContent);

        // Seed the result of a subsequent B registration. Registration P1 has its own HTTP tests.
        var winner = Binding(b, installation, "\"b\"", revision: 3);
        var replaced = await rows.ReplaceOneAsync(
            new BsonDocument { { "_id", installation }, { "Revision", 2L }, { "Binding", BsonNull.Value } }, winner);
        Assert.Equal(1L, replaced.ModifiedCount);
        await DeleteAsync(a, installation, "\"a\"", HttpStatusCode.NoContent);
        Assert.Equal(winner, await rows.Find(new BsonDocument("_id", installation)).SingleAsync());
    });

    private static async Task ExerciseDeleteAsync(Func<IMongoCollection<BsonDocument>,
        HttpClient, HttpClient, string, Task> exercise)
    {
        const string connection = "mongodb://127.0.0.1:27018/?directConnection=true&serverSelectionTimeoutMS=3000";
        var databaseName = "rutitas_push_p1_test_" + Guid.NewGuid().ToString("N");
        var mongo = new MongoClient(connection);
        using var factory = CreateLabHost(connection, databaseName, new SingleDeliveryMailbox(), TimeProvider.System);
        using var a = factory.CreateDefaultClient(new Uri("https://localhost"));
        using var b = factory.CreateDefaultClient(new Uri("https://localhost"));
        try
        {
            var installation = Guid.NewGuid().ToString("D");
            using var anonymous = await a.DeleteAsync($"/api/v1/me/push-devices/{installation}");
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            await AuthenticateAsync(a);
            await AuthenticateAsync(b);
            await exercise(mongo.GetDatabase(databaseName).GetCollection<BsonDocument>("push_p1_testing_installations"),
                a, b, installation);
        }
        finally
        {
            await mongo.DropDatabaseAsync(databaseName);
        }
    }

    internal static BsonDocument Binding(HttpClient client, string installation, string tag, long revision = 1)
    {
        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
            .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter);
        string Reference(string claim) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            jwt.Claims.Single(item => item.Type == claim).Value)));
        return new BsonDocument
        {
            { "_id", installation }, { "Revision", revision },
            { "Binding", new BsonDocument
                {
                    { "AccountRef", Reference("sub") }, { "SessionRef", Reference("jti") },
                    { "BindingId", Guid.NewGuid().ToString("D") }, { "ETag", tag },
                    { "DestinationDigest", new string('a', 64) }, { "KeyDigest", new string('b', 64) }
                }
            },
            { "Receipts", new BsonArray() }
        };
    }

    private static async Task DeleteAsync(HttpClient client, string id, string tag, HttpStatusCode status)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/me/push-devices/{id}");
        request.Headers.IfMatch.Add(new EntityTagHeaderValue(tag));
        using var response = await client.SendAsync(request);
        Assert.Equal(status, response.StatusCode);
        if (status == HttpStatusCode.NoContent)
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        else
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("STALE_REVISION", body.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
    }
}
