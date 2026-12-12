using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;

namespace Rutitas.Infrastructure.Moderation;

public sealed class AzureContentSafetyProvider : IContentSafetyProvider
{
    private static readonly string[] Categories = ["Hate", "SelfHarm", "Sexual", "Violence"];
    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly string _apiVersion;
    private readonly Func<CancellationToken, Task<string>> _getToken;

    public AzureContentSafetyProvider(HttpClient http, string endpoint, string apiVersion,
        Func<CancellationToken, Task<string>> getToken)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase)
            || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || uri.UserInfo.Length != 0 || !uri.IsDefaultPort)
            throw new ArgumentException("Invalid Content Safety endpoint.", nameof(endpoint));
        if (!DateOnly.TryParseExact(apiVersion, "yyyy-MM-dd", out _))
            throw new ArgumentException("Invalid Content Safety API version.", nameof(apiVersion));

        _http = http;
        _endpoint = uri;
        _apiVersion = apiVersion;
        _getToken = getToken;
    }

    public Task<ModerationProviderResult> ModerateTextAsync(TextModerationRequest request,
        CancellationToken cancellationToken = default) =>
        AnalyzeAsync("text", new { text = request.Text, categories = Categories,
            outputType = "FourSeverityLevels" }, cancellationToken);

    public Task<ModerationProviderResult> ModerateImageAsync(ImageModerationRequest request,
        CancellationToken cancellationToken = default) =>
        AnalyzeAsync("image", new { image = new { content = Convert.ToBase64String(request.Content.Span) },
            categories = Categories, outputType = "FourSeverityLevels" }, cancellationToken);

    private async Task<ModerationProviderResult> AnalyzeAsync(string operation, object payload,
        CancellationToken cancellationToken)
    {
        var token = await _getToken(cancellationToken);
        if (string.IsNullOrWhiteSpace(token))
            throw new ModerationUnavailableException();

        using var request = new HttpRequestMessage(HttpMethod.Post,
            new Uri(_endpoint, $"contentsafety/{operation}:analyze?api-version={_apiVersion}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(payload);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new ModerationUnavailableException();

        try
        {
            await response.Content.LoadIntoBufferAsync(65536, cancellationToken);
            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = json.RootElement;
            if (!root.TryGetProperty("categoriesAnalysis", out var analysis)
                || analysis.ValueKind != JsonValueKind.Array || analysis.GetArrayLength() != Categories.Length)
                throw new InvalidModerationProviderResultException();

            var scores = new Dictionary<ModerationCategory, int>();
            foreach (var item in analysis.EnumerateArray())
            {
                var name = item.GetProperty("category").GetString();
                if (!Categories.Contains(name, StringComparer.Ordinal)
                    || !Enum.TryParse<ModerationCategory>(name, out var category)
                    || !item.GetProperty("severity").TryGetInt32(out var severity)
                    || severity is not (0 or 2 or 4 or 6) || !scores.TryAdd(category, severity))
                    throw new InvalidModerationProviderResultException();
            }

            return new ModerationProviderResult(scores);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException
            or KeyNotFoundException or HttpRequestException)
        {
            throw new InvalidModerationProviderResultException();
        }
    }
}
