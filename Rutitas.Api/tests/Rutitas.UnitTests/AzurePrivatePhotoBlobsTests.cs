using System.Net;
using System.Net.Http.Headers;
using Rutitas.Application.Interfaces;
using Rutitas.Infrastructure.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class AzurePrivatePhotoBlobsTests
{
    [Fact]
    public async Task UsesPrivateContainerAndRefreshesCredentialsForEachOperation()
    {
        var photoId = Guid.NewGuid();
        byte[] bytes = [1, 2, 3];
        var tokens = 0;
        using var http = new HttpClient(new Handler(async (request, ct) =>
        {
            Assert.Equal($"/profile-photos-testing/{photoId:N}", request.RequestUri!.AbsolutePath);
            Assert.Empty(request.RequestUri.Query);
            Assert.Equal($"synthetic-token-{tokens}", request.Headers.Authorization?.Parameter);
            if (request.Method == HttpMethod.Put)
            {
                Assert.Equal("*", Assert.Single(request.Headers.IfNoneMatch).Tag);
                Assert.Equal("BlockBlob", Assert.Single(request.Headers.GetValues("x-ms-blob-type")));
                Assert.Equal(bytes, await request.Content!.ReadAsByteArrayAsync(ct));
                return new(HttpStatusCode.Created);
            }
            if (request.Method == HttpMethod.Delete)
                return new(HttpStatusCode.NotFound);

            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return new(HttpStatusCode.OK) { Content = content };
        }));
        var blobs = Create(http, _ => Task.FromResult($"synthetic-token-{++tokens}"));

        await blobs.PutAsync(photoId, new(bytes, "image/png", 1, 1), CancellationToken.None);
        var result = Assert.IsType<PrivatePhotoContent>(await blobs.GetAsync(photoId, CancellationToken.None));
        Assert.Equal(bytes, result.Bytes);
        Assert.Equal("image/png", result.ContentType);
        await blobs.DeleteAsync(photoId, CancellationToken.None);
        Assert.Equal(3, tokens);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task FailedDeleteIsReportedToAllowDurableRetry(HttpStatusCode status)
    {
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(status))));
        var blobs = Create(http, _ => Task.FromResult("synthetic-token"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => blobs.DeleteAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task MissingCredentialPreventsUpload()
    {
        using var http = new HttpClient(new Handler((_, _) => throw new Xunit.Sdk.XunitException("Unexpected HTTP call.")));
        var blobs = Create(http, _ => Task.FromResult(string.Empty));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            blobs.PutAsync(Guid.NewGuid(), new(new byte[] { 1 }, "image/png", 1, 1), CancellationToken.None));
    }

    private static AzurePrivatePhotoBlobs Create(HttpClient http, Func<CancellationToken, Task<string>> getToken) =>
        new(http, "https://rutitas-test.blob.core.windows.net/", "profile-photos-testing", getToken);

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
