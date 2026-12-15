using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Rutitas.IntegrationTests;

// Security matrix over EVERY runtime operation (same list as BackendHttpInventoryTests):
// 1) static: every operation requires authorization unless it is in the documented anonymous list;
// 2) dynamic: without credentials no operation succeeds (2xx/3xx) or crashes (5xx);
// 3) every response carries the OWASP security headers.
public sealed class EndpointSecurityMatrixTests
{
    // Anonymous by design: account creation/login and the deletion-recovery flow,
    // which authenticates with its own single-use token instead of a session JWT.
    private static readonly HashSet<string> DocumentedAnonymous = new(StringComparer.Ordinal)
    {
        "POST api/v1/auth/register",
        "POST api/v1/auth/login",
        "POST api/v1/auth/deletion/recovery",
        "GET api/v1/users/me/deletion",
        "POST api/v1/users/me/deletion/cancel"
    };

    public static TheoryData<string> Operations()
    {
        var data = new TheoryData<string>();
        foreach (var operation in BackendHttpInventoryTests.RuntimeOperations) data.Add(operation);
        return data;
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void OperationRequiresAuthorizationUnlessDocumentedAnonymous(string operation)
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        var (method, path) = Split(operation);
        var endpoint = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText!.TrimStart('~', '/') == path &&
                         (e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods
                             .Contains(method) ?? false));

        var requiresAuth = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0 &&
                           endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null;

        Assert.Equal(!DocumentedAnonymous.Contains(operation), requiresAuth);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task WithoutCredentialsNothingSucceedsOrCrashes(string operation)
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var (method, path) = Split(operation);

        // No body: authorization must reject before any parsing, content negotiation or I/O.
        using var request = new HttpRequestMessage(new HttpMethod(method), "/" + Concrete(path));
        using var response = await client.SendAsync(request);
        var status = (int)response.StatusCode;

        Assert.InRange(status, 400, 499);
        if (!DocumentedAnonymous.Contains(operation))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
    }

    private static (string Method, string Path) Split(string operation)
    {
        var space = operation.IndexOf(' ');
        return (operation[..space], operation[(space + 1)..]);
    }

    // Route values that are well-formed but never exist.
    private static string Concrete(string path) => System.Text.RegularExpressions.Regex.Replace(
        path, "\\{[^}]+\\}", "0123456789abcdef01234567");
}
