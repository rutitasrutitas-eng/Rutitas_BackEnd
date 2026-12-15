using System.Net;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class PushP1LabIsolationHttpTests
{
    [Fact]
    public async Task PushRegistrationRoutesAreAbsentWithDefaultConfiguration()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        var installation = Guid.NewGuid();
        var root = $"/api/v1/me/push-devices/{installation:D}";

        using var start = await client.PostAsync(root + "/challenges", null);
        using var confirm = await client.PostAsync(root + "/challenges/example/confirm", null);
        using var put = await client.PutAsync(root, null);
        using var delete = await client.DeleteAsync(root);
        Assert.All(new[] { start, confirm, put, delete }, response =>
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
    }
}
