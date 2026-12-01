using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Rutitas.Application.Maps;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed partial class MapsMockHttpTests
{
    private const string Prefix = "/api/v1/maps/";

    private const string ValidDirections = """
        {
          "origin":{"latitude":20,"longitude":-99},
          "destination":{"latitude":20.02,"longitude":-99.02},
          "waypoints":[{"latitude":20.01,"longitude":-99.01}],
          "travelMode":"driving"
        }
        """;

    private static WebApplicationFactory<Program> Configure(
        TestApiFactory factory,
        bool enabled = true,
        IMapsProvider? provider = null,
        int lookupLimit = 10,
        int directionsLimit = 5,
        int globalLimit = 100,
        int timeoutMilliseconds = 8000)
    {
        return factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Maps:Enabled"] =
                            enabled ? "true" : "false",
                        ["Maps:Provider"] = "Mock",
                        ["Maps:LookupPerMinute"] =
                            lookupLimit.ToString(),
                        ["Maps:DirectionsPerMinute"] =
                            directionsLimit.ToString(),
                        ["Maps:GlobalPerMinute"] =
                            globalLimit.ToString(),
                        ["Maps:TimeoutMilliseconds"] =
                            timeoutMilliseconds.ToString(),
                        ["AccountDeletionWorker:Enabled"] =
                            "false"
                    }));

            if (provider is not null)
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IMapsProvider>();
                    services.AddSingleton<IMapsProvider>(
                        provider);
                });
            }
        });
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> host) =>
        host.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress =
                    new Uri("https://localhost"),
                AllowAutoRedirect = false
            });

    private static async Task<string> Authenticate(
        TestApiFactory factory,
        HttpClient client,
        string tokenKind = "valid")
    {
        var user = new User
        {
            Email = $"{Guid.NewGuid():N}@example.invalid",
            DisplayName = "Synthetic MAPS user",
            Status = "active",
            SessionVersion = 1
        };

        await factory.Users.CreateAsync(user);

        var key = new byte[32];

        if (tokenKind == "wrong-signature")
            key[0] = 1;

        var claims = new[]
        {
            new Claim("sub", user.Id),
            new Claim("jti", Guid.NewGuid().ToString("N")),
            new Claim("sessionVersion", "1"),
            new Claim("role", "student")
        };

        var jwt = new JwtSecurityToken(
            issuer: "Rutitas.Api",
            audience: "Rutitas.Mobile",
            claims: claims,
            expires: tokenKind == "expired"
                ? DateTime.UtcNow.AddHours(-1)
                : DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(key),
                SecurityAlgorithms.HmacSha256));

        var token = new JwtSecurityTokenHandler()
            .WriteToken(jwt);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", token);

        return token;
    }

    private static Task<HttpResponseMessage> PostDirections(
        HttpClient client,
        string body = ValidDirections) =>
        client.PostAsync(
            Prefix + "directions",
            new StringContent(
                body, Encoding.UTF8, "application/json"));

    private static async Task<JsonDocument> Read(
        HttpResponseMessage response) =>
        JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

    private static async Task AssertProblem(
        HttpResponseMessage response,
        int expectedStatus)
    {
        Assert.Equal(
            expectedStatus, (int)response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var document = await Read(response);

        Assert.Equal(
            expectedStatus,
            document.RootElement.GetProperty("status").GetInt32());

        Assert.True(response.Headers.CacheControl?.NoStore);

        var text = document.RootElement.GetRawText();

        Assert.DoesNotContain(
            "stackTrace", text, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(
            "synthetic-internal-error", text);
    }

    [Fact]
    public async Task Search_Returns200()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "search?q=MOCK&limit=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(response.Headers.CacheControl?.NoStore);

        using var document = await Read(response);

        Assert.Equal("mock", document.RootElement.GetProperty("provider").GetString());

        var items = document.RootElement.GetProperty("items");

        Assert.Equal(2, items.GetArrayLength());

        Assert.Equal(
            "mock",
            items[0].GetProperty("resultType").GetString());
    }

    [Fact]
    public async Task UnknownSearch_ReturnsEmpty()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "search?q=SYNTHETIC-NOT-FOUND");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = await Read(response);

        Assert.Equal("mock", document.RootElement.GetProperty("provider").GetString());
        Assert.Equal(
            0,
            document.RootElement.GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("search")]
    [InlineData("search?q=")]
    [InlineData("search?q=a")]
    [InlineData("search?q=MOCK&limit=11")]
    [InlineData("search?q=MOCK&limit=0")]
    [InlineData("search?q=MOCK&limit=abc")]
    [InlineData("search?q=MOCK&q=OTHER")]
    [InlineData("search?q=MOCK&countryCode=mx")]
    [InlineData("search?q=MOCK&latitude=20")]
    [InlineData("search?q=MOCK&unexpected=true")]
    [InlineData("geocode?address=a")]
    [InlineData("reverse-geocode?latitude=91&longitude=0")]
    [InlineData("reverse-geocode?latitude=0&longitude=-181")]
    [InlineData("reverse-geocode?latitude=NaN&longitude=0")]
    [InlineData("reverse-geocode?latitude=0")]
    public async Task InvalidQuery_Returns400(string path)
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(Prefix + path);

        await AssertProblem(response, 400);
    }

    [Fact]
    public async Task Geocode_Returns200()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "geocode?address=Direccion%20sintetica%20A");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = await Read(response);

        var position =
            document.RootElement.GetProperty("position");

        Assert.Equal(
            20m, position.GetProperty("latitude").GetDecimal());

        Assert.Equal(
            -99m, position.GetProperty("longitude").GetDecimal());
    }

    [Fact]
    public async Task Reverse_Returns200()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "reverse-geocode?latitude=20.01&longitude=-99.01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = await Read(response);

        Assert.Equal(
            "mock-002",
            document.RootElement.GetProperty("providerId").GetString());
    }

    [Theory]
    [InlineData("geocode?address=SYNTHETIC-NOT-FOUND")]
    [InlineData("reverse-geocode?latitude=0&longitude=0")]
    public async Task UnknownPlace_Returns404(string path)
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(Prefix + path);

        await AssertProblem(response, 404);
    }

    [Fact]
    public async Task Directions_ReturnsMockGeoJson()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await PostDirections(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = await Read(response);

        var root = document.RootElement;

        Assert.Equal(
            "mock", root.GetProperty("provider").GetString());

        Assert.True(
            root.GetProperty("distanceMeters").GetInt32() > 0);

        Assert.True(
            root.GetProperty("durationSeconds").GetInt32() > 0);

        Assert.Equal(
            TimeSpan.Zero,
            root.GetProperty("calculatedAtUtc").GetDateTimeOffset().Offset);

        var geometry = root.GetProperty("geometry");

        Assert.Equal(
            "LineString", geometry.GetProperty("type").GetString());

        var points = geometry.GetProperty("coordinates");

        Assert.Equal(3, points.GetArrayLength());

        Assert.Equal(-99m, points[0][0].GetDecimal());
        Assert.Equal(20m, points[0][1].GetDecimal());

        Assert.Equal(-99.01m, points[1][0].GetDecimal());
        Assert.Equal(20.01m, points[1][1].GetDecimal());

        Assert.Equal(-99.02m, points[2][0].GetDecimal());
        Assert.Equal(20.02m, points[2][1].GetDecimal());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{\"origin\":null}")]
    [InlineData("{\"origin\":{\"latitude\":20},\"destination\":{\"latitude\":20,\"longitude\":-99},\"travelMode\":\"walking\"}")]
    [InlineData("{\"origin\":{\"latitude\":91,\"longitude\":0},\"destination\":{\"latitude\":20,\"longitude\":-99},\"travelMode\":\"driving\"}")]
    [InlineData("{\"origin\":{\"latitude\":20,\"longitude\":-99},\"destination\":{\"latitude\":21,\"longitude\":-99},\"travelMode\":\"cycling\"}")]
    public async Task InvalidDirections_Returns400(string body)
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await PostDirections(client, body);

        await AssertProblem(response, 400);
    }

    [Theory]
    [InlineData(",\"unknown\":true")]
    [InlineData(",\"travelMode\":\"walking\"")]
    [InlineData(",\"departAt\":\"not-a-date\"")]
    public async Task StrictJson_Returns400(string extra)
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        var body = ValidDirections.TrimEnd();

        body = body[..^1] + extra + "}";

        using var response = await PostDirections(client, body);

        await AssertProblem(response, 400);
    }

    [Fact]
    public async Task TooManyWaypoints_Returns400()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        var body = JsonSerializer.Serialize(new
        {
            origin = new { latitude = 20m, longitude = -99m },
            destination = new { latitude = 21m, longitude = -99m },
            travelMode = "driving",
            waypoints = Enumerable.Repeat(
                new { latitude = 20.01m, longitude = -99.01m },
                9)
        });

        using var response = await PostDirections(client, body);

        await AssertProblem(response, 400);
    }

    [Fact]
    public async Task OversizedBody_Returns400()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        var body = new string(' ', 17000) + ValidDirections;

        using var response = await PostDirections(client, body);

        await AssertProblem(response, 400);
    }

    [Fact]
    public async Task StationaryRoute_Returns404()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        const string body = """
            {
              "origin":{"latitude":20,"longitude":-99},
              "destination":{"latitude":20,"longitude":-99},
              "travelMode":"driving"
            }
            """;

        using var response = await PostDirections(client, body);

        await AssertProblem(response, 404);
    }

    [Theory]
    [InlineData("search?q=MOCK")]
    [InlineData("geocode?address=MOCK%20-%20Punto%20A")]
    [InlineData("reverse-geocode?latitude=20&longitude=-99")]
    [InlineData("directions")]
    public async Task MissingJwt_Returns401(string path)
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        using var response = path == "directions"
            ? await PostDirections(client)
            : await client.GetAsync(Prefix + path);

        await AssertProblem(response, 401);
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("expired")]
    [InlineData("wrong-signature")]
    public async Task InvalidJwt_Returns401(string kind)
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        if (kind == "malformed")
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer", "invalid.synthetic.jwt");
        }
        else
        {
            await Authenticate(factory, client, kind);
        }

        using var response = await client.GetAsync(
            Prefix + "search?q=MOCK");

        await AssertProblem(response, 401);
    }

    [Fact]
    public async Task DisabledMaps_Returns503()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory, enabled: false);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "search?q=MOCK");

        await AssertProblem(response, 503);
    }

    [Fact]
    public async Task LookupRateLimit_Returns429()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory, lookupLimit: 2);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        for (var i = 0; i < 2; i++)
        {
            using var accepted = await client.GetAsync(
                Prefix + "search?q=MOCK");

            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }

        using var rejected = await client.GetAsync(
            Prefix + "geocode?address=MOCK%20-%20Punto%20A");

        await AssertProblem(rejected, 429);

        Assert.True(rejected.Headers.Contains("Retry-After"));

        // Separate directions budget.
        using var directions = await PostDirections(client);

        Assert.Equal(HttpStatusCode.OK, directions.StatusCode);
    }

    [Fact]
    public async Task DirectionsRateLimit_Returns429()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory, directionsLimit: 1);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var accepted = await PostDirections(client);

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        using var rejected = await PostDirections(client);

        await AssertProblem(rejected, 429);

        Assert.True(rejected.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task GlobalRateLimit_AppliesAcrossUsers()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory, globalLimit: 1);

        using var first = CreateClient(host);
        using var second = CreateClient(host);

        await Authenticate(factory, first);
        await Authenticate(factory, second);

        using var accepted = await first.GetAsync(
            Prefix + "search?q=MOCK");

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        using var rejected = await second.GetAsync(
            Prefix + "search?q=MOCK");

        await AssertProblem(rejected, 429);
    }

    [Fact]
    public async Task LookupRateLimit_IsolatedByUser()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory, lookupLimit: 1);

        using var first = CreateClient(host);
        using var second = CreateClient(host);

        await Authenticate(factory, first);
        await Authenticate(factory, second);

        using var accepted = await first.GetAsync(
            Prefix + "search?q=MOCK");

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        using var rejected = await first.GetAsync(
            Prefix + "search?q=MOCK");

        await AssertProblem(rejected, 429);

        using var independent = await second.GetAsync(
            Prefix + "search?q=MOCK");

        Assert.Equal(HttpStatusCode.OK, independent.StatusCode);
    }

    [Theory]
    [InlineData("unavailable", 503)]
    [InlineData("invalid", 502)]
    [InlineData("failure", 502)]
    [InlineData("timeout", 504)]
    public async Task ProviderErrors_AreNormalized(
        string mode, int expectedStatus)
    {
        using var factory = new TestApiFactory();

        var provider = new SyntheticFailureProvider(mode);

        using var host = Configure(
            factory,
            provider: provider,
            timeoutMilliseconds: 100);

        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "search?q=MOCK");

        await AssertProblem(response, expectedStatus);

        Assert.Equal(1, provider.Calls);
    }

    private sealed class SyntheticFailureProvider
        : IMapsProvider
    {
        private readonly string _mode;

        public int Calls { get; private set; }

        public SyntheticFailureProvider(string mode)
        {
            _mode = mode;
        }

        public async Task<IReadOnlyList<Place>> SearchAsync(
            SearchQuery query,
            CancellationToken cancellationToken)
        {
            Calls++;

            if (_mode == "unavailable")
                throw new MapsUnavailableException();

            if (_mode == "failure")
                throw new InvalidOperationException(
                    "synthetic-internal-error");

            if (_mode == "timeout")
            {
                await Task.Delay(
                    Timeout.InfiniteTimeSpan,
                    cancellationToken);
            }

            return new[]
            {
                new Place(
                    "invalid",
                    "Invalid synthetic provider result",
                    null,
                    new Coordinate(91m, 0m),
                    "MX",
                    "invalid")
            };
        }

        public Task<Place?> GeocodeAsync(
            string address,
            string countryCode,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Place?> ReverseGeocodeAsync(
            Coordinate position,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DirectionsResult?> DirectionsAsync(
            DirectionsQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
