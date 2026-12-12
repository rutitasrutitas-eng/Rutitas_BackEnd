using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.IntegrationTests;

public class ApiFlowTests
{
    [Theory]
    [InlineData("driver")]
    [InlineData("passenger")]
    public async Task ProfileResponseDisallowsCaching(string role)
    {
        using var app = new TestApiFactory();
        using var client = app.CreateClient();
        const string password = "ValidPassword123!";
        var user = new User { Email = $"{role}@example.com", DisplayName = role, Role = role };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, password);
        await app.Users.CreateAsync(user);

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = user.Email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var session = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.RootElement.GetProperty("accessToken").GetString());

        using var profile = await client.GetAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        Assert.True(profile.Headers.CacheControl?.NoStore);
        using var body = JsonDocument.Parse(await profile.Content.ReadAsStringAsync());
        Assert.Equal(role, body.RootElement.GetProperty("role").GetString());
    }

    [Theory]
    [InlineData("/api/v1/users/me")]
    [InlineData("/api/v1/users/me/")]
    public async Task UnauthorizedProfileDisallowsCaching(string path)
    {
        using var app = new TestApiFactory();
        using var client = app.CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private static async Task<string> SignIn(HttpClient client)
    {
        var register=await client.PostAsJsonAsync("/api/v1/auth/register",new {email="alumno@example.com", password="ValidPassword123!",displayName="Alumno"});
        Assert.Equal(HttpStatusCode.Created,register.StatusCode);
        var response=await client.PostAsJsonAsync("/api/v1/auth/login",new {email="alumno@example.com",password="ValidPassword123!"});
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("accessToken").GetString()!;
    }
    [Fact] public async Task RegistrationAndLoginAndProfile_Work()
    {
        using var app=new TestApiFactory();using var client=app.CreateClient();
        var token=await SignIn(client);client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
        var response=await client.GetAsync("/api/v1/users/me");Assert.Equal(HttpStatusCode.OK,response.StatusCode);
    }
    [Fact] public async Task LogoutRevokesJwt()
    {
        using var app=new TestApiFactory();using var client=app.CreateClient();var token=await SignIn(client);
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsync("/api/v1/auth/logout",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/v1/users/me")).StatusCode);
    }
    [Fact]
    public async Task LogoutRevocationStoreFailure_Returns503AndKeepsTokenUnrevoked()
    {
        using var app = new TestApiFactory();
        using var client = app.CreateClient();

        var token = await SignIn(client);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        app.Revocations.FailOnWrite = true;

        var logout = await client.PostAsync(
            "/api/v1/auth/logout",
            null);

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            logout.StatusCode);

        // El fallo ocurre antes de persistir la revocacion.
        // El token debe continuar vigente.
        var profile = await client.GetAsync("/api/v1/users/me");

        Assert.Equal(
            HttpStatusCode.OK,
            profile.StatusCode);
    }
    [Fact] public async Task RoutesListAndDetailsWork()
    {
        using var app=new TestApiFactory();using var client=app.CreateClient();var token=await SignIn(client);
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
        var list=await client.GetAsync("/api/v1/routes?page=1&pageSize=20");Assert.Equal(HttpStatusCode.OK,list.StatusCode);
        using var json=JsonDocument.Parse(await list.Content.ReadAsStringAsync());Assert.Equal(1,json.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/api/v1/routes/507f1f77bcf86cd799439012")).StatusCode);
    }
}
