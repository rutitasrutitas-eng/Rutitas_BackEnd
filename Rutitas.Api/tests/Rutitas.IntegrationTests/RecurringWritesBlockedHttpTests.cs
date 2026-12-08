using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Rutitas.IntegrationTests;

// Evidencia del candidato aislado (8b46625 + correctivo dff12a4).
// Las ocho mutaciones recurrentes deben seguir sin registrarse en el runtime de producto:
// el backend responde 404/405 y nunca 2xx, con o sin JWT. No aplica codigo de escrituras.
public sealed class RecurringWritesBlockedHttpTests
{
    private static readonly (string Method, string Path, HttpStatusCode Expected)[] Mutations =
    [
        ("POST", "/api/v1/published-routes", HttpStatusCode.MethodNotAllowed),
        ("PATCH", "/api/v1/published-routes/publication", HttpStatusCode.MethodNotAllowed),
        ("POST", "/api/v1/published-routes/publication/trips", HttpStatusCode.MethodNotAllowed),
        ("PATCH", "/api/v1/trips/trip", HttpStatusCode.MethodNotAllowed),
        ("POST", "/api/v1/trips/trip/cancel", HttpStatusCode.NotFound),
        ("POST", "/api/v1/trips/trip/bookings", HttpStatusCode.MethodNotAllowed),
        ("POST", "/api/v1/bookings/booking/cancel", HttpStatusCode.NotFound),
        ("POST", "/api/v1/idempotency/keys", HttpStatusCode.NotFound),
    ];

    [Fact]
    public async Task EightRecurringWritesStayBlockedForAuthenticatedUser()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        await SignInAsync(client);

        foreach (var (method, path, expected) in Mutations)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path)
            {
                Content = JsonContent.Create(new { })
            };
            using var response = await client.SendAsync(request);
            Assert.Equal(expected, response.StatusCode);
            Assert.False(
                (int)response.StatusCode is >= 200 and < 300,
                $"{method} {path} must not mutate; got {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task EightRecurringWritesStayBlockedForAnonymousCallers()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        foreach (var (method, path, expected) in Mutations)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path)
            {
                Content = JsonContent.Create(new { })
            };
            using var response = await client.SendAsync(request);
            // Routing rejects an absent method/path before authentication runs.
            Assert.Equal(expected, response.StatusCode);
        }
    }

    private static async Task SignInAsync(HttpClient client)
    {
        var email = $"blocked-writes-{Guid.NewGuid():N}@example.test";
        const string password = "SyntheticTestPassword123!";
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password, displayName = "Synthetic writes test" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var response = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", response.RootElement.GetProperty("accessToken").GetString());
    }
}
