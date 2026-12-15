using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace Rutitas.Api.Services;

// Academic local host only (Testing): stands in for the Azure Blob endpoint used by
// AzurePrivatePhotoBlobs, so ML05 keeps its exact code path (validation, moderation,
// Mongo metadata, replace-only-after-approval) while bytes live in a private local folder
// outside the repository. Same status codes as Blob: PUT 201 (If-None-Match: * -> 409 when
// present), GET 200/404, DELETE 202/404. Only 32-hex photo ids are accepted.
public sealed partial class LocalPrivatePhotoHandler : HttpMessageHandler
{
    private readonly string _root;

    public LocalPrivatePhotoHandler(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            throw new InvalidOperationException("Local photo store requires an absolute path.");
        _root = Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    [GeneratedRegex(@"\A[0-9a-f]{32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PhotoIdPattern();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken ct)
    {
        var id = request.RequestUri?.Segments[^1] ?? "";
        if (!PhotoIdPattern().IsMatch(id)) return new(HttpStatusCode.BadRequest);
        var data = Path.Combine(_root, id + ".bin");
        var type = Path.Combine(_root, id + ".type");

        if (request.Method == HttpMethod.Put)
        {
            if (File.Exists(data)) return new(HttpStatusCode.Conflict);
            var bytes = await request.Content!.ReadAsByteArrayAsync(ct);
            var mediaType = request.Content.Headers.ContentType?.MediaType;
            if (mediaType is not ("image/jpeg" or "image/png")) return new(HttpStatusCode.BadRequest);
            var temporary = data + ".tmp";
            await File.WriteAllBytesAsync(temporary, bytes, ct);
            await File.WriteAllTextAsync(type, mediaType, ct);
            File.Move(temporary, data);
            return new(HttpStatusCode.Created);
        }

        if (request.Method == HttpMethod.Delete)
        {
            if (!File.Exists(data)) return new(HttpStatusCode.NotFound);
            File.Delete(data);
            if (File.Exists(type)) File.Delete(type);
            return new(HttpStatusCode.Accepted);
        }

        if (request.Method == HttpMethod.Get)
        {
            if (!File.Exists(data) || !File.Exists(type)) return new(HttpStatusCode.NotFound);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(await File.ReadAllBytesAsync(data, ct))
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue(
                (await File.ReadAllTextAsync(type, ct)).Trim());
            return response;
        }

        return new(HttpStatusCode.MethodNotAllowed);
    }
}
