using System.Net;
using System.Net.Http.Headers;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ProfilePhotoHttpTests
{
    [Theory]
    [InlineData("PUT")]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task AnonymousAndDefaultOffRequestsAreNotCached(string method)
    {
        using var app = new TestApiFactory();
        using var client = app.CreateClient();
        using var anonymous = CreateRequest(method);
        using var challenge = await client.SendAsync(anonymous);
        Assert.Equal(HttpStatusCode.Unauthorized, challenge.StatusCode);
        Assert.True(challenge.Headers.CacheControl?.NoStore);

        await ContentSafetyTextHttpTests.Authenticate(client, app);
        using var authenticated = CreateRequest(method);
        using var disabled = await client.SendAsync(authenticated);
        Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
        Assert.True(disabled.Headers.CacheControl?.NoStore);
    }

    private static HttpRequestMessage CreateRequest(string method)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), "/api/v1/users/me/photo");
        if (method == "PUT")
        {
            var form = new MultipartFormDataContent();
            var image = new ByteArrayContent([1]);
            image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(image, "image", "synthetic.png");
            request.Content = form;
        }
        return request;
    }
}
