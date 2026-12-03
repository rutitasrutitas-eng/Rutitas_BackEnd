using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class ContentSafetyStrictJsonHttpTests
{
    private const string Endpoint =
        "/api/v1/moderation/text";

    [Theory]
    [InlineData(
        "{\"context\":\"review\",\"context\":\"review\",\"text\":\"synthetic\"}")]
    [InlineData(
        "{\"context\":\"review\",\"text\":\"synthetic\",\"text\":\"SYNTHETIC_TEXT_ALLOW_001\"}")]
    [InlineData(
        "{\"Context\":\"review\",\"text\":\"synthetic\"}")]
    [InlineData(
        "{\"context\":\"review\",\"Text\":\"synthetic\"}")]
    [InlineData(
        "{\"context\":\"review\",\"text\":123}")]
    [InlineData(
        "{\"context\":\"review\",\"text\":null}")]
    [InlineData(
        "{\"context\":\"review\"}")]
    [InlineData(
        "{\"text\":\"synthetic\"}")]
    [InlineData(
        "{\"context\":\"review\",\"text\":\"synthetic\",\"SYNTHETIC_PRIVATE_FIELD\":true}")]
    [InlineData(
        "[{\"context\":\"review\",\"text\":\"synthetic\"}]")]
    [InlineData(
        "{\"context\":\"review\",\"text\":")]
    [InlineData("null")]
    public async Task InvalidJson_Returns400(
        string json)
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var content = new StringContent(
            json,
            Encoding.UTF8,
            "application/json");

        using var response = await client.PostAsync(
            Endpoint, content);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);

        var raw = await response.Content.ReadAsStringAsync();

        using var body = JsonDocument.Parse(raw);

        Assert.Equal(
            400,
            body.RootElement.GetProperty("status").GetInt32());

        Assert.False(
            body.RootElement.TryGetProperty(
                "moderationId", out _));

        Assert.DoesNotContain(
            "SYNTHETIC_PRIVATE_FIELD",
            raw);

        Assert.DoesNotContain(
            "SYNTHETIC_TEXT_ALLOW_001",
            raw);
    }

    [Fact]
    public async Task ExactFieldsInReverseOrder_AreAccepted()
    {
        using var factory = new TestApiFactory();

        using var app =
            ContentSafetyTextHttpTests.Configure(
                factory, true);

        using var client = app.CreateClient();

        await ContentSafetyTextHttpTests.Authenticate(
            client, factory);

        using var content = new StringContent(
            "{\"text\":\"SYNTHETIC_TEXT_ALLOW_001\",\"context\":\"review\"}",
            Encoding.UTF8,
            "application/json");

        using var response = await client.PostAsync(
            Endpoint, content);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            "approved",
            body.RootElement.GetProperty("decision").GetString());
    }
}
