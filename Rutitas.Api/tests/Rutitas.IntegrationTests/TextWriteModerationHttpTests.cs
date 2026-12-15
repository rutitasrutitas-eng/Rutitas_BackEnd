using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Rutitas.IntegrationTests;

// Control 19: business writes must not depend on Android calling
// /moderation/text. With ContentSafety:EnforceTextWrites the Backend
// moderates displayName and vehicle make/model/color itself and persists
// nothing unless the decision is approved. Synthetic Mock fixtures only.
public sealed class TextWriteModerationHttpTests
{
    private const string Allow = "SYNTHETIC_TEXT_ALLOW_001";
    private const string Review = "SYNTHETIC_TEXT_REVIEW_001";
    private const string Reject = "SYNTHETIC_TEXT_REJECT_001";
    private const string Original = "Synthetic test user";

    private static WebApplicationFactory<Program> Configure(
        TestApiFactory factory, bool enforce, bool contentSafety = true) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ContentSafety:Enabled"] = contentSafety ? "true" : "false",
                    ["ContentSafety:Provider"] = "Mock",
                    ["ContentSafety:EnforceTextWrites"] = enforce ? "true" : "false",
                    ["Vehicles:EnableWrites"] = "true",
                    ["Recurring:EnableWrites"] = "true",
                    ["AccountDeletionWorker:Enabled"] = "false"
                })));

    private static async Task<(HttpClient Client, string Email)> SignedInAsync(
        WebApplicationFactory<Program> app, TestApiFactory factory)
    {
        var client = app.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, factory);
        // The synthetic helper creates exactly one user per call.
        var token = client.DefaultRequestHeaders.Authorization!.Parameter!;
        var sub = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
            .ReadJwtToken(token).Subject;
        var user = await factory.Users.GetByIdAsync(sub);
        return (client, user!.Email);
    }

    private static Task<HttpResponseMessage> PatchMe(HttpClient client, string name) =>
        client.PatchAsync("/api/v1/users/me",
            new StringContent(JsonSerializer.Serialize(new { displayName = name }),
                Encoding.UTF8, "application/json"));

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<string> DisplayNameAsync(TestApiFactory factory, string email) =>
        (await factory.Users.GetByEmailAsync(email))!.DisplayName;

    [Fact]
    public async Task NotEnforced_ProfileUpdateKeepsCurrentBehavior()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: false);
        var (client, email) = await SignedInAsync(app, factory);
        using (client)
        using (var response = await PatchMe(client, "Ana Sintetica"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Equal("Ana Sintetica", await DisplayNameAsync(factory, email));
    }

    [Theory]
    [InlineData(Reject, 422, "TEXT_POLICY_REJECTED")]
    [InlineData(Review, 503, "MODERATION_UNAVAILABLE")]
    public async Task Enforced_ProfileUpdateNotApproved_LeavesNameIntact(
        string text, int status, string code)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true);
        var (client, email) = await SignedInAsync(app, factory);
        using (client)
        using (var response = await PatchMe(client, text))
        {
            Assert.Equal(status, (int)response.StatusCode);
            Assert.Equal(code, await CodeAsync(response));
        }
        Assert.Equal(Original, await DisplayNameAsync(factory, email));
    }

    [Fact]
    public async Task Enforced_ProfileUpdateApproved_Persists()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true);
        var (client, email) = await SignedInAsync(app, factory);
        using (client)
        using (var response = await PatchMe(client, Allow))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Equal(Allow, await DisplayNameAsync(factory, email));
    }

    [Fact]
    public async Task Enforced_WithoutModerationRuntime_FailsClosed()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true, contentSafety: false);
        var (client, email) = await SignedInAsync(app, factory);
        using (client)
        using (var response = await PatchMe(client, Allow))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("MODERATION_UNAVAILABLE", await CodeAsync(response));
        }
        Assert.Equal(Original, await DisplayNameAsync(factory, email));
    }

    [Fact]
    public async Task Enforced_PhoneOnlyUpdate_IsNotModerated()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true);
        var (client, _) = await SignedInAsync(app, factory);
        using (client)
        using (var response = await client.PatchAsync("/api/v1/users/me",
            new StringContent("""{"phone":"+525500000000"}""", Encoding.UTF8, "application/json")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task Enforced_RegisterRejectedName_CreatesNoAccount()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true);
        using var client = app.CreateClient();
        var email = $"synthetic-{Guid.NewGuid():N}@example.invalid";
        using (var response = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            password = "Synthetic-Pass-2026!",
            displayName = Reject
        }))
        {
            Assert.Equal(422, (int)response.StatusCode);
            Assert.Equal("TEXT_POLICY_REJECTED", await CodeAsync(response));
        }
        Assert.Null(await factory.Users.GetByEmailAsync(email));
    }

    // Moderation runs before the registry: a non-approved vehicle never
    // reaches MongoDB (the test factory's Mongo endpoint is unreachable).
    [Theory]
    [InlineData("""{"make":"SYNTHETIC_TEXT_REJECT_001","model":"SYNTHETIC_TEXT_REJECT_001","color":"SYNTHETIC_TEXT_REJECT_001","declaredPassengerSeats":3}""", 422, "TEXT_POLICY_REJECTED")]
    [InlineData("""{"make":"Nissan","model":"Versa","color":"Gris","declaredPassengerSeats":3}""", 503, "MODERATION_UNAVAILABLE")]
    public async Task Enforced_VehicleRegisterNotApproved_IsRefusedBeforePersistence(
        string json, int status, string code)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true);
        var (client, _) = await SignedInAsync(app, factory);
        using (client)
        using (var response = await client.PostAsync("/api/v1/vehicles",
            new StringContent(json, Encoding.UTF8, "application/json")))
        {
            Assert.Equal(status, (int)response.StatusCode);
            Assert.Equal(code, await CodeAsync(response));
        }
    }

    private static string PublicationJson(string name) => JsonSerializer.Serialize(new
    {
        catalogRouteId = (string?)null,
        origin = new { name, lat = 19.0, lng = -99.0 },
        destination = new { name, lat = 20.0, lng = -99.0 },
        recurring = false,
        days = Array.Empty<string>(),
        departureLocalTime = "08:00",
        timeZoneId = "America/Mexico_City",
        defaultCapacity = 3,
        defaultPricePerSeat = new { amountMinor = 1200, currency = "MXN" },
        defaultOperationalDurationMinutes = 60,
        defaultWaitMinutes = 5,
        pickupPoints = new[] { new { location = new { name, lat = 19.0, lng = -99.0 }, order = 0 } }
    });

    // Publication place names are moderated before idempotency or persistence work.
    [Theory]
    [InlineData(Reject, 422, "TEXT_POLICY_REJECTED")]
    [InlineData("Plaza Sintetica", 503, "MODERATION_UNAVAILABLE")]
    public async Task Enforced_PublicationCreateNotApproved_IsRefusedBeforePersistence(
        string name, int status, string code)
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true);
        var (client, _) = await SignedInAsync(app, factory);
        using (client)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/published-routes")
            {
                Content = new StringContent(PublicationJson(name), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Idempotency-Key",
                "idem_" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8]);
            using var response = await client.SendAsync(request);
            Assert.Equal(status, (int)response.StatusCode);
            Assert.Equal(code, await CodeAsync(response));
        }
    }

    [Fact]
    public async Task Enforced_VehicleUpdateRejected_IsRefusedBeforePersistence()
    {
        using var factory = new TestApiFactory();
        using var app = Configure(factory, enforce: true);
        var (client, _) = await SignedInAsync(app, factory);
        using (client)
        using (var response = await client.PatchAsync("/api/v1/vehicles/synthetic-vehicle-1",
            new StringContent("""{"expectedVersion":1,"color":"SYNTHETIC_TEXT_REJECT_001"}""",
                Encoding.UTF8, "application/json")))
        {
            Assert.Equal(422, (int)response.StatusCode);
            Assert.Equal("TEXT_POLICY_REJECTED", await CodeAsync(response));
        }
    }
}
