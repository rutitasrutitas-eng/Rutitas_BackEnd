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
using Rutitas.Infrastructure.Maps;
using Xunit;

namespace Rutitas.IntegrationTests;

// Exercises the Azure Maps adapter through the normal HTTP runtime with a
// controlled upstream. No Atlas call and no real credential are used.
public sealed class MapsAzureHttpTests
{
    private const string Prefix = "/api/v1/maps/";
    private const string SyntheticToken = "synthetic-azure-maps-token";
    private static readonly Guid AccountId =
        Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001");
    private static readonly Coordinate Origin = new(19.2m, -99.1m);
    private static readonly Coordinate Midpoint = new(19.25m, -99.15m);
    private static readonly Coordinate Destination = new(19.3m, -99.2m);

    [Fact]
    public async Task SearchGeocodeReverseAndDirectionsUseTheControlledUpstream()
    {
        using var factory = new TestApiFactory();
        using var upstream = new Upstream();
        using var host = Configure(factory, upstream);
        using var client = CreateClient(host);
        await Authenticate(factory, client);

        using (var response = await client.GetAsync(
            Prefix + "search?q=Ruta%20QA%20%26&limit=2&latitude=19.2&longitude=-99.1"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await Read(response);
            var root = document.RootElement;
            Assert.Equal("azure-maps",
                root.GetProperty("provider").GetString());
            var items = root.GetProperty("items");
            Assert.Equal(1, items.GetArrayLength());
            Assert.Equal("Punto QA",
                items[0].GetProperty("label").GetString());
            Assert.Equal("MX",
                items[0].GetProperty("countryCode").GetString());
            Assert.Contains("query=Ruta%20QA%20%26", upstream.LastQuery);
            Assert.Contains("countrySet=MX", upstream.LastQuery);
            Assert.Contains("lat=19.2", upstream.LastQuery);
        }

        using (var response = await client.GetAsync(
            Prefix + "geocode?address=Zona%20QA"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await Read(response);
            var root = document.RootElement;
            Assert.Equal("Zona QA", root.GetProperty("label").GetString());
            Assert.Equal("MX",
                root.GetProperty("countryCode").GetString());
            Assert.Equal(19.2m,
                root.GetProperty("position").GetProperty("latitude").GetDecimal());
            Assert.Equal(-99.1m,
                root.GetProperty("position").GetProperty("longitude").GetDecimal());
            Assert.Contains("countryRegion=MX", upstream.LastQuery);
        }

        using (var response = await client.GetAsync(
            Prefix + "reverse-geocode?latitude=19.2&longitude=-99.1"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await Read(response);
            Assert.Equal("Zona QA",
                document.RootElement.GetProperty("label").GetString());
            Assert.Contains("coordinates=-99.1%2C19.2", upstream.LastQuery);
        }

        using (var response = await PostDirections(client))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await Read(response);
            var root = document.RootElement;
            Assert.Equal("azure-maps",
                root.GetProperty("provider").GetString());
            Assert.Equal(1201,
                root.GetProperty("distanceMeters").GetInt32());
            Assert.Equal(300,
                root.GetProperty("durationSeconds").GetInt32());
            var points = root.GetProperty("geometry")
                .GetProperty("coordinates");
            Assert.Equal(3, points.GetArrayLength());
            Assert.Equal(-99.1m, points[0][0].GetDecimal());
            Assert.Equal(19.2m, points[0][1].GetDecimal());
            Assert.Equal(-99.2m, points[2][0].GetDecimal());
            Assert.Equal(19.3m, points[2][1].GetDecimal());
        }

        Assert.Equal(4, upstream.Calls);
    }

    [Fact]
    public async Task UpstreamAuthorizationFailureIsUnavailableWithoutLeakingBody()
    {
        using var factory = new TestApiFactory();
        using var upstream = new Upstream(mode: "unauthorized");
        using var host = Configure(factory, upstream);
        using var client = CreateClient(host);
        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "search?q=Ruta%20QA");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("upstream-private-detail", text);
    }

    [Fact]
    public async Task InconsistentRouteGeometryIsRejectedByTheOutputValidator()
    {
        using var factory = new TestApiFactory();
        using var upstream = new Upstream(mode: "inconsistent-route");
        using var host = Configure(factory, upstream);
        using var client = CreateClient(host);
        await Authenticate(factory, client);

        using var response = await PostDirections(client);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task MissingAzureCredentialIsUnavailable()
    {
        using var factory = new TestApiFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Maps:Enabled"] = "true",
                        ["Maps:Provider"] = "AzureMaps",
                        ["Maps:Azure:AccountId"] = AccountId.ToString("D"),
                        ["Maps:Azure:AccessToken"] = "",
                        ["AccountDeletionWorker:Enabled"] = "false"
                    }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IMapsProvider>();
                services.AddSingleton<IMapsProvider>(
                    new AzureMapsProvider(
                        new HttpClient(
                            new Upstream()),
                        _ => ValueTask.FromResult(string.Empty),
                        AccountId,
                        TimeProvider.System));
            });
        });
        using var client = CreateClient(host);
        await Authenticate(factory, client);

        using var response = await client.GetAsync(
            Prefix + "search?q=Ruta%20QA");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    private static WebApplicationFactory<Program> Configure(
        TestApiFactory factory,
        Upstream upstream) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Maps:Enabled"] = "true",
                        ["Maps:Provider"] = "AzureMaps",
                        ["Maps:Azure:AccountId"] = AccountId.ToString("D"),
                        ["Maps:Azure:AccessToken"] = SyntheticToken,
                        ["Maps:LookupPerMinute"] = "10",
                        ["Maps:DirectionsPerMinute"] = "5",
                        ["Maps:GlobalPerMinute"] = "100",
                        ["Maps:TimeoutMilliseconds"] = "2000",
                        ["AccountDeletionWorker:Enabled"] = "false"
                    }));

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IMapsProvider>();
                services.AddSingleton<IMapsProvider>(
                    new AzureMapsProvider(
                        new HttpClient(upstream)
                        {
                            Timeout = Timeout.InfiniteTimeSpan
                        },
                        _ => ValueTask.FromResult(SyntheticToken),
                        AccountId,
                        TimeProvider.System));
            });
        });

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> host) =>
        host.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });

    private static Task<HttpResponseMessage> PostDirections(
        HttpClient client) =>
        client.PostAsync(
            Prefix + "directions",
            new StringContent(
                """
                {
                  "origin":{"latitude":19.2,"longitude":-99.1},
                  "destination":{"latitude":19.3,"longitude":-99.2},
                  "waypoints":[{"latitude":19.25,"longitude":-99.15}],
                  "travelMode":"driving"
                }
                """,
                Encoding.UTF8,
                "application/json"));

    private static async Task<JsonDocument> Read(
        HttpResponseMessage response) =>
        JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

    private static async Task Authenticate(
        TestApiFactory factory,
        HttpClient client)
    {
        var user = new User
        {
            Email = $"{Guid.NewGuid():N}@example.invalid",
            DisplayName = "Synthetic Azure Maps user",
            Status = "active",
            SessionVersion = 1
        };

        await factory.Users.CreateAsync(user);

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
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(new byte[32]),
                SecurityAlgorithms.HmacSha256));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                new JwtSecurityTokenHandler().WriteToken(jwt));
    }

    private sealed class Upstream(
        string mode = "normal") : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public string LastQuery { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("atlas.microsoft.com",
                request.RequestUri!.Host);
            Assert.Equal("https", request.RequestUri.Scheme);
            Assert.Equal("Bearer",
                request.Headers.Authorization?.Scheme);
            Assert.Equal(SyntheticToken,
                request.Headers.Authorization?.Parameter);
            Assert.Equal(AccountId.ToString("D"),
                Assert.Single(
                    request.Headers.GetValues("x-ms-client-id")));

            LastQuery = request.RequestUri.Query;

            if (mode == "unauthorized")
            {
                return new HttpResponseMessage(
                    HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent(
                        "upstream-private-detail")
                };
            }

            return request.RequestUri.AbsolutePath switch
            {
                "/search/fuzzy/json" => Json(
                    """
                    {"results":[
                      {"id":"us-1","address":{"freeformAddress":"Outside MX","countryCode":"US"},
                       "position":{"lat":30,"lon":-100},"type":"POI"},
                      {"id":"mx-1","address":{"freeformAddress":"Zona QA","countryCode":"MX"},
                       "poi":{"name":"Punto QA"},"position":{"lat":19.2,"lon":-99.1},"type":"POI"}]}
                    """),
                "/geocode" => Json(
                    """
                    {"features":[{"id":"geo-1","geometry":{"type":"Point","coordinates":[-99.1,19.2]},
                    "properties":{"address":{"formattedAddress":"Zona QA","countryRegion":{"iso":"MX"}},"type":"Address"}}]}
                    """),
                "/reverseGeocode" => Json(
                    """
                    {"features":[{"id":"rev-1","geometry":{"type":"Point","coordinates":[-99.1,19.2]},
                    "properties":{"address":{"formattedAddress":"Zona QA","countryRegion":{"iso":"MX"}},"type":"Address"}}]}
                    """),
                "/route/directions" => await RouteAsync(
                    request, cancellationToken),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }

        private async Task<HttpResponseMessage> RouteAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            using var body = JsonDocument.Parse(
                await request.Content!.ReadAsStringAsync(
                    cancellationToken));
            var features = body.RootElement.GetProperty("features");
            var start = features[0]
                .GetProperty("geometry").GetProperty("coordinates");
            var end = features[features.GetArrayLength() - 1]
                .GetProperty("geometry").GetProperty("coordinates");
            var first = mode == "inconsistent-route"
                ? new[] { 0m, 0m }
                : new[] { start[0].GetDecimal(), start[1].GetDecimal() };
            var last = new[]
            {
                end[0].GetDecimal(),
                end[1].GetDecimal()
            };
            var middle = new[] { -99.15m, 19.25m };

            var payload = new
            {
                features = new[]
                {
                    new
                    {
                        properties = new
                        {
                            type = "RoutePath",
                            distanceInMeters = 1200.4m,
                            durationInSeconds = 300
                        },
                        geometry = new
                        {
                            type = "MultiLineString",
                            coordinates = new[]
                            {
                                new[] { first, middle },
                                new[] { middle, last }
                            }
                        }
                    }
                }
            };

            return Json(JsonSerializer.Serialize(payload));
        }

        private static HttpResponseMessage Json(
            string body) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(body)
            };
    }
}
