using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using SkiaSharp;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ContentSafetyProviderFailureHttpTests
{
    private static WebApplicationFactory<Program> Configure(
        TestApiFactory factory,
        string failure)
    {
        return ContentSafetyTextHttpTests
            .Configure(factory, true)
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<ContentSafetyRuntime>();

                    services.AddSingleton(
                        _ => ContentSafetyRuntime.Create(
                            true,
                            "Testing",
                            "Mock",
                            TimeProvider.System,
                            new SyntheticProvider(failure)));
                });
            });
    }

    [Theory]
    [InlineData(false, "invalid", 502)]
    [InlineData(false, "unavailable", 503)]
    [InlineData(false, "timeout", 504)]
    [InlineData(true, "invalid", 502)]
    [InlineData(true, "unavailable", 503)]
    [InlineData(true, "timeout", 504)]
    public async Task ProviderFailure_ReturnsExpectedProblemDetails(
        bool image,
        string failure,
        int expectedStatus)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, failure);
        using var client = app.CreateClient();

        client.Timeout = TimeSpan.FromSeconds(30);

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = image
            ? await SendImage(client)
            : await SendText(client);

        Assert.Equal(
            expectedStatus,
            (int)response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);

        var raw = await response.Content.ReadAsStringAsync();

        using var body = JsonDocument.Parse(raw);

        Assert.Equal(
            expectedStatus,
            body.RootElement.GetProperty("status").GetInt32());

        Assert.False(string.IsNullOrWhiteSpace(
            body.RootElement.GetProperty("title").GetString()));

        Assert.False(
            body.RootElement.TryGetProperty(
                "moderationId", out _));

        Assert.False(
            body.RootElement.TryGetProperty(
                "decision", out _));

        Assert.DoesNotContain(
            "SYNTHETIC_PRIVATE_UPSTREAM_DETAIL",
            raw);

        Assert.DoesNotContain(
            "SYNTHETIC_TEXT_ALLOW_001",
            raw);
    }

    [Fact]
    public async Task FavorableImageProviderResult_RemainsPending()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, "approved");
        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var response = await SendImage(client);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            "pending_review",
            body.RootElement.GetProperty("decision").GetString());
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", true)]
    [InlineData("Staging", true)]
    [InlineData("Production", false)]
    public void SyntheticOverride_IsRejectedOutsideTesting(
        string environment,
        bool enabled)
    {
        Assert.Throws<InvalidOperationException>(() =>
            ContentSafetyRuntime.Create(
                enabled,
                environment,
                "Mock",
                TimeProvider.System,
                new SyntheticProvider("approved")));
    }

    private static Task<HttpResponseMessage> SendText(
        HttpClient client)
    {
        return client.PostAsJsonAsync(
            "/api/v1/moderation/text",
            new
            {
                context = "review",
                text = "SYNTHETIC_TEXT_ALLOW_001"
            });
    }

    private static async Task<HttpResponseMessage> SendImage(
        HttpClient client)
    {
        using var bitmap = new SKBitmap(32, 32);

        bitmap.Erase(SKColors.Blue);

        using var image = SKImage.FromBitmap(bitmap);

        using var encoded = image.Encode(
            SKEncodedImageFormat.Png,
            100);

        using var form = new MultipartFormDataContent();

        form.Add(
            new StringContent("profile_photo"),
            "context");

        using var file = new ByteArrayContent(
            encoded.ToArray());

        file.Headers.ContentType =
            new MediaTypeHeaderValue("image/png");

        form.Add(
            file,
            "image",
            "synthetic-image.png");

        return await client.PostAsync(
            "/api/v1/moderation/image",
            form);
    }

    private sealed class SyntheticProvider(
        string failure) : IContentSafetyProvider
    {
        public Task<ModerationProviderResult> ModerateTextAsync(
            TextModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            return Execute(cancellationToken);
        }

        public Task<ModerationProviderResult> ModerateImageAsync(
            ImageModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            return Execute(cancellationToken);
        }

        private async Task<ModerationProviderResult> Execute(
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (failure)
            {
                case "invalid":
                    return new ModerationProviderResult(
                        new Dictionary<ModerationCategory, int>());

                case "unavailable":
                    throw new InvalidOperationException(
                        "SYNTHETIC_PRIVATE_UPSTREAM_DETAIL");

                case "timeout":
                    await Task.Delay(
                        Timeout.InfiniteTimeSpan,
                        cancellationToken);

                    throw new InvalidOperationException(
                        "Unexpected timeout completion.");

                case "approved":
                    return new ModerationProviderResult(
                        new Dictionary<ModerationCategory, int>
                        {
                            [ModerationCategory.Hate] = 0,
                            [ModerationCategory.Sexual] = 0,
                            [ModerationCategory.Violence] = 0,
                            [ModerationCategory.SelfHarm] = 0
                        });

                default:
                    throw new InvalidOperationException(
                        "Unknown synthetic scenario.");
            }
        }
    }
}
