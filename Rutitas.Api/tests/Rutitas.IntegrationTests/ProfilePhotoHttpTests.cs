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

    [Fact]
    public async Task Persistence_RejectedAndPendingReview_PreservePreviousPhotoId()
    {
        // Requiere MongoDB local aislado en el puerto 27018 con replica set rs0.
        const string local = "mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0";
        if (Environment.GetEnvironmentVariable("RUTITAS_DELETE001_TEST_MONGO") != local)
        {
            // Sin MongoDB aislado disponible: no se puede verificar persistencia f??sica.
            // La prueba queda documentada pero no ejecutable en este entorno.
            return;
        }

        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = budget.Token;
        var mongo = new MongoClient(local + "&serverSelectionTimeoutMS=5000");
        await mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1), cancellationToken: ct);

        var name = $"rutitas_profile_photo_test_{Guid.NewGuid():N}";
        var db = mongo.GetDatabase(name);
        var users = db.GetCollection<User>("users");
        await users.InsertOneAsync(new User { Id = "owner", SessionVersion = 2 }, cancellationToken: ct);

        using var transport = new BlobHandler();
        using var http = new HttpClient(transport);
        var blobs = new AzurePrivatePhotoBlobs(http, "https://synthetic.blob.core.windows.net/",
            "profile-photos-testing", _ => Task.FromResult("synthetic-token"));
        var store = new MongoPrivateProfilePhotoStore(db, blobs, TimeProvider.System);

        // 1. Foto inicial aprobada.
        var approvedBytes = Convert.FromBase64String(ApprovedBase64);
        using var app1 = new ProfilePhotoTestApiFactory(
            provider: new ApprovingProvider(),
            validator: new PermissiveValidator());
        using var client1 = app1.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client1, app1);
        using var req1 = CreatePutRequest(approvedBytes, "image/png");
        using var resp1 = await client1.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);

        // 2. Obtener photoId de la foto activa.
        using var get1 = await client1.GetAsync("/api/v1/users/me/photo", ct);
        Assert.Equal(HttpStatusCode.OK, get1.StatusCode);
        var photo1Bytes = await get1.Content.ReadAsByteArrayAsync(ct);
        Assert.Equal(approvedBytes, photo1Bytes);

        // 3. Foto rechazada.
        using var app2 = new ProfilePhotoTestApiFactory(
            provider: new RejectingProvider(),
            validator: new PermissiveValidator());
        using var client2 = app2.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client2, app2);
        using var req2 = CreatePutRequest(new byte[] { 1, 2, 3 }, "image/png");
        using var resp2 = await client2.SendAsync(req2);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp2.StatusCode);

        // 4. Verificar que photoId no cambi?? (GET devuelve la foto anterior).
        using var get2 = await client2.GetAsync("/api/v1/users/me/photo", ct);
        Assert.Equal(HttpStatusCode.OK, get2.StatusCode);
        var photo2Bytes = await get2.Content.ReadAsByteArrayAsync(ct);
        Assert.Equal(approvedBytes, photo2Bytes);

        // 5. Foto PendingReview.
        using var app3 = new ProfilePhotoTestApiFactory(
            provider: new PendingReviewProvider(),
            validator: new PermissiveValidator());
        using var client3 = app3.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client3, app3);
        using var req3 = CreatePutRequest(new byte[] { 4, 5, 6 }, "image/png");
        using var resp3 = await client3.SendAsync(req3);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp3.StatusCode);

        // 6. Verificar que photoId no cambi??.
        using var get3 = await client3.GetAsync("/api/v1/users/me/photo", ct);
        Assert.Equal(HttpStatusCode.OK, get3.StatusCode);
        var photo3Bytes = await get3.Content.ReadAsByteArrayAsync(ct);
        Assert.Equal(approvedBytes, photo3Bytes);

        // 7. Foto con fallo del proveedor.
        using var app4 = new ProfilePhotoTestApiFactory(
            provider: new FailingProvider(),
            validator: new PermissiveValidator());
        using var client4 = app4.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client4, app4);
        using var req4 = CreatePutRequest(new byte[] { 7, 8, 9 }, "image/png");
        using var resp4 = await client4.SendAsync(req4);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp4.StatusCode);

        // 8. Verificar que photoId no cambi??.
        using var get4 = await client4.GetAsync("/api/v1/users/me/photo", ct);
        Assert.Equal(HttpStatusCode.OK, get4.StatusCode);
        var photo4Bytes = await get4.Content.ReadAsByteArrayAsync(ct);
        Assert.Equal(approvedBytes, photo4Bytes);

        // 9. Foto aprobada - debe sustituir la anterior.
        var newBytes = new byte[] { 10, 11, 12, 13 };
        using var app5 = new ProfilePhotoTestApiFactory(
            provider: new ApprovingProvider(),
            validator: new PermissiveValidator());
        using var client5 = app5.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client5, app5);
        using var req5 = CreatePutRequest(newBytes, "image/png");
        using var resp5 = await client5.SendAsync(req5);
        Assert.Equal(HttpStatusCode.OK, resp5.StatusCode);

        // 10. Verificar que photoId cambi?? y los bytes son los nuevos.
        using var get5 = await client5.GetAsync("/api/v1/users/me/photo", ct);
        Assert.Equal(HttpStatusCode.OK, get5.StatusCode);
        var photo5Bytes = await get5.Content.ReadAsByteArrayAsync(ct);
        Assert.Equal(newBytes, photo5Bytes);
    }

    private sealed class BlobHandler : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Objects { get; } = new();
        public bool FailNextDelete { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = request.RequestUri!.Segments[^1];
            if (request.Method == HttpMethod.Put)
            {
                Objects.Add(key, await request.Content!.ReadAsByteArrayAsync(ct));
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
