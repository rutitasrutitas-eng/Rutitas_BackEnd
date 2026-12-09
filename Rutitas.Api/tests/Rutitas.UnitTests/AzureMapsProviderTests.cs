using System.Net;
using System.Text.Json;
using Rutitas.Application.Maps;
using Rutitas.Infrastructure.Maps;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class AzureMapsProviderTests
{
    private static readonly Guid AccountId = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001");
    private static readonly Coordinate Start = new(19.2m, -99.1m);
    private static readonly Coordinate End = new(19.3m, -99.2m);

    [Fact]
    public async Task SearchPreservesCountryAndEncodesQuery()
    {
        using var http = new HttpClient(new Stub(async (request, _) =>
        {
            Assert.Equal("/search/fuzzy/json", request.RequestUri!.AbsolutePath);
            Assert.Contains("query=Ruta%20QA%20%26", request.RequestUri.Query);
            Assert.Contains("countrySet=MX", request.RequestUri.Query);
            Assert.Contains("lat=19.2", request.RequestUri.Query);
            Assert.Contains("lon=-99.1", request.RequestUri.Query);
            return await Task.FromResult(Json("""
                {"results":[{"id":"place-qa","address":{"freeformAddress":"Zona QA","countryCode":"MX"},
                  "poi":{"name":"Punto QA"},"position":{"lat":19.2,"lon":-99.1},"type":"POI"}]}
                """));
        }));
        var place = Assert.Single(await Provider(http).SearchAsync(new("Ruta QA &", Position: Start), default));
        Assert.Equal("Punto QA", place.Label);
        Assert.Equal(Start, place.Position);
    }

    [Theory]
    [InlineData(false, "/geocode", "countryRegion=MX")]
    [InlineData(true, "/reverseGeocode", "coordinates=-99.1%2C19.2")]
    public async Task GeocodingMapsGeoJsonLongitudeThenLatitude(bool reverse, string path, string query)
    {
        using var http = new HttpClient(new Stub((request, _) =>
        {
            Assert.Equal(path, request.RequestUri!.AbsolutePath);
            Assert.Contains(query, request.RequestUri.Query);
            Assert.Contains("api-version=2026-01-01", request.RequestUri.Query);
            return Task.FromResult(Json("""
                {"features":[{"geometry":{"type":"Point","coordinates":[-99.1,19.2]},
                "properties":{"address":{"formattedAddress":"Zona QA","countryRegion":{"iso":"MX"}},"type":"Address"}}]}
                """));
        }));
        var provider = Provider(http);
        var place = reverse ? await provider.ReverseGeocodeAsync(Start, default)
            : await provider.GeocodeAsync("Zona QA", "MX", default);
        Assert.NotNull(place);
        Assert.Equal(Start, place.Position);
        Assert.Equal("MX", place.CountryCode);
    }

    [Fact]
    public async Task DirectionsSendsGeoJsonAndNormalizesContiguousRouteLegs()
    {
        using var http = new HttpClient(new Stub(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/route/directions", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var first = body.RootElement.GetProperty("features")[0].GetProperty("geometry").GetProperty("coordinates");
            Assert.Equal(-99.1m, first[0].GetDecimal());
            Assert.Equal(19.2m, first[1].GetDecimal());
            return Json("""
                {"features":[{"properties":{"type":"RoutePath","distanceInMeters":120.2,"durationInSeconds":30},
                "geometry":{"type":"MultiLineString","coordinates":[[[-99.1,19.2],[-99.15,19.25]],[[-99.15,19.25],[-99.2,19.3]]]}}]}
                """);
        }));
        var route = await Provider(http).DirectionsAsync(new(Start, End, "walking"), default);
        Assert.NotNull(route);
        Assert.Equal("azure-maps", route.Provider);
        Assert.Equal(121, route.DistanceMeters);
        Assert.Equal(30, route.DurationSeconds);
        Assert.Equal(3, route.Geometry.Coordinates.Length);
    }

    [Fact]
    public async Task ProviderErrorsDoNotReturnRemoteBody()
    {
        using var http = new HttpClient(new Stub((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("private upstream details") })));
        var error = await Assert.ThrowsAsync<MapsUnavailableException>(
            () => Provider(http).GeocodeAsync("Zona QA", "MX", default));
        Assert.DoesNotContain("private upstream details", error.Message);
    }

    private static AzureMapsProvider Provider(HttpClient http) =>
        new(http, _ => ValueTask.FromResult("synthetic-token"), AccountId, TimeProvider.System);

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("atlas.microsoft.com", request.RequestUri!.Host);
            Assert.Equal("https", request.RequestUri.Scheme);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("synthetic-token", request.Headers.Authorization.Parameter);
            Assert.Equal(AccountId.ToString("D"), Assert.Single(request.Headers.GetValues("x-ms-client-id")));
            return reply(request, cancellationToken);
        }
    }
}
