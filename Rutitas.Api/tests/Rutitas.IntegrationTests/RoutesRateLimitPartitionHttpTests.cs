using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.IntegrationTests;

// Commit 23e9330 (academic USB host, all phones arrive as 127.0.0.1). The "routes" policy keeps
// 60 requests/minute; with RateLimiting:RoutesPerAccount it is counted per authenticated account
// instead of per IP. Anonymous calls stay per IP, login/register keep 5/min per IP, and the
// option is refused outside Testing. In-memory test host: every client shares one IP.
public sealed class RoutesRateLimitPartitionHttpTests
{
    private const string Routes = "/api/v1/routes";
    private const int Limit = 60;

    private static WebApplicationFactory<Program> Configure(TestApiFactory factory, bool perAccount,
        string environment = "Testing") =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RateLimiting:RoutesPerAccount"] = perAccount ? "true" : "false",
                    ["AccountDeletionWorker:Enabled"] = "false"
                }));
        });

    private static async Task<User> CreateUserAsync(TestApiFactory factory)
    {
        var user = new User
        {
            Email = $"synthetic-{Guid.NewGuid():N}@example.invalid",
            DisplayName = "Synthetic test user",
            Status = "active",
            SessionVersion = 1
        };
        await factory.Users.CreateAsync(user);
        return user;
    }

    // A new session (distinct jti) for an existing synthetic account.
    private static HttpClient Session(WebApplicationFactory<Program> app, User user)
    {
        var jwt = new JwtSecurityToken(
            issuer: "Rutitas.Api",
            audience: "Rutitas.Mobile",
            claims:
            [
                new Claim("sub", user.Id!),
                new Claim("jti", Guid.NewGuid().ToString("N")),
                new Claim("sessionVersion", "1"),
                new Claim("role", "student")
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(new byte[32]), SecurityAlgorithms.HmacSha256));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        return client;
    }

    private static async Task SpendAsync(HttpClient client, int count, HttpStatusCode expected)
    {
        for (var i = 0; i < count; i++)
        {
            using var response = await client.GetAsync(Routes);
            Assert.Equal(expected, response.StatusCode);
        }
    }

    private static async Task<HttpStatusCode> NextAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Routes);
        return response.StatusCode;
    }

    [Fact]
    public async Task PerAccount_AccountsAreIsolatedFromEachOther()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, perAccount: true);
        using var a = Session(app, await CreateUserAsync(factory));
        using var b = Session(app, await CreateUserAsync(factory));

        await SpendAsync(a, Limit, HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.TooManyRequests, await NextAsync(a));
        Assert.Equal(HttpStatusCode.OK, await NextAsync(b)); // same IP, own quota
    }

    [Fact]
    public async Task PerAccount_SessionsOfTheSameAccountShareOneQuota()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, perAccount: true);
        var user = await CreateUserAsync(factory);
        using var first = Session(app, user);
        using var second = Session(app, user);

        await SpendAsync(first, Limit / 2, HttpStatusCode.OK);
        await SpendAsync(second, Limit / 2, HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.TooManyRequests, await NextAsync(second));
        Assert.Equal(HttpStatusCode.TooManyRequests, await NextAsync(first));
    }

    [Fact]
    public async Task PerAccount_AnonymousCallsStayLimitedPerIp()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, perAccount: true);
        using var anonymous = app.CreateClient();

        await SpendAsync(anonymous, Limit, HttpStatusCode.Unauthorized);
        Assert.Equal(HttpStatusCode.TooManyRequests, await NextAsync(anonymous));
    }

    [Fact]
    public async Task Default_AuthenticatedAccountsShareThePerIpWindow()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, perAccount: false);
        using var a = Session(app, await CreateUserAsync(factory));
        using var b = Session(app, await CreateUserAsync(factory));

        await SpendAsync(a, Limit, HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.TooManyRequests, await NextAsync(b)); // unchanged behavior
    }

    [Theory]
    [InlineData("/api/v1/auth/login")]
    [InlineData("/api/v1/auth/register")]
    public async Task PerAccount_LoginAndRegisterKeepFivePerMinutePerIp(string path)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, perAccount: true);
        using var client = app.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            using var response = await client.PostAsJsonAsync(path,
                new { email = "", password = "", displayName = "" });
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }
        using var limited = await client.PostAsJsonAsync(path,
            new { email = "", password = "", displayName = "" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public void PerAccount_IsRefusedOutsideTesting()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, perAccount: true, environment: "Production");
        var failure = Assert.ThrowsAny<Exception>(() => app.CreateClient());
        Assert.Contains("RoutesPerAccount is restricted to Testing", Flatten(failure));
    }

    private static string Flatten(Exception exception) =>
        exception.InnerException is null ? exception.Message
            : exception.Message + " | " + Flatten(exception.InnerException);
}
