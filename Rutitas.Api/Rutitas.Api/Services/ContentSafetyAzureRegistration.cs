using System.Net.Http.Json;
using System.Text.Json;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;

namespace Rutitas.Api.Services;

internal static class ContentSafetyAzureRegistration
{
    internal static void Add(IServiceCollection services)
    {
        foreach (var name in new[] { "ContentSafety.Azure", "ContentSafety.Identity" })
        {
            services.AddHttpClient(name)
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseProxy = name != "ContentSafety.Identity"
                });
        }
    }

    internal static IContentSafetyProvider Create(IServiceProvider services, IConfiguration configuration)
    {
        var clients = services.GetRequiredService<IHttpClientFactory>();
        return new AzureContentSafetyProvider(clients.CreateClient("ContentSafety.Azure"),
            configuration["ContentSafety:Azure:Endpoint"] ?? string.Empty,
            configuration["ContentSafety:Azure:ApiVersion"] ?? "2024-09-01",
            CreateTokenSource(clients, configuration["ContentSafety:Azure:ClientId"],
                "https://cognitiveservices.azure.com"));
    }

    internal static Func<CancellationToken, Task<string>> CreateTokenSource(
        IHttpClientFactory clients, string? clientId, string resource)
    {
        var address = Environment.GetEnvironmentVariable("IDENTITY_ENDPOINT");
        var header = Environment.GetEnvironmentVariable("IDENTITY_HEADER");
        if (!Uri.TryCreate(address, UriKind.Absolute, out var identityEndpoint)
            || identityEndpoint.Scheme is not ("http" or "https")
            || identityEndpoint.UserInfo.Length != 0 || identityEndpoint.Query.Length != 0
            || identityEndpoint.Fragment.Length != 0 || string.IsNullOrWhiteSpace(header))
            throw new InvalidOperationException("Container Apps managed identity is not configured.");

        var identityQuery = "api-version=2019-08-01&resource=" + Uri.EscapeDataString(resource);
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            if (!Guid.TryParseExact(clientId, "D", out var identityId) || identityId == Guid.Empty)
                throw new InvalidOperationException("Content Safety managed identity client ID must be a non-empty GUID.");

            identityQuery += $"&client_id={identityId:D}";
        }

        var identityUri = new UriBuilder(identityEndpoint)
        {
            Query = identityQuery
        }.Uri;

        return async ct =>
            {
                // Container Apps supplies and refreshes the token; never persist it in app settings.
                using var client = clients.CreateClient("ContentSafety.Identity");
                using var request = new HttpRequestMessage(HttpMethod.Get, identityUri);
                request.Headers.Add("X-IDENTITY-HEADER", header);
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode) throw new ModerationUnavailableException();
                var payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
                return payload.TryGetProperty("access_token", out var token)
                    ? token.GetString() ?? string.Empty
                    : string.Empty;
            };
    }
}
