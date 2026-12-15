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
        var provider = CreateUnbudgeted(services, configuration);
        var counterFile = configuration["ContentSafety:Azure:BudgetFile"];
        if (string.IsNullOrWhiteSpace(counterFile))
        {
            // The local academic host must always run under the authorized quota.
            if (LocalCliAuthRequested(configuration))
                throw new InvalidOperationException("Local Content Safety requires ContentSafety:Azure:BudgetFile.");
            return provider;
        }

        return new BudgetedContentSafetyProvider(provider, counterFile,
            configuration.GetValue("ContentSafety:Azure:MaxTextRequests", 0),
            configuration.GetValue("ContentSafety:Azure:MaxImageRequests", 0));
    }

    private static IContentSafetyProvider CreateUnbudgeted(IServiceProvider services, IConfiguration configuration)
    {
        var clients = services.GetRequiredService<IHttpClientFactory>();
        return new AzureContentSafetyProvider(clients.CreateClient("ContentSafety.Azure"),
            configuration["ContentSafety:Azure:Endpoint"] ?? string.Empty,
            configuration["ContentSafety:Azure:ApiVersion"] ?? "2024-09-01",
            LocalCliAuthRequested(configuration)
                ? CreateLocalCliTokenSource(services, configuration)
                : CreateTokenSource(clients, configuration["ContentSafety:Azure:ClientId"],
                    "https://cognitiveservices.azure.com"));
    }

    internal static bool LocalCliAuthRequested(IConfiguration configuration) =>
        configuration.GetValue<bool>("ContentSafety:Azure:LocalCliAuth");

    // Academic local host: token from the developer's `az login` session (Entra guest with
    // Cognitive Services User on one resource). Restricted to Testing; fails closed otherwise.
    private static Func<CancellationToken, Task<string>> CreateLocalCliTokenSource(
        IServiceProvider services, IConfiguration configuration)
    {
        if (!services.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing"))
            throw new InvalidOperationException("Local CLI authentication is restricted to Testing.");

        var source = LocalCliTokenSource.AzureCli("https://cognitiveservices.azure.com",
            configuration["ContentSafety:Azure:TenantId"] ?? string.Empty,
            services.GetRequiredService<TimeProvider>());

        return async ct =>
        {
            try
            {
                return await source.GetTokenAsync(ct);
            }
            catch (InvalidOperationException)
            {
                // Same contract as the managed-identity path: provider failure, fail closed.
                throw new ModerationUnavailableException();
            }
        };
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
