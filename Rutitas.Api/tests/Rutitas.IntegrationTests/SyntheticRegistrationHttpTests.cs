using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Rutitas.IntegrationTests;

// TestApiFactory replaces user and revocation stores with in-memory fakes.
public class SyntheticRegistrationHttpTests
{
    private const string Password = "SyntheticPassword123!";
    private const string Email = "int07@example.test";
    [Fact]
    public async Task RegistrationLoginAndProfileInTesting()
    {
        using var app = new TestApiFactory();
        using var client = app.CreateClient();
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email = Email, password = Password, displayName = "Synthetic INT07" });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = Email, password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var json = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            json.RootElement.GetProperty("accessToken").GetString());
        using var profile = await client.GetAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        var saved = await app.Users.GetByEmailAsync(Email);
        Assert.NotNull(saved);
        Assert.Equal("Synthetic INT07", saved.DisplayName);
    }
    [Fact]
    public async Task DuplicateReturns409()
    {
        using var app = new TestApiFactory();
        using var client = app.CreateClient();
        using var first = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email = Email, password = Password, displayName = "First" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var second = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email = "INT07@EXAMPLE.TEST", password = Password, displayName = "Duplicate" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("First", (await app.Users.GetByEmailAsync(Email))!.DisplayName);
    }
    [Theory]
    [InlineData("", "SyntheticPassword123!", "Synthetic")]
    [InlineData("int07@example.test", "short", "Synthetic")]
    [InlineData("int07@example.test", "SyntheticPassword123!", "")]
    public async Task RequiredFieldsReturn400(string email,string password,string displayName)
    {
        using var app = new TestApiFactory();
        using var client = app.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/register", new { email,password,displayName });
        Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);
        Assert.Null(await app.Users.GetByEmailAsync(Email));
    }
}