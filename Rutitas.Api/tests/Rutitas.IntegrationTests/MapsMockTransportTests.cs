using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Rutitas.Api.Maps;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class MapsMockTransportTests
{
    [Fact]
    public async Task KestrelEnforcesDirectionsBodyLimitOnLoopback()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            Args = Array.Empty<string>()
        });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        MapsRegistration.Use(app);
        app.MapPost("/api/v1/maps/directions", async (HttpContext context) =>
        {
            try
            {
                await MapsRequestReader.ReadDirectionsAsync(context.Request,
                    context.RequestAborted);
                return Results.Ok();
            }
            catch (BadHttpRequestException ex)
            {
                return Results.StatusCode(ex.StatusCode);
            }
            catch (ArgumentException)
            {
                return Results.BadRequest();
            }
        });
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await app.StartAsync(budget.Token);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            const string json = """
                {"origin":{"latitude":20,"longitude":-99},"destination":{"latitude":21,"longitude":-99},"travelMode":"driving"}
                """;
            string Body(int size) => new string(' ', size - Encoding.UTF8.GetByteCount(json)) + json;
            using var exact = await client.PostAsync("/api/v1/maps/directions",
                new StringContent(Body(16384), Encoding.UTF8, "application/json"), budget.Token);
            Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
            using var oversized = new HttpRequestMessage(HttpMethod.Post, "/api/v1/maps/directions")
            {
                Content = new StringContent(Body(16385), Encoding.UTF8, "application/json"),
                Version = HttpVersion.Version11
            };
            oversized.Headers.TransferEncodingChunked = true;
            using var rejected = await client.SendAsync(oversized, budget.Token);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rejected.StatusCode);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
        }
    }
}
