using System.Net;
using System.Net.Http.Headers;
using Rutitas.Api.Services;
using Xunit;

namespace Rutitas.UnitTests;

// The academic local photo store must answer exactly like the Blob endpoint that
// AzurePrivatePhotoBlobs expects, so ML05 keeps its replace-only-after-approval semantics.
public sealed class LocalPrivatePhotoHandlerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"rutitas-photos-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private HttpClient Client() => new(new LocalPrivatePhotoHandler(_root));

    private static string Url(string id) => $"https://synthetic.blob.core.windows.net/profile-photos-testing/{id}";

    private static HttpRequestMessage Put(string id, byte[] bytes, string type = "image/png")
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Url(id)) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(type);
        request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        return request;
    }

    [Fact]
    public async Task StoresReadsAndDeletesLikeBlob()
    {
        using var client = Client();
        var id = Guid.NewGuid().ToString("N");
        byte[] bytes = [1, 2, 3, 4];

        using (var created = await client.SendAsync(Put(id, bytes))) Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using (var again = await client.SendAsync(Put(id, bytes))) Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        using (var read = await client.GetAsync(Url(id)))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            Assert.Equal("image/png", read.Content.Headers.ContentType!.MediaType);
            Assert.Equal(bytes, await read.Content.ReadAsByteArrayAsync());
        }
        using (var deleted = await client.DeleteAsync(Url(id))) Assert.Equal(HttpStatusCode.Accepted, deleted.StatusCode);
        using (var gone = await client.DeleteAsync(Url(id))) Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        using (var missing = await client.GetAsync(Url(id))) Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [InlineData("../../escape")]
    [InlineData("not-a-photo-id")]
    [InlineData("ABCDEF0123456789ABCDEF0123456789")]
    public async Task RejectsAnythingButAPhotoId(string id)
    {
        using var client = Client();
        using var response = await client.SendAsync(Put(id, [1]));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Directory.EnumerateFiles(_root));
    }

    [Fact]
    public async Task RejectsNonImageContent()
    {
        using var client = Client();
        using var response = await client.SendAsync(Put(Guid.NewGuid().ToString("N"), [1], "text/plain"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public void RequiresAnAbsoluteRoot() =>
        Assert.Throws<InvalidOperationException>(() => new LocalPrivatePhotoHandler("relative/path"));
}
