using System.Net;
using System.Net.Http.Headers;
using Rutitas.Application.Interfaces;

namespace Rutitas.Infrastructure.Moderation;

public sealed record PrivatePhotoContent(byte[] Bytes, string ContentType);

// Transport only. The caller owns account authorization, metadata and durable cleanup.
public sealed class AzurePrivatePhotoBlobs
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly Uri _container;
    private readonly Func<CancellationToken, Task<string>> _getToken;

    public AzurePrivatePhotoBlobs(HttpClient http, string endpoint, string container,
        Func<CancellationToken, Task<string>> getToken)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase)
            || !uri.IsDefaultPort || uri.AbsolutePath != "/" || uri.Query.Length != 0
            || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException("Invalid private storage endpoint.", nameof(endpoint));

        if (container.Length is < 3 or > 63 || container[0] == '-' || container[^1] == '-'
            || container.Contains("--", StringComparison.Ordinal)
            || container.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
            throw new ArgumentException("Invalid private storage container.", nameof(container));

        _http = http;
        _container = new Uri(uri, container + "/");
        _getToken = getToken;
    }

    public async Task PutAsync(Guid photoId, ValidatedImage image, CancellationToken ct)
    {
        if (image.Content.Length is <= 0 or > MaxBytes || !IsImage(image.ContentType))
            throw new ArgumentException("Invalid normalized photo.", nameof(image));

        using var request = await RequestAsync(HttpMethod.Put, photoId, ct);
        request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        request.Headers.Add("x-ms-blob-type", "BlockBlob");
        request.Content = new ReadOnlyMemoryContent(image.Content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(image.ContentType);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException("Private photo upload failed.");
    }

    public async Task<PrivatePhotoContent?> GetAsync(Guid photoId, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, photoId, ct);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        var type = response.Content.Headers.ContentType?.MediaType;
        if (response.StatusCode != HttpStatusCode.OK || !IsImage(type))
            throw new InvalidOperationException("Private photo download failed.");

        await response.Content.LoadIntoBufferAsync(MaxBytes, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0)
            throw new InvalidOperationException("Private photo download was empty.");

        return new PrivatePhotoContent(bytes, type!);
    }

    public async Task DeleteAsync(Guid photoId, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Delete, photoId, ct);
        request.Headers.Add("x-ms-delete-snapshots", "include");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is not (HttpStatusCode.Accepted or HttpStatusCode.NotFound))
            throw new InvalidOperationException("Private photo deletion failed.");
    }

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, Guid photoId, CancellationToken ct)
    {
        if (photoId == Guid.Empty) throw new ArgumentException("Invalid photo ID.", nameof(photoId));
        var token = await _getToken(ct);
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("Private storage identity is unavailable.");

        var request = new HttpRequestMessage(method, new Uri(_container, photoId.ToString("N")));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("x-ms-version", "2023-11-03");
        request.Headers.Add("x-ms-date", DateTimeOffset.UtcNow.ToString("R"));
        return request;
    }

    private static bool IsImage(string? type) => type is "image/jpeg" or "image/png";
}
