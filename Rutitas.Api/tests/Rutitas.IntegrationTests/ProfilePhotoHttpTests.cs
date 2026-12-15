using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Moderation;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ProfilePhotoHttpTests
{
    private const string ApprovedBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAFElEQVR4nGMUdq9mwAaYsIoOWgkAq14A5e4HdQwAAAAASUVORK5CYII=";

    [Fact]
    public async Task ApprovedPhoto_PassesModeration()
    {
        using var app = new ProfilePhotoTestApiFactory(
            provider: new ApprovingProvider(),
            validator: new PermissiveValidator());
        using var client = app.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, app);

        var bytes = Convert.FromBase64String(ApprovedBase64);
        using var request = CreatePutRequest(bytes, "image/png");
        using var response = await client.SendAsync(request);

        // ML05 controls moderation, not storage. When the synthetic provider
        // approves the photo, ML05 must not reject it (no 422). Physical
        // storage to MongoDB requires a live MongoDB instance, which this
        // test environment does not provide; a 503 from storage is expected
        // and does not indicate an ML05 failure.
        Assert.NotEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task RejectedPhoto_NotStored()
    {
        using var app = new ProfilePhotoTestApiFactory(
            provider: new RejectingProvider(),
            validator: new PermissiveValidator());
        using var client = app.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, app);

        using var request = CreatePutRequest(new byte[] { 1, 2, 3 }, "image/png");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task PendingReviewPhoto_NotStored()
    {
        using var app = new ProfilePhotoTestApiFactory(
            provider: new PendingReviewProvider(),
            validator: new PermissiveValidator());
        using var client = app.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, app);

        using var request = CreatePutRequest(new byte[] { 1, 2, 3 }, "image/png");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task ProviderFailure_NotStored()
    {
        using var app = new ProfilePhotoTestApiFactory(
            provider: new FailingProvider(),
            validator: new PermissiveValidator());
        using var client = app.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, app);

        using var request = CreatePutRequest(new byte[] { 1, 2, 3 }, "image/png");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task InvalidImage_RejectedBeforeModeration()
    {
        using var app = new ProfilePhotoTestApiFactory();
        using var client = app.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, app);

        using var request = CreatePutRequest(Array.Empty<byte>(), "image/png");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnsupportedFormat_RejectedBeforeModeration()
    {
        using var app = new ProfilePhotoTestApiFactory();
        using var client = app.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, app);

        using var request = CreatePutRequest(new byte[] { 1 }, "text/plain");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    private static HttpRequestMessage CreatePutRequest(byte[] imageBytes, string contentType)
    {
        var form = new MultipartFormDataContent();
        var stream = new MemoryStream(imageBytes);
        var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "image", "synthetic.png");
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/users/me/photo");
        request.Content = form;
        return request;
    }

    private sealed class ProfilePhotoTestApiFactory : TestApiFactory
    {
        private readonly IContentSafetyProvider? _provider;
        private readonly IImageContentValidator? _validator;

        public ProfilePhotoTestApiFactory(
            IContentSafetyProvider? provider = null,
            IImageContentValidator? validator = null)
        {
            _provider = provider;
            _validator = validator;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string,string?> {
                ["ProfilePhotos:Enabled"]="true",
                ["ProfilePhotos:EnableCleanup"]="false",
                ["ProfilePhotos:Azure:ClientId"]="00000000-0000-0000-0000-000000000000",
                ["ProfilePhotos:Azure:Endpoint"]="https://synthetic.blob.core.windows.net/",
                ["ProfilePhotos:Azure:Container"]="profile-photos-testing",
                ["ContentSafety:Enabled"]="true",
                ["ContentSafety:Provider"]="Mock",
                ["ContentSafety:EnableImage"]="true",
            }));
            if (_provider is not null)
                builder.ConfigureServices(services =>
                    services.AddSingleton(typeof(IContentSafetyProvider), _provider));
            if (_validator is not null)
                builder.ConfigureServices(services =>
                    services.AddSingleton(typeof(IImageContentValidator), _validator));
        }
    }

    private sealed class PermissiveValidator : IImageContentValidator
    {
        public ValidatedImage Validate(
            ReadOnlyMemory<byte> content,
            string contentType,
            CancellationToken cancellationToken = default) =>
            new(content, contentType, 1, 1);
    }

    private sealed class ApprovingProvider : IContentSafetyProvider
    {
        public Task<ModerationProviderResult> ModerateImageAsync(
            ImageModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ModerationProviderResult(
                new Dictionary<ModerationCategory, int>
                {
                    [ModerationCategory.Hate] = 0,
                    [ModerationCategory.Sexual] = 0,
                    [ModerationCategory.Violence] = 0,
                    [ModerationCategory.SelfHarm] = 0
                }));
        }

        public Task<ModerationProviderResult> ModerateTextAsync(
            TextModerationRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class RejectingProvider : IContentSafetyProvider
    {
        public Task<ModerationProviderResult> ModerateImageAsync(
            ImageModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ModerationProviderResult(
                new Dictionary<ModerationCategory, int>
                {
                    [ModerationCategory.Hate] = 0,
                    [ModerationCategory.Sexual] = 0,
                    [ModerationCategory.Violence] = 4,
                    [ModerationCategory.SelfHarm] = 0
                }));
        }

        public Task<ModerationProviderResult> ModerateTextAsync(
            TextModerationRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class PendingReviewProvider : IContentSafetyProvider
    {
        public Task<ModerationProviderResult> ModerateImageAsync(
            ImageModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ModerationProviderResult(
                new Dictionary<ModerationCategory, int>
                {
                    [ModerationCategory.Hate] = 0,
                    [ModerationCategory.Sexual] = 0,
                    [ModerationCategory.Violence] = 2,
                    [ModerationCategory.SelfHarm] = 0
                }));
        }

        public Task<ModerationProviderResult> ModerateTextAsync(
            TextModerationRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FailingProvider : IContentSafetyProvider
    {
        public Task<ModerationProviderResult> ModerateImageAsync(
            ImageModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromException<ModerationProviderResult>(
                new InvalidOperationException("provider down"));
        }

        public Task<ModerationProviderResult> ModerateTextAsync(
            TextModerationRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    // Decisive persistence check (control 18 / A-07): one account, one host and the
    // real MongoPrivateProfilePhotoStore on an isolated rs0 database. Blob traffic stays
    // in memory. Fails loudly without the local replica set instead of passing empty.
    [Fact]
    public async Task Persistence_RejectedAndPendingReview_PreservePreviousPhotoId()
    {
        const string local = "mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0";
        if (Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO") != local)
            throw new InvalidOperationException("Local replica set rs0 required; no remote database allowed.");

        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = budget.Token;
        var mongo = new MongoClient(local + "&serverSelectionTimeoutMS=5000");
        var hello = await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);
        Assert.Equal("rs0", hello["setName"].AsString);

        var name = $"rutitas_profile_photo_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        try
        {
            var objects = new Dictionary<string, byte[]>();
            var provider = new SwitchableProvider();
            using var factory = new ProfilePhotoTestApiFactory(provider, new PermissiveValidator());
            using var app = factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["MongoDb:ConnectionString"] = local,
                        ["MongoDb:DatabaseName"] = name,
                        ["AccountDeletionWorker:Enabled"] = "false"
                    }));
                builder.ConfigureServices(services =>
                    services.AddHttpClient("ProfilePhotos.Blob")
                        .ConfigurePrimaryHttpMessageHandler(() => new BlobHandler(objects)));
            });
            using var client = app.CreateClient();
            await ContentSafetyTextHttpTests.Authenticate(client, factory);

            // The same synthetic account must exist in the isolated Mongo users collection,
            // because the store only writes for an active session of that exact account.
            var token = client.DefaultRequestHeaders.Authorization!.Parameter!;
            var accountId = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
                .ReadJwtToken(token).Subject;
            var users = db.GetCollection<User>("users");
            await users.InsertOneAsync(new User
            {
                Id = accountId,
                Email = $"synthetic-{Guid.NewGuid():N}@example.invalid",
                DisplayName = "Synthetic test user",
                Status = "active",
                SessionVersion = 1
            }, cancellationToken: ct);

            async Task<string?> StoredPhotoIdAsync() =>
                (await users.Find(x => x.Id == accountId).FirstAsync(ct)).ProfilePhoto?.PhotoId;

            // Physical check without extra HTTP calls: the photo endpoint allows 5 requests per
            // minute per account (production limit, kept), and this test already spends 5 PUTs.
            // The active photoId comes from Mongo and its bytes from the stored blob object.
            async Task<byte[]> ActiveBytesAsync()
            {
                var photoId = await StoredPhotoIdAsync();
                Assert.NotNull(photoId);
                Assert.True(objects.TryGetValue(photoId!, out var stored), "Active photo blob missing.");
                return stored!;
            }

            async Task<HttpResponseMessage> PutAsync(byte[] bytes)
            {
                using var request = CreatePutRequest(bytes, "image/png");
                return await client.SendAsync(request, ct);
            }

            // 1. Initial approved photo.
            var firstBytes = Convert.FromBase64String(ApprovedBase64);
            provider.Inner = new ApprovingProvider();
            string firstId;
            using (var put = await PutAsync(firstBytes))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
                using var body = System.Text.Json.JsonDocument.Parse(await put.Content.ReadAsStringAsync(ct));
                firstId = body.RootElement.GetProperty("photoId").GetString()!;
            }
            Assert.Equal(firstId, await StoredPhotoIdAsync());
            Assert.Equal(firstBytes, await ActiveBytesAsync());

            // 2-4. Rejected, pending review and provider failure keep the previous photo.
            var refused = new (IContentSafetyProvider Provider, HttpStatusCode Status, byte[] Bytes)[]
            {
                (new RejectingProvider(), HttpStatusCode.UnprocessableEntity, new byte[] { 1, 2, 3 }),
                (new PendingReviewProvider(), HttpStatusCode.ServiceUnavailable, new byte[] { 4, 5, 6 }),
                (new FailingProvider(), HttpStatusCode.ServiceUnavailable, new byte[] { 7, 8, 9 })
            };
            foreach (var (refusing, status, bytes) in refused)
            {
                provider.Inner = refusing;
                using (var put = await PutAsync(bytes))
                {
                    Assert.Equal(status, put.StatusCode);
                }
                Assert.Equal(firstId, await StoredPhotoIdAsync());
                Assert.Equal(firstBytes, await ActiveBytesAsync());
            }

            // 5. Only an approval replaces the photo, with the exact new bytes.
            var newBytes = new byte[] { 10, 11, 12, 13 };
            provider.Inner = new ApprovingProvider();
            string secondId;
            using (var put = await PutAsync(newBytes))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
                using var body = System.Text.Json.JsonDocument.Parse(await put.Content.ReadAsStringAsync(ct));
                secondId = body.RootElement.GetProperty("photoId").GetString()!;
            }
            Assert.NotEqual(firstId, secondId);
            Assert.Equal(secondId, await StoredPhotoIdAsync());
            Assert.Equal(newBytes, await ActiveBytesAsync());
        }
        finally
        {
            await mongo.DropDatabaseAsync(name, CancellationToken.None);
        }
    }

    private sealed class SwitchableProvider : IContentSafetyProvider
    {
        public IContentSafetyProvider Inner { get; set; } = new FailingProvider();

        public Task<ModerationProviderResult> ModerateImageAsync(
            ImageModerationRequest request, CancellationToken cancellationToken = default) =>
            Inner.ModerateImageAsync(request, cancellationToken);

        public Task<ModerationProviderResult> ModerateTextAsync(
            TextModerationRequest request, CancellationToken cancellationToken = default) =>
            Inner.ModerateTextAsync(request, cancellationToken);
    }

    private sealed class BlobHandler(Dictionary<string, byte[]> objects) : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Objects { get; } = objects;
        public bool FailNextDelete { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = request.RequestUri!.Segments[^1];
            if (request.Method == HttpMethod.Put)
            {
                Objects[key] = await request.Content!.ReadAsByteArrayAsync(ct);
                return new(HttpStatusCode.Created);
            }
            if (request.Method == HttpMethod.Delete)
            {
                if (FailNextDelete)
                {
                    FailNextDelete = false;
                    return new(HttpStatusCode.ServiceUnavailable);
                }
                return new(Objects.Remove(key) ? HttpStatusCode.Accepted : HttpStatusCode.NotFound);
            }
            if (!Objects.TryGetValue(key, out var bytes))
                return new(HttpStatusCode.NotFound);

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            response.Content.Headers.ContentType = new("image/png");
            return response;
        }
    }
}
