using System.Net;
using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class AzureContentSafetyProviderTests
{
    private const string Valid = """
        {"categoriesAnalysis":[{"category":"Hate","severity":0},{"category":"SelfHarm","severity":2},
        {"category":"Sexual","severity":4},{"category":"Violence","severity":6}]}
        """;

    [Fact]
    public async Task TextAndImageUseConfiguredVersionAndRequestFreshCredentials()
    {
        var requests = new List<(string Path, string? Token, string Body)>();
        using var http = new HttpClient(new Handler(async (request, ct) =>
        {
            requests.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.Parameter,
                await request.Content!.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Valid) };
        }));
        var index = 0;
        var provider = Create(http, _ => Task.FromResult($"test-token-{++index}"));
        var text = await provider.ModerateTextAsync(new(ModerationContext.Review, "synthetic text"));
        var image = await provider.ModerateImageAsync(new(ModerationContext.ProfilePhoto, new byte[] { 1, 2 }, "image/png"));
        Assert.Equal(6, text.Severities[ModerationCategory.Violence]);
        Assert.Equal(4, image.Severities[ModerationCategory.Sexual]);
        Assert.Equal("/contentsafety/text:analyze?api-version=2024-09-01", requests[0].Path);
        Assert.Equal("/contentsafety/image:analyze?api-version=2024-09-01", requests[1].Path);
        Assert.Equal("test-token-1", requests[0].Token);
        Assert.Equal("test-token-2", requests[1].Token);
        Assert.Contains("FourSeverityLevels", requests[0].Body);
        Assert.Contains("AQI=", requests[1].Body);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("malformed")]
    [InlineData("{\"categoriesAnalysis\":[{\"category\":\"Hate\",\"severity\":0}]}")]
    public async Task RejectsInvalidResponse(string body)
    {
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })));
        await Assert.ThrowsAsync<InvalidModerationProviderResultException>(() =>
            Create(http).ModerateTextAsync(new(ModerationContext.Review, "synthetic")));
    }

    [Fact]
    public async Task RejectsDuplicateCategoryAndUnsupportedSeverity()
    {
        foreach (var body in new[] { Valid.Replace("Violence", "Hate"), Valid.Replace("\"severity\":6", "\"severity\":3") })
        {
            using var http = new HttpClient(new Handler((_, _) => Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })));
            await Assert.ThrowsAsync<InvalidModerationProviderResultException>(() =>
                Create(http).ModerateTextAsync(new(ModerationContext.Review, "synthetic")));
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ProviderFailureCannotReturnAnApproval(HttpStatusCode status)
    {
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(status))));
        await Assert.ThrowsAsync<ModerationUnavailableException>(() =>
            Create(http).ModerateTextAsync(new(ModerationContext.Review, "synthetic")));
    }

    private static AzureContentSafetyProvider Create(HttpClient http,
        Func<CancellationToken, Task<string>>? token = null) =>
        new(http, "https://rutitas-test.cognitiveservices.azure.com", "2024-09-01",
            token ?? (_ => Task.FromResult("synthetic-token")));

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
