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
        var address = Environment.GetEnvironmentVariable("IDENTITY_ENDPOINT");
        var header = Environment.GetEnvironmentVariable("IDENTITY_HEADER");
        if (!Uri.TryCreate(address, UriKind.Absolute, out var identityEndpoint)
            || identityEndpoint.Scheme is not ("http" or "https")
            || identityEndpoint.UserInfo.Length != 0 || identityEndpoint.Query.Length != 0
            || identityEndpoint.Fragment.Length != 0 || string.IsNullOrWhiteSpace(header))
            throw new InvalidOperationException("Container Apps managed identity is not configured.");

        var identityUri = new UriBuilder(identityEndpoint)
        {
            Query = "api-version=2019-08-01&resource=https%3A%2F%2Fcognitiveservices.azure.com"
        }.Uri;

        return new AzureContentSafetyProvider(clients.CreateClient("ContentSafety.Azure"),
            configuration["ContentSafety:Azure:Endpoint"] ?? string.Empty,
            configuration["ContentSafety:Azure:ApiVersion"] ?? "2024-09-01",
            async ct =>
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
            });
    }
}
