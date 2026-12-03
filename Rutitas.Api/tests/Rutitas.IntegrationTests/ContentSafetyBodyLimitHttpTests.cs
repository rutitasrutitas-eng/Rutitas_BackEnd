using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ContentSafetyBodyLimitHttpTests
{
    private const string TextEndpoint =
        "/api/v1/moderation/text";

    private const string ImageEndpoint =
        "/api/v1/moderation/image";

    private const int TextLimit = 32768;

    private const int ImageRequestLimit =
        4 * 1024 * 1024 + 65536;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OversizedTextBody_Returns413(
        bool declareLength)
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var content = new SyntheticContent(
            new byte[TextLimit + 1],
            "application/json",
            declareLength);

        using var response = await client.PostAsync(
            TextEndpoint,
            content);

        await AssertTooLarge(response);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OversizedMultipartBody_Returns413(
        bool declareLength)
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var content = new SyntheticContent(
            new byte[ImageRequestLimit + 1],
            "multipart/form-data; boundary=synthetic-boundary",
            declareLength);

        using var response = await client.PostAsync(
            ImageEndpoint,
            content);

        await AssertTooLarge(response);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidTextBody_ReachesController(
        bool declareLength)
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                context = "review",
                text = "SYNTHETIC_TEXT_ALLOW_001"
            });

        using var content = new SyntheticContent(
            bytes,
            "application/json",
            declareLength);

        using var response = await client.PostAsync(
            TextEndpoint,
            content);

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
    }

    [Fact]
    public async Task UnauthorizedRequest_Returns401()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        using var content = new SyntheticContent(
            new byte[TextLimit + 1],
            "application/json",
            false);

        using var response = await client.PostAsync(
            TextEndpoint,
            content);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    private static async Task AssertTooLarge(
        HttpResponseMessage response)
    {
        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            413,
            body.RootElement
                .GetProperty("status")
                .GetInt32());

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);
    }

    private sealed class SyntheticContent : HttpContent
    {
        private readonly byte[] _bytes;
        private readonly bool _declareLength;

        public SyntheticContent(
            byte[] bytes,
            string mediaType,
            bool declareLength)
        {
            _bytes = bytes;
            _declareLength = declareLength;

            Headers.ContentType =
                MediaTypeHeaderValue.Parse(mediaType);

            if (declareLength)
            {
                Headers.ContentLength = bytes.Length;
            }
        }

        protected override bool TryComputeLength(
            out long length)
        {
            length = _declareLength
                ? _bytes.Length
                : 0;

            return _declareLength;
        }

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context)
        {
            return stream.WriteAsync(
                _bytes,
                0,
                _bytes.Length);
        }
    }
}
