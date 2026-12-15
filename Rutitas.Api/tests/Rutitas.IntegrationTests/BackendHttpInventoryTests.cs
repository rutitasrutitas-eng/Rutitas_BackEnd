using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class BackendHttpInventoryTests
{
    internal static readonly string[] RuntimeOperations =
    [
        "POST api/v1/auth/register", "POST api/v1/auth/login", "POST api/v1/auth/logout",
        "GET api/v1/users/me", "PATCH api/v1/users/me", "GET api/v1/routes", "GET api/v1/routes/{id}",
        "DELETE api/v1/users/me", "GET api/v1/users/me/deletion",
        "PUT api/v1/users/me/photo", "GET api/v1/users/me/photo", "DELETE api/v1/users/me/photo",
        "POST api/v1/auth/deletion/recovery", "POST api/v1/users/me/deletion/cancel",
        "GET api/v1/maps/search", "GET api/v1/maps/geocode", "GET api/v1/maps/reverse-geocode",
        "POST api/v1/maps/directions", "POST api/v1/moderation/text", "POST api/v1/moderation/image",
        "GET api/v1/published-routes", "POST api/v1/published-routes", "GET api/v1/published-routes/{publishedRouteId}",
        "PATCH api/v1/published-routes/{publishedRouteId}", "GET api/v1/published-routes/{publishedRouteId}/trips", "GET api/v1/trips/{tripInstanceId}",
        "POST api/v1/published-routes/{publishedRouteId}/trips",
        "GET api/v1/trips/{tripInstanceId}/bookings", "GET api/v1/bookings/me",
        "PATCH api/v1/trips/{tripInstanceId}", "POST api/v1/trips/{tripInstanceId}/cancel",
        "POST api/v1/trips/{tripInstanceId}/bookings", "POST api/v1/bookings/{bookingId}/cancel",
        "POST api/v1/idempotency/keys",
        "GET api/v1/idempotency/keys/{intentId}",
        "GET api/v1/idempotency/operations/{intentId}",
        "GET api/v1/vehicles/me", "POST api/v1/vehicles", "PATCH api/v1/vehicles/{vehicleId}",
        "DELETE api/v1/vehicles/{vehicleId}", "GET api/v1/admin/vehicles",
        "PATCH api/v1/admin/vehicles/{vehicleId}/accreditation"
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalRuntimeOnlyRegistersDocumentedOperations(bool enableRecommendationLab)
    {
        using var factory = new TestApiFactory();
        using var configured = factory.WithWebHostBuilder(host =>
            host.ConfigureAppConfiguration((_, configuration) =>
            {
                if (!enableRecommendationLab) return;
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Recommendations:EnablePublicFixtureLab"] = "true",
                    ["MongoDb:ConnectionString"] = "mongodb://127.0.0.1:27030/?directConnection=true",
                    ["MongoDb:DatabaseName"] = "rutitas_ml04_000000000001"
                });
            }));
        using var client = configured.CreateClient();
        var actual = configured.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => (Path: endpoint.RoutePattern.RawText!.TrimStart('~', '/'),
                Methods: endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods))
            .Where(route => route.Path.StartsWith("api/v1/", StringComparison.Ordinal))
            .SelectMany(route => (route.Methods ?? ["ANY"]).Select(method => $"{method} {route.Path}"));

        var expected = enableRecommendationLab
            ? RuntimeOperations.Append("POST api/v1/recommendations/routes")
            : RuntimeOperations;
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
    }
}
