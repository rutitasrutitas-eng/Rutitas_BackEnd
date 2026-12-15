using System.Net;
using System.Text;
using System.Text.Json;
using Rutitas.Api.Services;
using Xunit;

namespace Rutitas.UnitTests.Push;

// Real FCM HTTP v1 request shape for the academic variant: data-only message (Android validates
// the binding before showing anything), authorized project only, bearer token from the local
// ADC source, one request per send and no retry.
public sealed class FcmHttpV1ClientTests
{
    private static readonly AcademicPushOptions Options = new()
    {
        ProjectId = "rutitas-f0e06",
        DestinationKey = new byte[32]
    };

    private sealed class Recorder(HttpStatusCode status, string body = "{}") : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static FcmHttpV1Client Client(Recorder recorder) =>
        new(new HttpClient(recorder), Options, _ => Task.FromResult("synthetic-access-token"));

    private static readonly Dictionary<string, string> Data = new()
    {
        ["schemaVersion"] = "1", ["eventId"] = "evt-lab-01", ["type"] = "SEAT_REQUESTED",
        ["resourceId"] = "r-lab-01", ["bindingId"] = "b-lab-01",
        ["occurredAtUtc"] = "2026-12-15T18:00:00Z", ["expiresAtUtc"] = "2026-12-15T18:30:00Z"
    };

    [Fact]
    public async Task SendsOneDataOnlyMessageToTheAuthorizedProject()
    {
        var recorder = new Recorder(HttpStatusCode.OK);
        var outcome = await Client(recorder).SendAsync("device-token", Data, TimeSpan.FromMinutes(30), default);

        Assert.Equal(FcmSendOutcome.Accepted, outcome);
        var (request, body) = Assert.Single(recorder.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://fcm.googleapis.com/v1/projects/rutitas-f0e06/messages:send", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal("synthetic-access-token", request.Headers.Authorization.Parameter);

        using var json = JsonDocument.Parse(body);
        var message = json.RootElement.GetProperty("message");
        Assert.Equal("device-token", message.GetProperty("token").GetString());
        Assert.False(message.TryGetProperty("notification", out _)); // nothing rendered by the OS
        Assert.Equal("high", message.GetProperty("android").GetProperty("priority").GetString());
        Assert.Equal("1800s", message.GetProperty("android").GetProperty("ttl").GetString());
        var data = message.GetProperty("data");
        Assert.Equal(7, data.EnumerateObject().Count());
        Assert.All(data.EnumerateObject(), field => Assert.Equal(JsonValueKind.String, field.Value.ValueKind));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "{}", FcmSendOutcome.Unregistered)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":{\"details\":[{\"errorCode\":\"UNREGISTERED\"}]}}", FcmSendOutcome.Unregistered)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":{\"status\":\"INVALID_ARGUMENT\"}}", FcmSendOutcome.Failed)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", FcmSendOutcome.Failed)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}", FcmSendOutcome.Failed)]
    public async Task MapsProviderErrorsWithoutRetrying(HttpStatusCode status, string body, FcmSendOutcome expected)
    {
        var recorder = new Recorder(status, body);
        Assert.Equal(expected, await Client(recorder).SendAsync("device-token", Data, TimeSpan.FromMinutes(5), default));
        Assert.Single(recorder.Calls);
    }
}
