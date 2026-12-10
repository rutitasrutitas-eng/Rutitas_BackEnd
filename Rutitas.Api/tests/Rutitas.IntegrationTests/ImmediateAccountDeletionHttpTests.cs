using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Api.Services;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ImmediateAccountDeletionHttpTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_RequiresConfirmationAndOnlySucceedsAfterPhysicalDeletion(bool hasRelatedData)
    {
        var connection = Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO");
        Assert.True(ImmediateAccountDeletion.IsIsolatedMongoConnection(connection));
        var databaseName = ImmediateAccountDeletion.DatabasePrefix + Guid.NewGuid().ToString("N");
        var mongo = new MongoClient(connection);
        var database = mongo.GetDatabase(databaseName);

        try
        {
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, config) =>
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MongoDb:ConnectionString"] = connection,
                        ["MongoDb:DatabaseName"] = databaseName,
                        ["Jwt:Issuer"] = "Rutitas.Api",
                        ["Jwt:Audience"] = "Rutitas.Mobile",
                        ["Jwt:SigningKey"] = Convert.ToBase64String(new byte[32]),
                        [ImmediateAccountDeletion.EnabledKey] = "true"
                    }));
            });
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            var credentials = new
            {
                email = $"delete-{Guid.NewGuid():N}@example.test",
                password = "SyntheticPassword123!",
                displayName = "Synthetic account"
            };

            using var registration = await client.PostAsJsonAsync("/api/v1/auth/register", credentials);
            Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
            using var login = await client.PostAsJsonAsync("/api/v1/auth/login", credentials);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", loginBody.RootElement.GetProperty("accessToken").GetString());

            using var unconfirmed = await client.DeleteAsync("/api/v1/users/me");
            Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
            var users = database.GetCollection<BsonDocument>("users");
            Assert.Equal(1, await users.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));

            if (hasRelatedData)
            {
                await database.GetCollection<BsonDocument>("recurringBookings")
                    .InsertOneAsync(new BsonDocument("fixture", true));
            }

            using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/users/me");
            request.Headers.Add("X-Confirm-Account-Deletion", "true");
            using var result = await client.SendAsync(request);
            Assert.True(result.Headers.CacheControl?.NoStore);
            Assert.Equal(hasRelatedData ? HttpStatusCode.Conflict : HttpStatusCode.NoContent, result.StatusCode);
            Assert.Equal(hasRelatedData ? 1 : 0, await users.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));

            if (!hasRelatedData)
            {
                using var profile = await client.GetAsync("/api/v1/users/me");
                Assert.Equal(HttpStatusCode.Unauthorized, profile.StatusCode);
                client.DefaultRequestHeaders.Authorization = null;
                using var retryLogin = await client.PostAsJsonAsync("/api/v1/auth/login", credentials);
                Assert.Equal(HttpStatusCode.Unauthorized, retryLogin.StatusCode);
            }
        }
        finally
        {
            await mongo.DropDatabaseAsync(databaseName);
        }
    }
}
