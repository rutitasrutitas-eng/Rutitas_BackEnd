using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class SecurityHardeningHttpTests
{
    private static readonly string[] RequiredHeaders =
    [
        "X-Content-Type-Options", "X-Frame-Options", "Referrer-Policy",
        "Content-Security-Policy", "Permissions-Policy",
        "Cross-Origin-Opener-Policy", "Cross-Origin-Resource-Policy"
    ];

    [Theory]
    [InlineData("/api/v1/users/me")]          // 401 without token
    [InlineData("/api/v1/does-not-exist")]    // 404
    [InlineData("/health/live")]              // 200
    public async Task EveryResponseCarriesSecurityHeaders(string path)
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path);

        foreach (var name in RequiredHeaders)
        {
            Assert.True(response.Headers.Contains(name), $"{name} missing on {path}");
        }
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'",
            response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(response.Headers.Contains("Server"));
        Assert.False(response.Headers.Contains("X-Powered-By"));
    }

    [Fact]
    public async Task HstsIsSentOverHttps()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var response = await client.GetAsync("/health/live");

        Assert.Equal("max-age=31536000; includeSubDomains",
            response.Headers.GetValues("Strict-Transport-Security").Single());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ForwardedProtoOnlyTrustedWhenEnabled(bool enabled, bool expectHsts)
    {
        using var factory = new TestApiFactory();
        using var configured = factory.WithWebHostBuilder(host => host.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["ForwardedHeaders:Enabled"] = enabled.ToString() })));
        using var client = configured.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(request);

        Assert.Equal(expectHsts, response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task ExistingNoStoreIsPreserved()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task LivenessIsAnonymousAndMinimal()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ReadinessFailsClosedWithoutLeakingDetails()
    {
        // TestApiFactory points MongoDB to 127.0.0.1:1, which never answers.
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync());
    }
}
