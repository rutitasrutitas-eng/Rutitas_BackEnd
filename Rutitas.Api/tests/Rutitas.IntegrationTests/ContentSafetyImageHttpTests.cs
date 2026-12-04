using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using SkiaSharp;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ContentSafetyImageHttpTests
{
    private const string Endpoint =
        "/api/v1/moderation/image";

    [Fact]
    public async Task ExactSyntheticFixture_ReturnsApproved()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        var bytes =
            Rutitas.Application.Moderation
                .SyntheticImageFixture.CreateApprovedPng();

        using var response = await Send(
            client,
            bytes);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            "approved",
            body.RootElement
                .GetProperty("decision")
                .GetString());

        Assert.Equal(
            "mock-candidate-v1",
            body.RootElement
                .GetProperty("policyVersion")
                .GetString());
    }

    private static byte[] CreateImage(
        SKEncodedImageFormat format =
            SKEncodedImageFormat.Png,
        int width = 32,
        int height = 32)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Blue);

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);

        return encoded.ToArray();
    }

    private static async Task<HttpResponseMessage> Send(
        HttpClient client,
        byte[] bytes,
        string contentType = "image/png",
        string context = "profile_photo",
        string? extraField = null)
    {
        using var form = new MultipartFormDataContent();

        form.Add(
            new StringContent(context),
            "context");

        using var file = new ByteArrayContent(bytes);

        file.Headers.ContentType =
            new MediaTypeHeaderValue(contentType);

        form.Add(file, "image", "synthetic-image");

        if (extraField is not null)
        {
            form.Add(
                new StringContent("synthetic-value"),
                extraField);
        }

        return await client.PostAsync(Endpoint, form);
    }

    [Theory]
    [InlineData(
        SKEncodedImageFormat.Png,
        "image/png",
        "profile_photo")]
    [InlineData(
        SKEncodedImageFormat.Jpeg,
        "image/jpeg",
        "vehicle_photo")]
    public async Task ValidImage_ReturnsSyntheticDecision(
        SKEncodedImageFormat format,
        string contentType,
        string context)
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            CreateImage(format),
            contentType,
            context);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var result = body.RootElement;

        Assert.Contains(
            result.GetProperty("decision").GetString(),
            new[] { "pending_review", "rejected" });

        Assert.Equal(
            "mock-candidate-v1",
            result.GetProperty("policyVersion").GetString());

        Assert.True(Guid.TryParse(
            result.GetProperty("moderationId").GetString(),
            out var moderationId));

        Assert.NotEqual(Guid.Empty, moderationId);

        Assert.Equal(
            4,
            result.EnumerateObject().Count());

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);
    }

    [Fact]
    public async Task MissingJwt_Returns401()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        using var response = await Send(
            client, CreateImage());

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Fact]
    public async Task Disabled_Returns503()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, false);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client, CreateImage());

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);
    }

    [Theory]
    [InlineData("review")]
    [InlineData("unknown")]
    public async Task InvalidContext_Returns400(
        string context)
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            CreateImage(),
            context: context);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Theory]
    [InlineData("ownerId")]
    [InlineData("decision")]
    [InlineData("imageUrl")]
    [InlineData("resourceId")]
    public async Task UntrustedField_Returns400(
        string field)
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            CreateImage(),
            extraField: field);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task OversizedImage_Returns413()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            new byte[4 * 1024 * 1024 + 1]);

        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            response.StatusCode);
    }

    [Fact]
    public async Task UnsupportedFormat_Returns415()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            CreateImage(),
            "image/gif");

        Assert.Equal(
            HttpStatusCode.UnsupportedMediaType,
            response.StatusCode);
    }

    [Fact]
    public async Task ForgedMediaType_Returns415()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            CreateImage(),
            "image/jpeg");

        Assert.Equal(
            HttpStatusCode.UnsupportedMediaType,
            response.StatusCode);
    }

    [Fact]
    public async Task TruncatedImage_Returns400()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            CreateImage()[..^8]);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task OversizedDimensions_Returns413()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await Send(
            client,
            CreateImage(width: 4097, height: 16));

        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            response.StatusCode);
    }

    [Fact]
    public async Task MissingFile_Returns400()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var form = new MultipartFormDataContent();

        form.Add(
            new StringContent("profile_photo"),
            "context");

        using var response = await client.PostAsync(
            Endpoint, form);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task JsonUrlRequest_Returns415()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await client.PostAsJsonAsync(
            Endpoint,
            new
            {
                context = "profile_photo",
                imageUrl =
                    "https://example.invalid/synthetic.png"
            });

        Assert.Equal(
            HttpStatusCode.UnsupportedMediaType,
            response.StatusCode);
    }

    [Fact]
    public async Task Request6_Returns429_SecondUserIsIndependent()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var first = app.CreateClient();
        using var second = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            first, factory);

        await ContentSafetyTextHttpTests.Authenticate(
            second, factory);

        var image = CreateImage();

        for (var i = 0; i < 5; i++)
        {
            using var response = await Send(first, image);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);
        }

        using var rejected = await Send(first, image);

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            rejected.StatusCode);

        Assert.True(rejected.Headers.TryGetValues(
            "Retry-After", out var values));

        Assert.True(
            int.TryParse(values!.Single(), out var seconds)
            && seconds >= 1);

        using var accepted = await Send(second, image);

        Assert.Equal(
            HttpStatusCode.OK,
            accepted.StatusCode);
    }
}
