using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.IdentityModel.Tokens;
using Rutitas.Application.Moderation;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ContentSafetyJwtHttpTests
{
    private static async Task<HttpResponseMessage> Send(
        HttpClient client,
        bool image)
    {
        if (!image)
        {
            return await client.PostAsJsonAsync(
                "/api/v1/moderation/text",
                new
                {
                    context = "review",
                    text = "SYNTHETIC_TEXT_ALLOW_001"
                });
        }

        using var form =
            new MultipartFormDataContent();

        form.Add(
            new StringContent("profile_photo"),
            "context");

        using var file =
            new ByteArrayContent(
                SyntheticImageFixture.CreateApprovedPng());

        file.Headers.ContentType =
            new MediaTypeHeaderValue("image/png");

        form.Add(
            file,
            "image",
            "synthetic.png");

        return await client.PostAsync(
            "/api/v1/moderation/image",
            form);
    }

    [Theory]
    [InlineData(false, "wrong_signature")]
    [InlineData(false, "expired")]
    [InlineData(true, "malformed")]
    [InlineData(true, "wrong_signature")]
    [InlineData(true, "expired")]
    public async Task InvalidJwt_Returns401(
        bool image,
        string failure)
    {
        using var factory =
            new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory,
                true);

        using var client =
            app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client,
            factory);

        var original =
            client.DefaultRequestHeaders
                .Authorization!.Parameter!;

        // Positive control: the synthetic user and
        // the original JWT are accepted.
        using var accepted =
            await Send(client, image);

        Assert.Equal(
            HttpStatusCode.OK,
            accepted.StatusCode);

        var handler =
            new JwtSecurityTokenHandler();

        var validJwt =
            handler.ReadJwtToken(original);

        string invalid;

        if (failure == "malformed")
        {
            invalid = "invalid-synthetic-jwt";
        }
        else
        {
            // Both keys are synthetic test fixtures.
            var key = new byte[32];

            if (failure == "wrong_signature")
            {
                key[0] = 1;
            }

            var expired =
                failure == "expired";

            var now = DateTime.UtcNow;

            var claims = validJwt.Claims
                .Where(claim =>
                    claim.Type is not (
                        "iss" or "aud" or
                        "exp" or "nbf" or "iat"))
                .ToArray();

            var token = new JwtSecurityToken(
                issuer: validJwt.Issuer,
                audience: validJwt.Audiences.Single(),
                claims: claims,
                notBefore: expired
                    ? now.AddHours(-2)
                    : now.AddMinutes(-1),
                expires: expired
                    ? now.AddHours(-1)
                    : now.AddMinutes(5),
                signingCredentials:
                    new SigningCredentials(
                        new SymmetricSecurityKey(key),
                        SecurityAlgorithms.HmacSha256));

            invalid = handler.WriteToken(token);
        }

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                invalid);

        using var rejected =
            await Send(client, image);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            rejected.StatusCode);

        var body =
            await rejected.Content.ReadAsStringAsync();

        Assert.DoesNotContain(
            "moderationId",
            body,
            StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(
            invalid,
            body);

        // Recovery: restore the original valid token.
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                original);

        using var recovered =
            await Send(client, image);

        Assert.Equal(
            HttpStatusCode.OK,
            recovered.StatusCode);
    }
}
