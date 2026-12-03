using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed partial class MapsMockHttpTests
{
    [Fact]
    public async Task Privacy_ContentSafetyPayloadsAndCredentialsRemainUnlogged()
    {
        using var factory = new TestApiFactory();
        using var capture = new PrivacyCapture();
        using var configured = ContentSafetyTextHttpTests.Configure(factory, true);
        using var host = configured.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
        {
            logging.AddFilter("Microsoft.AspNetCore", LogLevel.Information);
            logging.AddProvider(capture);
        }));
        using var client = host.CreateClient();
        await ContentSafetyTextHttpTests.Authenticate(client, factory);
        var token = client.DefaultRequestHeaders.Authorization!.Parameter!;
        Assert.False(string.IsNullOrWhiteSpace(token));
        const string textMarker = "SYNTHETIC-PRIVATE-MODERATION-TEXT-901";
        const string fileMarker = "SYNTHETIC-PRIVATE-MODERATION-FILENAME-901";
        const string bodyMarker = "SYNTHETIC-PRIVATE-MODERATION-INVALID-IMAGE-901";
        const string badToken = "synthetic-invalid-moderation-token-901";
        using var textResponse = await client.PostAsJsonAsync("/api/v1/moderation/text", new { context = "review", text = textMarker });
        Assert.Equal(HttpStatusCode.OK, textResponse.StatusCode);
        var png = Rutitas.Application.Moderation.SyntheticImageFixture.CreateApprovedPng();
        async Task<HttpResponseMessage> SendImage(byte[] bytes, string type)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("profile_photo"), "context");
            using var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(type);
            form.Add(file, "image", fileMarker + ".png");
            return await client.PostAsync("/api/v1/moderation/image", form);
        }
        using var imageResponse = await SendImage(png, "image/png");
        Assert.Equal(HttpStatusCode.OK, imageResponse.StatusCode);
        using var badImage = await SendImage(Encoding.UTF8.GetBytes(bodyMarker), "image/gif");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, badImage.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", badToken);
        using var denied = await client.PostAsJsonAsync("/api/v1/moderation/text", new { context = "review", text = textMarker });
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        var entries = await CompletedPrivacyEntriesAsync(capture, 4);
        var lifecycle = entries.Where(e => e.Category == "Microsoft.AspNetCore.Hosting.Diagnostics" && e.Id == 2).ToArray();
        Assert.Equal(new[] { 200, 200, 401, 415 }, lifecycle.Select(e => Assert.IsType<int>(e.Fields.GetValueOrDefault("StatusCode"))).OrderBy(x => x).ToArray());
        Assert.All(lifecycle, e => Assert.Equal("moderation", e.Fields.GetValueOrDefault("Module")));
        var audit = entries.Where(e => e.Category == "Rutitas.HttpAudit" && e.Id == 1001).ToArray();
        Assert.Equal(new[] { 200, 200, 401, 415 }, audit.Select(e => Assert.IsType<int>(e.Fields.GetValueOrDefault("StatusCode"))).OrderBy(x => x).ToArray());
        Assert.All(audit, e => Assert.True(e.Fields.GetValueOrDefault("TraceId") is string trace && trace.Length > 0));
        var logs = string.Join("\n", entries.Select(e => e.Text));
        foreach (var marker in new[] { textMarker, fileMarker, bodyMarker, token, badToken, Convert.ToBase64String(png) })
            Assert.False(logs.Contains(marker, StringComparison.Ordinal), "Synthetic moderation secret reached a captured log sink.");
    }
}
