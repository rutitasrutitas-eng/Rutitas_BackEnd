using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Rutitas.Api.Controllers;
using Rutitas.Api.Maps;
using Rutitas.Application.Maps;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed partial class MapsMockHttpTests
{
    private static Task<HttpResponseMessage> SendOperation(
        HttpClient client,
        string operation) =>
        operation switch
        {
            "search" => client.GetAsync(
                Prefix + "search?q=MOCK"),

            "geocode" => client.GetAsync(
                Prefix + "geocode?address=MOCK%20-%20Punto%20A"),

            "reverse-geocode" => client.GetAsync(
                Prefix + "reverse-geocode?latitude=20&longitude=-99"),

            "directions" => PostDirections(client),

            _ => throw new ArgumentException()
        };

    [Theory]
    [InlineData("geocode", "unavailable", 503)]
    [InlineData("geocode", "invalid", 502)]
    [InlineData("geocode", "failure", 502)]
    [InlineData("geocode", "timeout", 504)]
    [InlineData("reverse-geocode", "unavailable", 503)]
    [InlineData("reverse-geocode", "invalid", 502)]
    [InlineData("reverse-geocode", "failure", 502)]
    [InlineData("reverse-geocode", "timeout", 504)]
    [InlineData("directions", "unavailable", 503)]
    [InlineData("directions", "invalid", 502)]
    [InlineData("directions", "failure", 502)]
    [InlineData("directions", "timeout", 504)]
    public async Task Complement_ProviderErrors(
        string operation,
        string mode,
        int status)
    {
        using var factory = new TestApiFactory();

        var provider = new ComplementProvider(mode);

        using var host = Configure(
            factory,
            provider: provider,
            timeoutMilliseconds: 100);

        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var response = await SendOperation(
            client, operation);

        await AssertProblem(response, status);

        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData("geocode", "malformed")]
    [InlineData("geocode", "expired")]
    [InlineData("geocode", "wrong-signature")]
    [InlineData("reverse-geocode", "malformed")]
    [InlineData("reverse-geocode", "expired")]
    [InlineData("reverse-geocode", "wrong-signature")]
    [InlineData("directions", "malformed")]
    [InlineData("directions", "expired")]
    [InlineData("directions", "wrong-signature")]
    public async Task Complement_InvalidJwt(
        string operation,
        string kind)
    {
        using var factory = new TestApiFactory();

        var provider = new ComplementProvider("failure");

        using var host = Configure(
            factory, provider: provider);

        using var client = CreateClient(host);

        if (kind == "malformed")
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer", "invalid.synthetic.jwt");
        }
        else
        {
            await Authenticate(factory, client, kind);
        }

        using var response = await SendOperation(
            client, operation);

        await AssertProblem(response, 401);

        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Complement_DisabledNeverCallsProvider()
    {
        using var factory = new TestApiFactory();

        var provider = new ComplementProvider("failure");

        using var host = Configure(
            factory,
            enabled: false,
            provider: provider);

        using var client = CreateClient(host);

        await Authenticate(factory, client);

        foreach (var operation in new[]
        {
            "search", "geocode",
            "reverse-geocode", "directions"
        })
        {
            using var response = await SendOperation(
                client, operation);

            await AssertProblem(response, 503);
        }

        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Complement_ForbiddenWithoutSubject()
    {
        using var factory = new TestApiFactory();

        var provider = new ComplementProvider("failure");

        using var host = Configure(
            factory, provider: provider);

        using var client = CreateClient(host);

        using var scope = host.Services.CreateScope();

        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,

            User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    new[]
                    {
                        new Claim("role", "student")
                    },
                    "SyntheticTest"))
        };

        var controller = new MapsController(
            provider,
            scope.ServiceProvider
                .GetRequiredService<MapsRuntime>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = context
            }
        };

        var result = Assert.IsAssignableFrom<ObjectResult>(
            await controller.Search(
                CancellationToken.None));

        Assert.Equal(403, result.StatusCode);

        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData(",\"waypoints\":null")]
    [InlineData(",\"\\uD800\":true")]
    [InlineData(",\"\\uDC00\":true")]
    public async Task Complement_InvalidJsonProperties(
        string extra)
    {
        using var factory = new TestApiFactory();

        var provider = new ComplementProvider("failure");

        using var host = Configure(
            factory, provider: provider);

        using var client = CreateClient(host);

        await Authenticate(factory, client);

        var body = ValidDirections.TrimEnd();

        body = body[..^1] + extra + "}";

        using var response = await PostDirections(
            client, body);

        await AssertProblem(response, 400);

        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Complement_InvalidUtf8_Returns400()
    {
        using var factory = new TestApiFactory();

        var provider = new ComplementProvider("failure");

        using var host = Configure(
            factory, provider: provider);

        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var body = new ByteArrayContent(
            new byte[]
            {
                0x7b, 0x22, 0xff, 0x22,
                0x3a, 0x31, 0x7d
            });

        body.Headers.ContentType =
            new MediaTypeHeaderValue("application/json");

        using var response = await client.PostAsync(
            Prefix + "directions", body);

        await AssertProblem(response, 400);

        Assert.Equal(0, provider.Calls);
    }

    private static void AssertFields(
        JsonElement element,
        params string[] fields)
    {
        Assert.Equal(
            fields.OrderBy(x => x).ToArray(),

            element.EnumerateObject()
                .Select(x => x.Name)
                .OrderBy(x => x)
                .ToArray());
    }

    private static void AssertPlaceSchema(
        JsonElement place)
    {
        AssertFields(
            place,
            "providerId",
            "label",
            "formattedAddress",
            "position",
            "countryCode",
            "resultType");

        Assert.StartsWith(
            "MOCK - ",
            place.GetProperty("label").GetString()!);

        Assert.Equal(
            "mock",
            place.GetProperty("resultType").GetString());

        AssertFields(
            place.GetProperty("position"),
            "latitude", "longitude");
    }

    [Fact]
    public async Task Complement_ResponseFieldSchemas()
    {
        using var factory = new TestApiFactory();
        using var host = Configure(factory);
        using var client = CreateClient(host);

        await Authenticate(factory, client);

        using var search = await SendOperation(
            client, "search");

        Assert.Equal(HttpStatusCode.OK, search.StatusCode);

        using var searchJson = await Read(search);

        AssertFields(searchJson.RootElement, "provider", "items");
        Assert.Equal("mock", searchJson.RootElement.GetProperty("provider").GetString());

        var places = searchJson.RootElement
            .GetProperty("items");

        Assert.Equal(3, places.GetArrayLength());

        foreach (var place in places.EnumerateArray())
        {
            AssertPlaceSchema(place);
        }

        foreach (var operation in new[]
        {
            "geocode", "reverse-geocode"
        })
        {
            using var response = await SendOperation(
                client, operation);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);

            using var document = await Read(response);

            AssertPlaceSchema(document.RootElement);
        }

        using var directions = await SendOperation(
            client, "directions");

        Assert.Equal(
            HttpStatusCode.OK,
            directions.StatusCode);

        using var route = await Read(directions);

        AssertFields(
            route.RootElement,
            "origin",
            "destination",
            "distanceMeters",
            "durationSeconds",
            "geometry",
            "provider",
            "calculatedAtUtc");

        Assert.Equal(
            "mock",
            route.RootElement
                .GetProperty("provider")
                .GetString());

        AssertFields(
            route.RootElement.GetProperty("geometry"),
            "type", "coordinates");
    }

    [Fact]
    public async Task Complement_LogsExcludeSyntheticInputs()
    {
        using var factory = new TestApiFactory();

        using var capture = new CaptureLogs();

        using var configured = Configure(factory);

        using var host =
            configured.WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging =>
                {
                    logging.AddFilter("Microsoft.AspNetCore", LogLevel.Information);
                    logging.AddProvider(capture);
                });
            });

        using var client = CreateClient(host);

        var token = await Authenticate(factory, client);

        const string marker =
            "SYNTHETIC-PRIVATE-LOCATION-731";

        using var first = await client.GetAsync(
            Prefix + "search?q=" + marker);

        Assert.Equal(
            HttpStatusCode.OK,
            first.StatusCode);

        using var second = await client.GetAsync(
            Prefix + "geocode?address=" + marker);

        await AssertProblem(second, 404);

        using var third = await client.GetAsync(
            Prefix + "reverse-geocode?latitude=20.1234567&longitude=-99.7654321");

        await AssertProblem(third, 404);

        using var fourth = await PostDirections(client,
            ValidDirections.Replace("20.02", "20.1234567")
                .Replace("-99.02", "-99.7654321"));
        Assert.Equal(HttpStatusCode.OK, fourth.StatusCode);

        Assert.NotEmpty(capture.Messages);

        var logs = string.Join(
            "\n", capture.Messages);

        Assert.DoesNotContain(marker, logs);
        Assert.DoesNotContain("20.1234567", logs);
        Assert.DoesNotContain("-99.7654321", logs);
        Assert.DoesNotContain(token, logs);
    }

    private sealed class CaptureLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } =
            new();

        public ILogger CreateLogger(string categoryName) =>
            new CaptureLogger(Messages);

        public void Dispose() { }

        private sealed class CaptureLogger : ILogger
        {
            private readonly ConcurrentQueue<string> _messages;

            public CaptureLogger(
                ConcurrentQueue<string> messages)
            {
                _messages = messages;
            }

            public IDisposable? BeginScope<TState>(
                TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel level) =>
                level != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                _messages.Enqueue(
                    formatter(state, exception));

                if (exception is not null)
                {
                    _messages.Enqueue(
                        exception.ToString());
                }
            }
        }
    }

    private sealed class ComplementProvider : IMapsProvider
    {
        private readonly string _mode;

        public int Calls { get; private set; }

        public ComplementProvider(string mode)
        {
            _mode = mode;
        }

        private async Task<T> Execute<T>(
            T invalid,
            CancellationToken token)
        {
            Calls++;

            if (_mode == "unavailable")
                throw new MapsUnavailableException();

            if (_mode == "failure")
                throw new InvalidOperationException(
                    "synthetic-internal-error");

            if (_mode == "timeout")
            {
                await Task.Delay(
                    Timeout.InfiniteTimeSpan, token);
            }

            return invalid;
        }

        private static Place InvalidPlace =>
            new(
                "invalid",
                "Invalid fixture",
                null,
                new Coordinate(91m, 0m),
                "MX",
                "invalid");

        public Task<IReadOnlyList<Place>> SearchAsync(
            SearchQuery query,
            CancellationToken token) =>
            Execute<IReadOnlyList<Place>>(
                new[] { InvalidPlace }, token);

        public Task<Place?> GeocodeAsync(
            string address,
            string countryCode,
            CancellationToken token) =>
            Execute<Place?>(InvalidPlace, token);

        public Task<Place?> ReverseGeocodeAsync(
            Coordinate position,
            CancellationToken token) =>
            Execute<Place?>(InvalidPlace, token);

        public Task<DirectionsResult?> DirectionsAsync(
            DirectionsQuery query,
            CancellationToken token) =>
            Execute<DirectionsResult?>(
                new DirectionsResult(
                    query.Origin,
                    query.Destination,
                    0,
                    0,
                    new RouteGeometry(
                        "LineString",
                        Array.Empty<decimal[]>()),
                    "invalid",
                    DateTimeOffset.UtcNow),
                token);
    }
}
