using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Api.Services;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class PushP1MongoFactAttribute : FactAttribute
{
    public PushP1MongoFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUTITAS_PUSH_P1_TEST_MONGO") != "1")
            Skip = "Requires opt-in to synthetic loopback MongoDB on port 27018.";
    }
}

public sealed class PushP1LabReplayHttpTests
{
    [PushP1MongoFact]
    public Task LostPutResponseReplaysOnlyOneMongoCommit() => ExercisePutAsync(null);

    [PushP1MongoFact]
    public Task ExpiredProofReturns410WithoutWriting() => ExercisePutAsync(HttpStatusCode.Gone);

    [PushP1MongoFact]
    public Task StaleRevisionReturns412WithoutReplacingBinding() => ExercisePutAsync(HttpStatusCode.PreconditionFailed);

    internal static async Task AuthenticateAsync(HttpClient client)
    {
        var email = $"p1-{Guid.NewGuid():N}@example.test";
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "a!";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password, displayName = "P1 synthetic fixture" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var loggedIn = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, loggedIn.StatusCode);
        using var session = JsonDocument.Parse(await loggedIn.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            session.RootElement.GetProperty("accessToken").GetString());
    }

    private static async Task ExercisePutAsync(HttpStatusCode? expectedError)
    {
        const string connection = "mongodb://127.0.0.1:27018/?directConnection=true&serverSelectionTimeoutMS=3000";
        var databaseName = "rutitas_push_p1_test_" + Guid.NewGuid().ToString("N");
        var mongo = new MongoClient(connection);
        var database = mongo.GetDatabase(databaseName);
        var mailbox = new SingleDeliveryMailbox();
        var clock = new LabClock { Now = DateTimeOffset.UtcNow };
        using var factory = CreateLabHost(connection, databaseName, mailbox, clock);
        using var transport = new LoseFirstPutResponse();
        using var client = factory.CreateDefaultClient(new Uri("https://localhost"), transport);
        try
        {
            var installation = Guid.NewGuid().ToString("D");
            var key = Guid.NewGuid().ToString("D");
            var root = $"/api/v1/me/push-devices/{installation}";
            using var anonymous = await client.DeleteAsync(root);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            await AuthenticateAsync(client);
            client.DefaultRequestHeaders.Add("Idempotency-Key", key);

            using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var fixture = JsonDocument.Parse(await File.ReadAllBytesAsync(
                Path.Combine(AppContext.BaseDirectory, "PushFixtures", "p1_respuesta_perdida_put.json")));
            var putBody = fixture.RootElement.GetProperty("exchanges")[2].GetProperty("request")
                .GetProperty("body").GetString()!;
            using var putJson = JsonDocument.Parse(putBody);
            using var start = await client.PostAsJsonAsync(root + "/challenges", new
            {
                purpose = "create",
                publicKey = Base64Url(p256.ExportSubjectPublicKeyInfo()),
                fcmToken = putJson.RootElement.GetProperty("fcmToken").GetString(),
                bodySha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(putBody))),
                precondition = "*"
            });
            Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);
            using var started = JsonDocument.Parse(await start.Content.ReadAsStringAsync());
            var challenge = started.RootElement;
            var ctx = challenge.GetProperty("context");
            var challengeId = challenge.GetProperty("challengeId").GetString()!;
            Assert.False(challenge.TryGetProperty("nonce", out _));
            Assert.Equal(challengeId, mailbox.ChallengeId);
            Assert.Equal(ctx.GetProperty("destinationDigest").GetString(), mailbox.Destination);
            string Field(string name) => ctx.GetProperty(name).GetString()!;
            var transcript = string.Join('\n', "RUTITAS-PUSH-P1", Field("environment"), Field("accountRef"),
                Field("sessionRef"), installation, Field("bindingRef"), Field("generation"),
                Field("destinationDigest"), Field("keyDigest"), Field("purpose"), key,
                Field("precondition"), challengeId, mailbox.Nonce, Field("bodySha256"),
                challenge.GetProperty("expiresAtUtc").GetString());
            var signature = p256.SignData(Encoding.ASCII.GetBytes(transcript), HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence);
            using var confirm = await client.PostAsJsonAsync($"{root}/challenges/{challengeId}/confirm",
                new { signature = Base64Url(signature) });
            Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
            using var confirmed = JsonDocument.Parse(await confirm.Content.ReadAsStringAsync());
            client.DefaultRequestHeaders.Add("X-Push-Proof", confirmed.RootElement.GetProperty("proofTicket").GetString());
            client.DefaultRequestHeaders.IfNoneMatch.Add(EntityTagHeaderValue.Any);
            var rows = database.GetCollection<BsonDocument>("push_p1_testing_installations");
            if (expectedError is { } expected)
            {
                if (expected == HttpStatusCode.Gone)
                    clock.Now = confirmed.RootElement.GetProperty("expiresAtUtc").GetDateTimeOffset();
                else
                {
                    // A competing registration claims the installation after
                    // this caller's create proof was confirmed.
                    await rows.InsertOneAsync(new BsonDocument
                    {
                        { "_id", installation }, { "Revision", 1L },
                        { "Binding", new BsonDocument
                            {
                                { "AccountRef", Field("accountRef") }, { "SessionRef", Field("sessionRef") },
                                { "BindingId", Guid.NewGuid().ToString("D") }, { "ETag", "\"winner\"" },
                                { "DestinationDigest", Field("destinationDigest") }, { "KeyDigest", Field("keyDigest") }
                            }
                        },
                        { "Receipts", new BsonArray() }
                    });
                }

                using var denied = await client.PutAsync(root,
                    new StringContent(putBody, Encoding.UTF8, "application/json"));
                Assert.Equal(expected, denied.StatusCode);
                using var error = JsonDocument.Parse(await denied.Content.ReadAsStringAsync());
                var details = error.RootElement.GetProperty("error");
                var code = expected == HttpStatusCode.Gone ? "PROOF_EXPIRED" : "STALE_REVISION";
                Assert.Equal(code, details.GetProperty("code").GetString());
                Assert.False(string.IsNullOrEmpty(details.GetProperty("message").GetString()));
                Assert.False(string.IsNullOrEmpty(details.GetProperty("requestId").GetString()));
                Assert.Null(denied.Headers.ETag);
                var persisted = await rows.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
                if (expected == HttpStatusCode.Gone)
                    Assert.Empty(persisted);
                else
                {
                    var winner = Assert.Single(persisted);
                    Assert.Equal(1L, winner["Revision"].ToInt64());
                    Assert.Equal("\"winner\"", winner["Binding"]["ETag"].AsString);
                    Assert.Empty(winner["Receipts"].AsBsonArray);
                }
                return;
            }

            await Assert.ThrowsAsync<HttpRequestException>(async () =>
            {
                using var lost = await client.PutAsync(root, new StringContent(putBody, Encoding.UTF8, "application/json"));
            });
            using var replay = await client.PutAsync(root, new StringContent(putBody, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            Assert.Equal(transport.LostTag, replay.Headers.ETag?.Tag);
            Assert.Equal(transport.LostBody, await replay.Content.ReadAsStringAsync());
            var state = Assert.Single(await rows.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync());
            Assert.Equal(1L, state["Revision"].ToInt64());
            Assert.Single(state["Receipts"].AsBsonArray);
        }
        finally
        {
            await mongo.DropDatabaseAsync(databaseName);
        }
    }

    internal static WebApplicationFactory<Program> CreateLabHost(string connection, string databaseName,
        SingleDeliveryMailbox mailbox, TimeProvider clock)
    {
        const string issuer = "Rutitas.Api.P1Lab";
        const string audience = "Rutitas.Mobile.P1Lab";
        var signingKey = RandomNumberGenerator.GetBytes(32);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDb:ConnectionString"] = connection,
                ["MongoDb:DatabaseName"] = databaseName,
                ["Jwt:Issuer"] = issuer,
                ["Jwt:Audience"] = audience,
                ["Jwt:SigningKey"] = Convert.ToBase64String(signingKey),
                ["Push:EnableP1RegistrationLab"] = "true"
            }));
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IPushP1LabMailbox>(mailbox);
                services.AddSingleton<TimeProvider>(clock);
            });
        });
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class LabClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class SingleDeliveryMailbox : IPushP1LabMailbox
    {
        internal string? ChallengeId { get; private set; }
        internal string? Destination { get; private set; }
        internal string? Nonce { get; private set; }

        public void Deliver(string destinationDigest, string challengeId, string nonce) =>
            (Destination, ChallengeId, Nonce) = (destinationDigest, challengeId, nonce);
    }

    private sealed class LoseFirstPutResponse : DelegatingHandler
    {
        internal string? LostTag { get; private set; }
        internal string? LostBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.Method != HttpMethod.Put || LostBody is not null || response.StatusCode != HttpStatusCode.Created)
                return response;
            using (response)
            {
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                LostTag = response.Headers.ETag?.Tag;
                Assert.NotNull(LostTag);
                LostBody = await response.Content.ReadAsStringAsync(cancellationToken);
            }
            throw new HttpRequestException("Synthetic lost response after commit.");
        }
    }
}
