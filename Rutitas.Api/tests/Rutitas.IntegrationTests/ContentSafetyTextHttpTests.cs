using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ContentSafetyTextHttpTests
{
    private const string Endpoint =
        "/api/v1/moderation/text";

    private const string Allowed =
        "SYNTHETIC_TEXT_ALLOW_001";

    internal static WebApplicationFactory<Program> Configure(
        TestApiFactory factory,
        bool enabled)
    {
        return factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration(
                (_, config) =>
                {
                    config.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["ContentSafety:Enabled"] =
                                enabled ? "true" : "false",

                            ["ContentSafety:Provider"] =
                                "Mock",

                            ["AccountDeletionWorker:Enabled"] =
                                "false"
                        });
                });
        });
    }

    private static async Task<string> CreateSyntheticToken(
        TestApiFactory factory)
    {
        var user = new User
        {
            Email =
                $"synthetic-{Guid.NewGuid():N}@example.invalid",

            DisplayName = "Synthetic test user",
            Status = "active",
            SessionVersion = 1
        };

        await factory.Users.CreateAsync(user);

        var claims = new[]
        {
            new Claim("sub", user.Id!),

            new Claim(
                "jti",
                Guid.NewGuid().ToString("N")),

            new Claim("sessionVersion", "1"),

            new Claim("role", "student")
        };

        // Matches the existing isolated TestApiFactory.
        // This is not a production signing key.
        var signing = new SigningCredentials(
            new SymmetricSecurityKey(new byte[32]),
            SecurityAlgorithms.HmacSha256);

        var now = DateTime.UtcNow;

        var jwt = new JwtSecurityToken(
            issuer: "Rutitas.Api",
            audience: "Rutitas.Mobile",
            claims: claims,
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(5),
            signingCredentials: signing);

        return new JwtSecurityTokenHandler()
            .WriteToken(jwt);
    }

    internal static async Task Authenticate(
        HttpClient client,
        TestApiFactory factory)
    {
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                await CreateSyntheticToken(factory));
    }

    [Theory]
    [InlineData(2000, HttpStatusCode.OK)]
    [InlineData(2001, HttpStatusCode.BadRequest)]
    public async Task UnicodeScalarLimit_ReturnsExpectedStatus(
        int count,
        HttpStatusCode expected)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        var text = string.Concat(
            Enumerable.Repeat("\U0001F600", count));

        using var response = await Send(client, text);

        Assert.Equal(expected, response.StatusCode);
    }

    private static Task<HttpResponseMessage> Send(
        HttpClient client,
        string text = Allowed,
        string context = "review")
    {
        return client.PostAsJsonAsync(
            Endpoint,
            new { context, text });
    }

    [Fact]
    public async Task Disabled_Returns503()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, false);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        using var response = await Send(client);

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);
    }

    [Theory]
    [InlineData(
        "SYNTHETIC_TEXT_ALLOW_001",
        "approved")]
    [InlineData(
        "SYNTHETIC_TEXT_REVIEW_001",
        "pending_review")]
    [InlineData(
        "SYNTHETIC_TEXT_REJECT_001",
        "rejected")]
    [InlineData(
        "Unknown synthetic text",
        "pending_review")]
    public async Task Enabled_ReturnsExpectedDecision(
        string text,
        string expected)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        using var response = await Send(client, text);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var result = body.RootElement;

        Assert.Equal(
            expected,
            result.GetProperty("decision").GetString());

        Assert.Equal(
            "mock-candidate-v1",
            result.GetProperty("policyVersion").GetString());

        Assert.True(Guid.TryParse(
            result.GetProperty("moderationId").GetString(),
            out var id));

        Assert.NotEqual(Guid.Empty, id);

        Assert.True(DateTimeOffset.TryParse(
            result.GetProperty("evaluatedAtUtc").GetString(),
            out _));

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
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        using var response = await Send(client);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Fact]
    public async Task InvalidJwt_Returns401()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                "invalid-synthetic-jwt");

        using var response = await Send(client);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyText_Returns400(string text)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        using var response = await Send(client, text);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task OversizedText_Returns400()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        using var response = await Send(
            client,
            new string('x', 2001));

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Theory]
    [InlineData("profile_photo")]
    [InlineData("unknown")]
    [InlineData("")]
    public async Task InvalidContext_Returns400(
        string context)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        using var response = await Send(
            client,
            Allowed,
            context);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Theory]
    [InlineData("ownerId", "another-owner")]
    [InlineData("decision", "approved")]
    [InlineData("policyVersion", "fake-policy")]
    [InlineData("moderationId", "fake-id")]
    public async Task UntrustedFields_Return400(
        string field,
        string value)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        var payload = new Dictionary<string, string>
        {
            ["context"] = "review",
            ["text"] = Allowed,
            [field] = value
        };

        using var response = await client.PostAsJsonAsync(
            Endpoint,
            payload);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task UnsupportedMedia_Returns415()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        using var content = new StringContent(
            Allowed,
            Encoding.UTF8,
            "text/plain");

        using var response = await client.PostAsync(
            Endpoint,
            content);

        Assert.Equal(
            HttpStatusCode.UnsupportedMediaType,
            response.StatusCode);
    }

    [Fact]
    public async Task Request11_Returns429()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);
        using var client = app.CreateClient();

        await Authenticate(client, factory);

        for (var i = 0; i < 10; i++)
        {
            using var response = await Send(client);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);
        }

        using var rejected = await Send(client);

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            rejected.StatusCode);

        Assert.True(rejected.Headers.TryGetValues(
            "Retry-After",
            out var values));

        Assert.True(
            int.TryParse(values!.Single(), out var seconds)
            && seconds >= 1);
    }

    [Fact]
    public async Task RateLimit_IsolatedBetweenUsers()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, true);

        using var first = app.CreateClient();
        using var second = app.CreateClient();

        await Authenticate(first, factory);
        await Authenticate(second, factory);

        for (var i = 0; i < 10; i++)
        {
            using var response = await Send(first);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);
        }

        using var rejected = await Send(first);

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            rejected.StatusCode);

        using var accepted = await Send(second);

        Assert.Equal(
            HttpStatusCode.OK,
            accepted.StatusCode);
    }
}
